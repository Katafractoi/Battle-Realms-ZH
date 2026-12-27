"""Rebase v0.95 r2 onto build 27655118. Writes only a fresh delta directory."""
import argparse
import csv
import io
import struct
import sys
import zlib
from pathlib import Path

from PIL import Image, ImageFont

HERE = Path(__file__).resolve().parent
V95 = HERE.parent / 'v0.95'
sys.path.insert(0, str(V95 / 'tools'))
import br_review_common as core
from br_review_common import index, load, raw_entry, records, save, sha
from br_repack_preserve_raw import repack_preserving_segments
from build_resources import safe_path
from font_codec import parse_lfr, render, serialize_lfr, tga_bytes
from resource_delta import apply_patch, make_patch, spans

BUILD = '27655118'
TEXT = r'Interface\Interface_Text.H2O'
UI = r'Interface\Interface.H2O'
NEW_SOURCES = {
    TEXT: '5D7CC6F17F9D46C30F316BA173E4497E4428EBEAC43D5CDBAE0305CBC850DD69',
    UI: '9AF7C403220F4867B0C38F8BA7E936D249F7ECE90F9D92647655459BC4EB3390',
}
# These Steam Workshop strings changed in English. The two accepted translations
# are intentionally frozen. The third changed source was a literal 'y' placeholder.
CHANGED = {
    ('WOTW_Front_End.lte', 1031): 'You must accept the Steam Workshop Legal Agreement. Press OK to open it in the Steam overlay, scroll to the bottom and accept, then press Upload again.',
    ('WOTW_Front_End.lte', 1067): 'Install',
}
ACTIVATED = ('Front_End.lte', 427)


def require(ok, message):
    if not ok:
        raise ValueError(message)


def name_map(blob):
    """Read the two mirrored v7 directory and filename tables, not old offsets."""
    entries = index(blob)
    pos = 513 + 80 * len(entries)
    tables = []
    for _ in range(4):
        packed, size, crc = struct.unpack_from('<III', blob, pos)
        raw = core.DEC(blob[pos+12:pos+12+packed], size)
        count, length = struct.unpack_from('<II', raw)
        names = raw[8:].decode('utf-16le').split('\0')
        require(zlib.crc32(raw) == crc and size == length and names.pop() == ''
                and len(names) == count, 'Invalid H2O name table')
        tables.append(names)
        pos += packed + 12
    dirs, dirs2, files, files2 = tables
    require(dirs == dirs2 and files == files2, 'H2O name tables disagree')
    result = {}
    for i, r in enumerate(entries):
        name = (dirs[r[1]] + '\\' if r[1] != 0xffffffff else '') + files[r[2]]
        require(name not in result, 'Ambiguous resource: ' + name)
        result[name] = i
    return result


def read_additions():
    with (HERE / 'additions.csv').open(encoding='utf-8-sig', newline='') as f:
        rows = list(csv.DictReader(f))
    result = {(r['resource'], int(r['id'])): r for r in rows}
    require(len(result) == len(rows) == 113, 'Missing or duplicate additions')
    for key, r in result.items():
        en, zh = r['english'], r['chinese']
        core.safe_unicode(zh)
        require(zh and core.tokens(en) == core.tokens(zh)
                and core.controls(en) == core.controls(zh)
                and en.endswith(' ') == zh.endswith(' '), f'Format token mismatch: {key}')
    return result


def localize(blob, names, baseline):
    old = {(r['resource'].split('\\')[-1], r['id']): r
           for r in baseline if r['archive'] == TEXT}
    require(len(old) == 4346 and old[ACTIVATED]['english'] == old[ACTIVATED]['rawText'] == 'y',
            'Unexpected r2 text baseline')
    additions = read_additions()
    rows, edits, seen = [], {}, set()
    for path, entry in names.items():
        if not path.startswith('Text\\ENG\\'):
            continue
        for ident, marker, english, _ in records(raw_entry(blob, entry)):
            key = (path.split('\\')[-1], ident)
            require(key not in seen, f'Duplicate record: {key}')
            seen.add(key)
            if key in old and key != ACTIVATED:
                r = old[key]
                require(r['marker'] == marker and CHANGED.get(key, r['english']) == english,
                        f'Source changed: {key}')
                text = r['rawText']
            else:
                r = additions.pop(key)
                require(r['english'] == english and marker == 0, f'New source changed: {key}')
                text = r['chinese']
            if english != text:
                rows.append(dict(kind='lte', key=key, entry=entry, id=ident, rawText=english))
                edits[key] = text
    require(not additions and old.keys() <= seen and len(seen) == 4458, 'Incomplete text migration')
    target = core.rebuild(blob, rows, edits)
    core.verify_only_text(blob, target, rows, edits)
    return target


def add_glyphs(group, atlas, chars, ttf):
    """Use only empty cells on the last accepted page, including at small sizes."""
    size, uvh, paths, glyphs = group
    page = len(paths) - 1
    height, width = round(uvh * 512), round(size * .72)
    image = Image.open(io.BytesIO(atlas)).convert('RGBA')
    require(image.size == (512, 512), 'Unexpected atlas dimensions')
    alpha = image.getchannel('A')
    boxes = [(round(x*512), round(y*512), round(x*512)+round(w), round(y*512)+height)
             for p, _, w, _, x, y in glyphs if p == page]
    face = ImageFont.truetype(str(ttf), size)
    slots = []
    for y in range(0, 513-height, height+1):
        for x in range(0, 513-width, size+1):
            if any(x < right and x+width > left and y < bottom and y+height > top
                   for left, top, right, bottom in boxes):
                continue
            if not alpha.crop((x, y, x+width, y+height)).getbbox():
                slots.append((x, y))
    require(len(slots) >= len(chars), f'Insufficient empty cells at size {size}')
    for ch, (x, y) in zip(chars, slots):
        tile = Image.new('RGBA', (width, height), (255, 255, 255, 0))
        mask = render(ch, face, width, height)
        require(mask.getbbox(), f'Empty glyph {ch} at {size}')
        tile.putalpha(mask)
        image.paste(tile, (x, y))
        glyphs.append((page, ord(ch), float(width), width/512, x/512, y/512))
    # The engine looks up glyphs by ordered codepoint. Appending alone makes
    # the newly added records unreachable even when their pixels are valid.
    glyphs.sort(key=lambda g: g[1])
    return tga_bytes(image)


