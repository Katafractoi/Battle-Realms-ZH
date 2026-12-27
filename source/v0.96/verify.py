"""Read back installed resources and compare them with the frozen source + additions."""
import argparse
import json
import re
from collections import defaultdict
from pathlib import Path

from port import (ACTIVATED, HERE, TEXT, UI, V95, core, load, name_map, parse_lfr,
                  raw_entry, read_additions, records, require, safe_path, sha)


def verify(root, blast_dll):
    core.DEC = core.decoder(blast_dll.resolve())
    manifest = load(HERE / 'resources/patch-manifest.json')
    old = defaultdict(list)
    for row in load(V95 / 'translations/baseline.json')['rows']:
        old[row['archive']].append(row)
    extra = read_additions()
    chars = set()
    kept = chinese = added = activated = 0
    for f in manifest['files']:
        rel = f['path']
        blob = safe_path(root, rel).read_bytes()
        require(sha(blob) == f['targetSha256'], 'Not the selected target: ' + rel)
        if rel == UI:
            paths = name_map(blob)
            for r in load(V95 / 'ui/byte-edits.json')['entries']:
                raw = raw_entry(blob, paths[r['resource']])
                require(sha(raw) == r['targetRawSha256'], 'UI edit mismatch: ' + r['resource'])
            continue
        if rel == TEXT:
            paths = name_map(blob)
            font = parse_lfr(raw_entry(blob, paths['Fonts\\KeepTalking6.LFR']))
            layout = load(V95 / 'font/layout.json')
            require(len(font[3]) == len(layout['groups']) == 10, 'Font groups changed')
            for group, saved in zip(font[3], layout['groups']):
                glyphs = {g[1]: g for g in group[3]}
                require([g[1] for g in group[3]] == sorted(glyphs), 'Unsorted or duplicate glyph')
                require(group[:3] == saved[:3] and all(glyphs.get(g[1]) == tuple(g) for g in saved[3]),
                        'Legacy glyph metrics or atlas assignments changed')
                require(all('Fonts\\' + name in paths for name in group[2]), 'Missing atlas')
            old_keys = {(r['resource'].split('\\')[-1], r['id']) for r in old[rel]}
            entries = {i for name, i in paths.items() if name.startswith('Text\\ENG\\')}
        else:
            entries = {r['entry'] for r in old[rel] if r['kind'] == 'lte'}
        tables = {}
        for i in entries:
            data = list(records(raw_entry(blob, i)))
            tables[i] = {ident: (m, text) for ident, m, text, _ in data}
            require(len(tables[i]) == len(data), f'Duplicate ID: {rel}#{i}')
        if rel == TEXT:
            actual = {(name.split('\\')[-1], ident)
                      for name, i in paths.items() if i in entries for ident in tables[i]}
            require(actual == old_keys | extra.keys(), 'Unexpected English record set')
            for (name, ident), r in extra.items():
                i = paths['Text\\ENG\\' + name]
                require(tables[i][ident] == (0, r['chinese']), f'New string mismatch: {name} {ident}')
                chars.update(r['chinese'])
                if (name, ident) == ACTIVATED:
                    activated += 1
                else:
                    added += 1
        for r in old.pop(rel):
            if r['kind'] == 'lte':
                if rel == TEXT and (r['resource'].split('\\')[-1], r['id']) == ACTIVATED:
                    require(r['english'] == r['rawText'] == 'y', 'Not an unused placeholder')
                    continue
                i = paths[r['resource']] if rel == TEXT else r['entry']
                marker, text = tables[i][r['id']]
                require(marker == r['marker'], 'Marker changed: ' + r['key'])
            elif r['kind'] == 'map_title':
                text = core.map_title(raw_entry(blob, r['entry']))[0]
            else:
                text, = re.findall(r'(?m)^Name=([^\r\n]*)', blob.decode('cp936'))
            require(text == r['rawText'], 'Prior translation changed: ' + r['key'])
            chars.update(text)
            kept += 1
            chinese += bool(re.search('[\u3400-\u9fff]', text))
    require(not old and (kept, added, activated) == (6582, 112, 1), 'Incomplete verification')
    missing = chars - set('\r\n\t') - set(map(chr, font[4]))
    require(not missing, 'Missing glyphs: ' + ''.join(sorted(missing)))
    return dict(steamBuild=manifest['steamBuild'], verifiedFiles=len(manifest['files']),
                unchangedRecords=kept, unchangedChineseRecords=chinese,
                activatedPlaceholders=activated, newRecords=added, totalRecords=kept+added+activated,
                fontSizes=len(font[3]), codepoints=len(font[4]), missingGlyphs=0)


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--root', required=True, type=Path)
    p.add_argument('--blast-dll', required=True, type=Path)
    print(json.dumps(verify(**vars(p.parse_args())), indent=2))
