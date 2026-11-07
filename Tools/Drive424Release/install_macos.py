"""Register startup and the manual-start link for an existing local Mac base."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import plistlib
import shlex
import subprocess
import sys
import tempfile

LABEL = 'com.perrinn.drive424.connection'
APP_ID = 'com.perrinn.drive424.launcher'
LSREGISTER = '/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister'


def launcher_source(tool, python):
    command = shlex.join([str(python), '-B', str(tool / 'start_connection.py')])
    quoted = json.dumps(command, ensure_ascii=False)
    return ('on run\n  do shell script ' + quoted + '\nend run\n'
            'on open location driveURL\n'
            '  if driveURL is "perrinn-drive424://start" then\n'
            '    do shell script ' + quoted + '\n'
            '  end if\nend open location\n')


def agent_configuration(app):
    return {'Label': LABEL, 'ProgramArguments': ['/usr/bin/open', '-g', str(app)],
            'RunAtLoad': True, 'LimitLoadToSessionType': 'Aqua'}


def check_installation(tool):
    for name in ('serve.py', 'start_connection.py', 'release_store.py', 'native_consent.py', 'native_window.py', 'release.json'):
        if not (tool / name).is_file():
            raise RuntimeError('Drive 424 connection setup is incomplete.')
    player = tool.parent.parent / 'Builds/Drive424/Nordschleife/Player'
    shared = tool.parent.parent / 'Builds/Drive424/Base/Player'
    if (shared / 'Drive424.app/Contents/MacOS/Drive424').is_file():player = shared
    marker = player / 'content-api.json'
    if marker.stat().st_size > 1024:
        raise RuntimeError('Invalid Drive 424 base marker.')
    config = json.loads(marker.read_text())
    assembly = player / 'Drive424.app/Contents/Resources/Data/Managed/Assembly-CSharp.dll'
    if (not os.access(player / 'Drive424.app/Contents/MacOS/Drive424', os.X_OK)
            or config.get('contentApi') != 2 or config.get('settingsSchema') != 1
            or hashlib.sha256(assembly.read_bytes()).hexdigest() != config.get('assemblySha256')):
        raise RuntimeError('Build the compatible Drive 424 Mac base before enabling startup.')


def install(*, remove=False):
    if sys.platform != 'darwin':
        raise RuntimeError('This setup needs macOS.')
    tool = Path(__file__).resolve().parent
    home = Path.home()
    app = home / 'Applications/PERRINN Drive 424.app'
    plist = home / 'Library/LaunchAgents' / (LABEL + '.plist')
    service = 'gui/' + str(os.getuid()) + '/' + LABEL
    loaded = subprocess.run(['/bin/launchctl', 'print', service], capture_output=True, timeout=10).returncode == 0
    if remove:
        if loaded:
            subprocess.run(['/bin/launchctl', 'bootout', service], check=True, timeout=10)
        plist.unlink(missing_ok=True)
        print('Automatic startup disabled. Start connection remains available in the browser.')
        return
    check_installation(tool)
    app.parent.mkdir(parents=True, exist_ok=True)
    plist.parent.mkdir(parents=True, exist_ok=True)
    if app.exists():
        existing = plistlib.loads((app / 'Contents/Info.plist').read_bytes())
        if existing.get('CFBundleIdentifier') != APP_ID:
            raise RuntimeError('The launcher location is already used by another application.')
    # Build before replacing the owned launcher. URLs can never supply a command or path.
    with tempfile.TemporaryDirectory(prefix='.drive424-setup-', dir=app.parent) as temporary:
        stage = Path(temporary)
        script = stage / 'launcher.applescript'
        script.write_text(launcher_source(tool, Path(sys.executable).resolve()))
        candidate = stage / 'Launcher.app'
        subprocess.run(['/usr/bin/osacompile', '-o', str(candidate), str(script)], check=True, timeout=30)
        info_path = candidate / 'Contents/Info.plist'
        info = plistlib.loads(info_path.read_bytes())
        info.update({'CFBundleIdentifier': APP_ID, 'CFBundleName': 'Drive 424', 'LSUIElement': True,
                     'CFBundleURLTypes': [{'CFBundleURLName': APP_ID, 'CFBundleURLSchemes': ['perrinn-drive424']}]})
        info_path.write_bytes(plistlib.dumps(info))
        subprocess.run(['/usr/bin/codesign', '--force', '--sign', '-', str(candidate)], check=True, timeout=30)
        previous = stage / 'Previous.app'
        if app.exists():
            app.rename(previous)
        try:
            candidate.rename(app)
            subprocess.run([LSREGISTER, '-f', str(app)], check=True, timeout=10)
        except Exception:
            if app.exists():
                app.rename(candidate)
            if previous.exists():
                previous.rename(app)
            raise
    if loaded:
        subprocess.run(['/bin/launchctl', 'bootout', service], check=True, timeout=10)
    temporary_plist = plist.with_suffix('.plist.tmp')
    temporary_plist.write_bytes(plistlib.dumps(agent_configuration(app)))
    temporary_plist.replace(plist)
    subprocess.run(['/bin/launchctl', 'bootstrap', 'gui/' + str(os.getuid()), str(plist)], check=True, timeout=10)
    # Also starts immediately for an already signed-in user; the launcher reuses a running connection.
    subprocess.run(['/usr/bin/open', '-g', str(app)], check=True, timeout=10)
    print('Drive 424 starts now and at Mac sign-in. Start connection is also available in the browser.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--remove', action='store_true', help='Disable automatic startup; retain manual start.')
    install(remove=parser.parse_args().remove)
