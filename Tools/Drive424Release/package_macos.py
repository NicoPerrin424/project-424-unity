"""Build an independent Mac installer; Python/PyInstaller are build-time dependencies only."""
import argparse
import hashlib
import json
from pathlib import Path
import plistlib
import shutil
import subprocess
import sys
import time
from update_signature import public_key

from launcher_version import SOURCES, launcher_id
from player_build import verify_release_player


def sign_bundle(app, identity=None):
    command = ['/usr/bin/codesign', '--force', '--deep', '--sign', identity or '-']
    if identity:
        command += ['--options', 'runtime', '--timestamp']
    subprocess.run(command + [str(app)], check=True, timeout=120)
    subprocess.run(['/usr/bin/codesign', '--verify', '--deep', '--strict', str(app)], check=True, timeout=30)


def sign_payload(app, identity=None):
    # The Unity player lives in Resources, outside codesign's normal nested-code
    # locations. Sign it explicitly before sealing the enclosing launcher.
    sign_bundle(app/'Contents/Resources/Base/Drive424.app', identity)
    sign_bundle(app, identity)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--build-root', type=Path, required=True, help='Compatible Player/content-api.json output')
    parser.add_argument('--output', type=Path, required=True, help='New, empty candidate output directory')
    parser.add_argument('--update-public-key', type=Path, help='Pinned PERRINN release public key')
    parser.add_argument('--update-sequence', type=int, help='Increasing release sequence; defaults to Unix seconds')
    parser.add_argument('--signing-identity', help='Optional Developer ID Application identity; omit for free ad hoc signed direct distribution')
    parser.add_argument('--notary-profile', help='Existing notarytool keychain profile; no credentials are accepted')
    args = parser.parse_args()
    if sys.platform != 'darwin':
        raise RuntimeError('Build the Mac installer on macOS.')
    verify_release_player(args.build_root/'Player/Drive424.app/Contents/Resources/Data')
    if sys.version_info[:3] != (3, 14, 10):
        raise RuntimeError('Build with the verified official universal2 Python 3.14.10 runtime.')
    import PyInstaller
    if PyInstaller.__version__ != '6.22.3':
        raise RuntimeError('Use the documented PyInstaller 6.22.3 build environment.')
    if args.notary_profile and not args.signing_identity:
        raise ValueError('Notarization needs a Developer ID signing identity.')
    tool = Path(__file__).resolve().parent
    output = args.output.resolve()
    if output.exists():
        raise ValueError('Use a new candidate output directory; existing builds are never overwritten.')
    output.mkdir(parents=True)
    command = [sys.executable, '-m', 'PyInstaller', '--noconfirm', '--clean', '--onedir', '--windowed',
               '--target-arch', 'universal2', '--argv-emulation', '--name', 'Drive424Launcher', '--osx-bundle-identifier', 'com.perrinn.drive424.launcher',
               '--add-data', str(tool / 'setup_defaults_catalogue.json') + ':.',
               '--distpath', str(output / 'dist'), '--workpath', str(output / 'work'), '--specpath', str(output),
               str(tool / 'mac_launcher.py')]
    subprocess.run(command, check=True, timeout=180)
    image_root=output/'image-root';image_root.mkdir()
    app=image_root/'Drive 424.app'
    (output/'dist/Drive424Launcher.app').rename(app)
    info_path = app / 'Contents/Info.plist'
    info = plistlib.loads(info_path.read_bytes())
    info.update({'LSUIElement': True, 'CFBundleDisplayName': 'Drive 424',
                 'CFBundleURLTypes': [{'CFBundleURLName': 'com.perrinn.drive424.launcher',
                                      'CFBundleURLSchemes': ['perrinn-drive424']}]})
    info_path.write_bytes(plistlib.dumps(info))
    resources = app / 'Contents/Resources'
    connection = resources / 'Connection'; connection.mkdir()
    for name in SOURCES + ('release.json', 'release-silverstone.json'):
        shutil.copy2(tool / name, connection / name)
    if (tool/'release-le-mans.json').is_file():
        shutil.copy2(tool/'release-le-mans.json', connection/'release-le-mans.json')
    if (tool/'release-spa-francorchamps.json').is_file():
        shutil.copy2(tool/'release-spa-francorchamps.json', connection/'release-spa-francorchamps.json')
    key_path = args.update_public_key or tool/'update-public-key.json'
    if key_path.stat().st_size > 2048:raise ValueError('Oversized public key.')
    key = public_key(json.loads(key_path.read_text()))
    sequence = args.update_sequence if args.update_sequence is not None else int(time.time())
    if type(sequence) is not int or not 0 < sequence <= 9007199254740991:raise ValueError('Invalid update sequence.')
    (connection/'updater.json').write_text(json.dumps({'key': key, 'sequence': sequence})+'\n')
    shutil.copytree(args.build_root.resolve() / 'Player', resources / 'Base', symlinks=True)
    from mac_launcher import validate_bundle
    validate_bundle(app)
    # A package identity includes the bundled runtime/base as well as the connection.
    digest=hashlib.sha256()
    for path in sorted(app.rglob('*')):
        digest.update(path.relative_to(app).as_posix().encode()+b'\0')
        if path.is_symlink():digest.update(str(path.readlink()).encode())
        elif path.is_file():
            with path.open('rb') as source:
                while data:=source.read(1024*1024):digest.update(data)
    (connection/'launcher-id.txt').write_text(digest.hexdigest()+'\n')
    from serve import Connection
    server = Connection(connection, data=output / 'validation-data', confirm=lambda *_: False, port=0)
    try:
        if any(not server.base_compatible(track) for track in server.stores):
            raise ValueError('The selected base is incompatible with the packaged circuits.')
        identity = server.launcher_id
        releases = {track: store.config['id'] for track, store in server.stores.items()}
    finally:
        server.server_close()
    sign_payload(app, args.signing_identity)
    subprocess.run([str(app/'Contents/MacOS/Drive424Launcher'),'--self-check'],check=True,timeout=30)
    # A distinct installer identity prevents Launch Services from routing an update
    # into an already-running connection with the same application identity.
    # Resolve the executing bundle even when older installer images are mounted.
    script=output/'installer.applescript'
    script.write_text(
        'use framework "Foundation"\n'
        'use scripting additions\n'
        'on run\n'
        "  set bundlePath to (current application's NSBundle's mainBundle()'s bundlePath()) as text\n"
        '  set launcherPath to bundlePath & "/Contents/Resources/Payload/Drive 424.app/Contents/MacOS/Drive424Launcher"\n'
        '  do shell script quoted form of launcherPath\n'
        'end run\n'
    )
    installer=image_root/'Install Drive 424.app'
    subprocess.run(['/usr/bin/osacompile','-o',str(installer),str(script)],check=True,timeout=30)
    installer_info=installer/'Contents/Info.plist'
    info=plistlib.loads(installer_info.read_bytes())
    info.update({'CFBundleIdentifier':'com.perrinn.drive424.installer','CFBundleDisplayName':'Install Drive 424','LSUIElement':True})
    installer_info.write_bytes(plistlib.dumps(info))
    payload=installer/'Contents/Resources/Payload';payload.mkdir()
    app.rename(payload/app.name)
    sign_bundle(installer, args.signing_identity)
    image = output / 'Drive424Setup.dmg'
    subprocess.run(['/usr/bin/hdiutil', 'create', '-volname', 'Drive 424', '-srcfolder', str(image_root),
                    '-format', 'UDZO', str(image)], check=True, timeout=120)
    if image.stat().st_size > 256 * 1024 ** 2:
        raise ValueError('Installer exceeds the 256 MiB limit.')
    if args.notary_profile:
        subprocess.run(['/usr/bin/xcrun', 'notarytool', 'submit', str(image), '--keychain-profile', args.notary_profile,
                        '--wait', '--timeout', '10m'], check=True, timeout=660)
        subprocess.run(['/usr/bin/xcrun', 'stapler', 'staple', str(image)], check=True, timeout=60)
        subprocess.run(['/usr/bin/xcrun', 'stapler', 'validate', str(image)], check=True, timeout=60)
    manifest = {'platform': 'macos', 'launcherId': identity, 'releases': releases, 'contentProtocol': 1,
                'notarized': bool(args.notary_profile), 'setup': str(image)}
    (output / 'launcher.json').write_text(json.dumps(manifest, indent=2) + '\n')
    print(json.dumps(manifest))


if __name__ == '__main__':
    main()