def transplant_font(legacy, names, baseline, ttf):
    from font_cmap import cmap
    config = load(V95 / 'font/generator-config.json')
    require(sha(ttf.read_bytes()) == config['sourceFontSha256'], 'Expected original Jixiang TTF')
    old = name_map(legacy)
    lfr = 'Fonts\\KeepTalking6.LFR'
    ver, s1, s2, groups, present = parse_lfr(raw_entry(legacy, old[lfr]))
    used = set(''.join(r['rawText'] for r in baseline))
    used.update(''.join(r['chinese'] for r in read_additions().values()))
    chars = sorted(used - set(map(chr, present)) - set('\t\r\n'))
    require(set(map(ord, chars)) <= cmap(ttf).keys(), 'TTF cannot cover additions')
    print('Supplemental glyphs:', ''.join(chars), flush=True)
    pages = {}
    for group in groups:
        for path in group[2]:
            name = 'Fonts\\' + path
            atlas = raw_entry(legacy, old[name])
            if path == group[2][-1]:
                atlas = add_glyphs(group, atlas, chars, ttf)
            pages[names[name]] = atlas
    pages[names[lfr]] = serialize_lfr(ver, s1, s2, groups)
    require(set(map(ord, chars)) | present == parse_lfr(pages[names[lfr]])[4],
            'Font coverage mismatch')
    return pages


def replay_ui(blob, names):
    replacements = {}
    for item in load(V95 / 'ui/byte-edits.json')['entries']:
        i = names[item['resource']]
        raw = bytearray(raw_entry(blob, i))
        require(sha(raw) == item['sourceRawSha256'], 'UI resource changed: ' + item['resource'])
        for edit in item['edits']:
            start = edit['offset']
            before, after = bytes.fromhex(edit['beforeHex']), bytes.fromhex(edit['afterHex'])
            require(len(before) == len(after) and raw[start:start+len(before)] == before,
                    'Unexpected UI field')
            raw[start:start+len(before)] = after
        require(sha(raw) == item['targetRawSha256'], 'Unexpected UI result')
        replacements[i] = bytes(raw)
    return replacements


def repack(blob, replacements):
    out = repack_preserving_segments(blob, replacements, core.DEC)
    before, after = index(blob), index(out)
    src, dst = dict(spans(blob)), dict(spans(out))
    first = 513 + 80 * len(before)
    require(len(before) == len(after) and blob[:513] == out[:513] and
            blob[first:min(src)] == out[first:min(dst)], 'H2O header or name data changed')
    for i, (a, b) in enumerate(zip(before, after)):
        if i in replacements:
            require(raw_entry(out, i) == replacements[i], f'Entry readback failed: {i}')
        else:
            require(blob[a[6]:src[a[6]]] == out[b[6]:dst[b[6]]], f'Unrelated entry changed: {i}')
    return out


def port(base_root, legacy_zh, ttf, blast_dll, output):
    require(__debug__, 'Run without -O: legacy codecs require assertions')
    require(not output.exists(), 'Use a fresh output directory')
    for root in (base_root, legacy_zh):
        require(not output.resolve().is_relative_to(root.resolve()), 'Keep the output outside the game')
    core.DEC = core.decoder(blast_dll.resolve())
    manifest = load(V95 / 'resources/patch-manifest.json')
    baseline = load(V95 / 'translations/baseline.json')['rows']
    for f in manifest['files']:
        path = f['path']
        source = safe_path(base_root, path).read_bytes()
        require(sha(source) == NEW_SOURCES.get(path, f['sourceSha256']), 'Wrong original: ' + path)
        if path not in NEW_SOURCES:
            continue
        print('Porting', path, flush=True)
        names = name_map(source)
        if path == TEXT:
            legacy = safe_path(legacy_zh, path).read_bytes()
            require(sha(legacy) == f['targetSha256'], 'Wrong v0.95 r2 resource')
            translated = localize(source, names, baseline)
            target = repack(translated, transplant_font(legacy, names, baseline, ttf))
        else:
            target = repack(source, replay_ui(source, names))
        patch = make_patch(source, target)
        require(apply_patch(source, patch) == target, 'Delta readback failed')
        dest = safe_path(output, f['patch'])
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(patch)
        f.update(sourceSha256=sha(source), sourceBytes=len(source), targetSha256=sha(target),
                 targetBytes=len(target), patchSha256=sha(patch))
        print('Verified', f['patch'], len(patch), 'bytes', flush=True)
    manifest.update(version='v0.96', steamBuild=BUILD)
    save(output / 'patch-manifest.json', manifest)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ('base-root', 'legacy-zh', 'ttf', 'blast-dll', 'output'):
        parser.add_argument('--' + arg, required=True, type=Path)
    port(**vars(parser.parse_args()))
