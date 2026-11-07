"""Assemble a bounded Windows installer from verified release outputs."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import zipfile

PYTHON_SHA = '90905e64a840557d8c1bc4f5b74db3d7ee85e3ffb217611cac1c7813acea4159'


def sha(path):
    value = hashlib.sha256()
    with path.open('rb') as source:
        while data := source.read(1024 * 1024):value.update(data)
    return value.hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--build-root', type=Path, help='Verified Windows build output; defaults to NordschleifeWindows')
    parser.add_argument('--python-zip', type=Path, required=True)
    parser.add_argument('--makensis', type=Path, required=True, help='NSIS 3.13 compiler')
    args = parser.parse_args()
    tool = Path(__file__).resolve().parent
    output = (args.build_root or tool.parent.parent / 'Builds/Drive424/NordschleifeWindows').resolve()
    if args.python_zip.stat().st_size > 16 * 1024 ** 2 or sha(args.python_zip) != PYTHON_SHA:
        raise ValueError('Official Python 3.14.10 Windows x64 archive verification failed.')
    compiler_env = dict(os.environ, NSISDIR=str(args.makensis.resolve().parent))
    version = subprocess.run([str(args.makensis), '-VERSION'], check=True, capture_output=True, text=True, timeout=10, env=compiler_env).stdout.strip()
    if version != 'v3.13':raise ValueError('Use the documented NSIS 3.13 compiler/stubs.')
    stage = output / 'InstallerSource'
    if stage.exists():raise ValueError('Keep or remove the previous owned Setup output before rebuilding.')
    stage.mkdir()
    shutil.copytree(output / 'Player', stage / 'Base')
    connection = stage / 'Connection'
    connection.mkdir()
    for name in ('serve.py', 'start_connection.py', 'release_store.py', 'native_consent.py', 'native_window.py', 'release-windows.json'):
        shutil.copy2(tool / name, connection / name)
    silver = tool / 'release-silverstone-windows.json'
    if silver.is_file():shutil.copy2(silver, connection / silver.name)
    runtime = stage / 'Runtime'
    runtime.mkdir()
    with zipfile.ZipFile(args.python_zip) as archive:
        items = archive.infolist()
        if len(items) > 128 or sum(item.file_size for item in items) > 64 * 1024 ** 2:
            raise ValueError('Unexpected embedded runtime size.')
        if any(Path(item.filename).is_absolute() or '..' in Path(item.filename).parts for item in items):
            raise ValueError('Unexpected embedded runtime path.')
        archive.extractall(runtime)
    (runtime / 'python314._pth').write_text('python314.zip\n.\n../Connection\n')
    shutil.copy2(tool / 'install_windows.py', stage / 'Install.py')
    shutil.copy2(args.makensis.resolve().parent / 'COPYING', stage / 'NSIS-LICENSE.txt')
    files = {}
    for path in stage.rglob('*'):
        if path.is_file() and path.parts[len(stage.parts)] in ('Base', 'Connection', 'Runtime'):
            if path.is_symlink() or len(files) >= 1024:raise ValueError('Unexpected setup file layout.')
            files[path.relative_to(stage).as_posix()] = {'size': path.stat().st_size, 'sha256': sha(path)}
    if sum(file['size'] for file in files.values()) > 1024 ** 3:raise ValueError('Setup exceeds 1 GiB expanded.')
    (stage / 'setup-files.json').write_text(json.dumps(files, sort_keys=True, indent=2) + '\n')
    package = output / 'Drive424Setup.exe'
    subprocess.run([str(args.makensis), '-WX', '-V2', '-DPAYLOAD=' + str(stage), '-DOUTPUT=' + str(package),
                    str(tool / 'windows-installer.nsi')], check=True, timeout=180, env=compiler_env)
    if package.stat().st_size > 256 * 1024 ** 2:raise ValueError('Installer exceeds the approved 256 MiB ceiling.')
    print(json.dumps({'files': len(files), 'bytes': package.stat().st_size, 'sha256': sha(package), 'compiler': version}))


if __name__ == '__main__':main()
