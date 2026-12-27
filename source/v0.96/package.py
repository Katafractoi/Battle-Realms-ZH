"""Assemble the redistributable ZIP, without a game, TTF or third-party build tool."""
import argparse
import hashlib
import json
import os
import subprocess
import tempfile
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
V95 = HERE.parent / 'v0.95'
ZIP_NAME = 'BRZH-v0.96-Steam-build27655118.zip'


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()


def package(output):
    if output.exists():
        raise FileExistsError(output)
    manifest = HERE / 'resources/patch-manifest.json'
    compatibility = HERE / 'installer/compatibility.json'
    cs = HERE / 'installer/BRZH-installer.cs'
    src = cs.read_text(encoding='utf-8')
    for key, path in [('ManifestDigest', manifest), ('CompatibilityDigest', compatibility)]:
        if f'const string {key}="{digest(path)}";' not in src:
            raise ValueError('Installer lock mismatch: ' + path.name)
    m = json.loads(manifest.read_bytes())
    if m['steamBuild'] != '27655118' or m['version'] != 'v0.96' or len(m['files']) != 37:
        raise ValueError('Unexpected build or file count')
    files = {'patch-manifest.json': manifest, 'compatibility.json': compatibility,
             'README.txt': HERE / 'installer/player-README.txt', '源码/BR汉化安装器.cs': cs}
    for i, f in enumerate(m['files']):
        name = f'patches/{i:02d}.brzh.gz'
        root = HERE if f['path'].startswith('Interface\\') else V95
        path = root / 'resources' / name
        if f['patch'] != name or digest(path) != f['patchSha256']:
            raise ValueError('Wrong patch: ' + name)
        files[name] = path
    for name in ('《吉祥宋》字体必读声明及使用范畴.txt', '字体圈欣意吉祥宋授权证书.jpg'):
        files['许可/' + name] = V95 / 'licenses/jixiang' / name
    info = dict(version=m['version'], installerRevision='r1', steamAppId='1025600',
                verifiedSteamBuildId=m['steamBuild'], verifiedResourceCount=len(m['files']),
                resourceManifestSha256=digest(manifest), compatibilityManifestSha256=digest(compatibility),
                unchangedDeltasFromV095=35, addedInterfaceRecords=112, activatedPlaceholders=1)
    compiler = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as tmp:
        exe = Path(tmp) / 'BR汉化安装器.exe'
        subprocess.run([str(compiler), '/nologo', '/codepage:65001', '/target:exe', '/platform:anycpu',
                        '/reference:System.Web.Extensions.dll', '/out:' + str(exe), str(cs)], check=True)
        files[exe.name] = exe
        tmp_zip = Path(tmp) / ZIP_NAME
        with zipfile.ZipFile(tmp_zip, 'x', compression=zipfile.ZIP_DEFLATED, compresslevel=9) as z:
            for name, path in files.items():
                z.write(path, name)
            z.writestr('build-info.json', json.dumps(info, indent=2) + '\n')
        with zipfile.ZipFile(tmp_zip) as z:
            if z.testzip() or len(z.namelist()) != 45:
                raise ValueError('Bad player ZIP')
        tmp_zip.rename(output)
    print(output, output.stat().st_size, 'bytes')


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--output', type=Path, default=Path(ZIP_NAME))
    package(p.parse_args().output.resolve())
