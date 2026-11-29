"""Assemble a bounded Windows installer from verified release outputs."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import zipfile
import time
from update_signature import public_key
from launcher_version import SOURCES, launcher_id
from player_build import verify_release_player

PYTHON_SHA = '90905e64a840557d8c1bc4f5b74db3d7ee85e3ffb217611cac1c7813acea4159'


def sha(path):
    value = hashlib.sha256()
    with path.open('rb') as source:
        while data := source.read(1024 * 1024):value.update(data)
    return value.hexdigest()



def verify_runtime_data(player):
    """A valid assembly marker alone does not establish a launchable player."""
    directory = Path(player)/'Drive424_Data/StreamingAssets/aa'
    data = {}
    for name in ('settings.json', 'catalog.json'):
        path = directory/name
        if not path.is_file() or path.stat().st_size > 1024**2:
            raise ValueError('Windows player is missing bounded Addressables startup data.')
        data[name] = json.loads(path.read_text(encoding='utf-8-sig'))
        if not isinstance(data[name], dict):raise ValueError('Invalid Addressables startup data.')
    settings, catalog = data['settings.json'], data['catalog.json']
    locations = settings.get('m_CatalogLocations')
    if (settings.get('m_buildTarget') != 'StandaloneWindows64'
            or settings.get('m_DisableCatalogUpdateOnStart') is not True
            or not isinstance(locations, list) or not any(isinstance(location, dict)
                and 'AddressablesMainContentCatalog' in location.get('m_Keys', [])
                and location.get('m_InternalId') == '{UnityEngine.AddressableAssets.Addressables.RuntimePath}/catalog.json'
                for location in locations)
            or not isinstance(catalog.get('m_ResourceProviderData'), list) or not catalog['m_ResourceProviderData']
            or not isinstance(catalog.get('m_InternalIds'), list) or not catalog['m_InternalIds']):
        raise ValueError('Windows player requires complete local Addressables startup data for Windows.')


def copy_player(source, destination):
    # Unity's generated symbols and crash/log output are not runtime payload.
    shutil.copytree(source, destination, ignore=shutil.ignore_patterns(
        '*_BurstDebugInformation_DoNotShip', 'mono_crash.*', '*.dmp', '*.log'))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--update-public-key', type=Path, help='Pinned release key; defaults to update-public-key.json')
    parser.add_argument('--update-sequence', type=int, help='Increasing release sequence; defaults to current Unix seconds')
    parser.add_argument('--build-root', type=Path, help='Verified Windows build output; defaults to NordschleifeWindows')
    parser.add_argument('--output', type=Path, help='New isolated candidate output; defaults to the build directory')
    parser.add_argument('--python-zip', type=Path, required=True)
    parser.add_argument('--makensis', type=Path, required=True, help='NSIS 3.13 compiler')
    args = parser.parse_args()
    tool = Path(__file__).resolve().parent
    build_root = (args.build_root or tool.parent.parent / 'Builds/Drive424/NordschleifeWindows').resolve()
    output = args.output.resolve() if args.output else build_root
    verify_release_player(build_root/'Player/Drive424_Data')
    if args.output:output.mkdir(parents=True,exist_ok=False)
    verify_runtime_data(build_root/'Player')
    marker=build_root/'Player/content-api.json'
    if marker.stat().st_size>1024:raise ValueError('Invalid base marker.')
    base=json.loads(marker.read_text())
    assembly=build_root/'Player/Drive424_Data/Managed/Assembly-CSharp.dll'
    required_tracks={'nordschleife','silverstone'}
    if (tool/'release-le-mans-windows.json').is_file():required_tracks.add('le-mans')
    if (tool/'release-spa-francorchamps-windows.json').is_file():required_tracks.add('spa-francorchamps')
    if (base.get('contentApi')!=2 or base.get('settingsSchema')!=1 or not required_tracks.issubset(base.get('tracks',[]))
            or sha(assembly)!=base.get('assemblySha256') or not (build_root/'Player/Drive424.exe').is_file()):
        raise ValueError('Select the compatible shared Windows base.')
    if args.python_zip.stat().st_size > 16 * 1024 ** 2 or sha(args.python_zip) != PYTHON_SHA:
        raise ValueError('Official Python 3.14.10 Windows x64 archive verification failed.')
    compiler_env = dict(os.environ, NSISDIR=str(args.makensis.resolve().parent))
    version = subprocess.run([str(args.makensis), '-VERSION'], check=True, capture_output=True, text=True, timeout=10, env=compiler_env).stdout.strip()
    if version != 'v3.13':raise ValueError('Use the documented NSIS 3.13 compiler/stubs.')
    stage = output / 'InstallerSource'
    if stage.exists():raise ValueError('Keep or remove the previous owned Setup output before rebuilding.')
    stage.mkdir()
    copy_player(build_root / 'Player', stage / 'Base')
    connection = stage / 'Connection'
    connection.mkdir()
    for name in SOURCES + ('release-windows.json', 'uninstall_windows.py'):
        shutil.copy2(tool / name, connection / name)
    silver = tool / 'release-silverstone-windows.json'
    if silver.is_file():shutil.copy2(silver, connection / silver.name)
    le_mans = tool / 'release-le-mans-windows.json'
    if le_mans.is_file():shutil.copy2(le_mans, connection / le_mans.name)
    spa = tool / 'release-spa-francorchamps-windows.json'
    if spa.is_file():shutil.copy2(spa, connection / spa.name)
    key_path = args.update_public_key or tool/'update-public-key.json'
    if key_path.stat().st_size > 2048:raise ValueError('Oversized public key.')
    key = public_key(json.loads(key_path.read_text()))
    sequence = args.update_sequence if args.update_sequence is not None else int(time.time())
    if not 0 < sequence <= 9007199254740991:raise ValueError('Invalid update sequence.')
    (connection/'updater.json').write_text(json.dumps({'key':key,'sequence':sequence})+'\n')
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
    shutil.copy2(tool / 'installer_update.py', stage / 'installer_update.py')
    shutil.copy2(args.makensis.resolve().parent / 'COPYING', stage / 'NSIS-LICENSE.txt')
    files = {}
    for path in stage.rglob('*'):
        if path.is_file() and path.parts[len(stage.parts)] in ('Base', 'Connection', 'Runtime'):
            if path.is_symlink() or len(files) >= 1024:raise ValueError('Unexpected setup file layout.')
            files[path.relative_to(stage).as_posix()] = {'size': path.stat().st_size, 'sha256': sha(path)}
    if sum(file['size'] for file in files.values()) > 1024 ** 3:raise ValueError('Setup exceeds 1 GiB expanded.')
    identity=hashlib.sha256(json.dumps({'files':files,'installer':sha(stage/'Install.py'),'installerUi':sha(tool/'windows-installer.nsi')},sort_keys=True,separators=(',',':')).encode()).hexdigest()
    version_file=connection/'launcher-id.txt';version_file.write_text(identity+'\n')
    files['Connection/launcher-id.txt']={'size':version_file.stat().st_size,'sha256':sha(version_file)}
    (stage / 'setup-files.json').write_text(json.dumps(files, sort_keys=True, indent=2) + '\n')
    package = output / 'Drive424Setup.exe'
    subprocess.run([str(args.makensis), '-WX', '-V2', '-DPAYLOAD=' + str(stage), '-DOUTPUT=' + str(package),
                    str(tool / 'windows-installer.nsi')], check=True, timeout=180, env=compiler_env)
    if package.stat().st_size > 256 * 1024 ** 2:raise ValueError('Installer exceeds the approved 256 MiB ceiling.')
    identity=launcher_id(connection,'windows',stage/'Base/content-api.json')
    releases={track:json.loads((connection/name).read_text())['id'] for track,name in
              [('nordschleife','release-windows.json'),('silverstone','release-silverstone-windows.json'),('le-mans','release-le-mans-windows.json'),('spa-francorchamps','release-spa-francorchamps-windows.json')] if (connection/name).is_file()}
    (output/'launcher.json').write_text(json.dumps({'platform':'windows','launcherId':identity,'releases':releases,'contentProtocol':1},indent=2)+'\n')
    print(json.dumps({'launcherId':identity,'files': len(files), 'bytes': package.stat().st_size, 'sha256': sha(package), 'compiler': version}))


if __name__ == '__main__':main()
