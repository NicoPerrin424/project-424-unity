"""Self-contained current-user Mac launcher and explicit installer entrypoint."""
import json
import os
from pathlib import Path
import plistlib
import shutil
import socket
import subprocess
import sys
import tempfile

from installer_update import InstallNotApproved, listening, prepare_update, publish_mac_handoff, wait_ready
from serve import Connection
from browser_approval import BrowserApproval
from mac_update import install_update

APP_ID = 'com.perrinn.drive424.launcher'
LABEL = 'com.perrinn.drive424.connection'
LSREGISTER = '/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister'
RETURN_URL = 'https://www.perrinn.com/drive-424?setup=macos'


def installed_app():
    return Path.home() / 'Applications/PERRINN Drive 424.app'


def validate_bundle(app):
    info = plistlib.loads((app / 'Contents/Info.plist').read_bytes())
    if info.get('CFBundleIdentifier') != APP_ID:
        raise RuntimeError('The launcher location is already used by another application.')
    total = 0
    for count, path in enumerate(app.rglob('*'), 1):
        if count > 4096:
            raise RuntimeError('The installer contains too many files.')
        if path.is_symlink() and not path.resolve().is_relative_to(app.resolve()):
            raise RuntimeError('The installer contains an external link.')
        if path.is_file() and not path.is_symlink():
            total += path.stat().st_size
            if total > 1024 ** 3:
                raise RuntimeError('The expanded installer exceeds 1 GiB.')
    if not (app / 'Contents/Resources/Base/Drive424.app/Contents/MacOS/Drive424').is_file():
        raise RuntimeError('The simulation base is missing from setup.')


def run(arguments, **options):
    return subprocess.run(arguments, check=True, timeout=options.pop('timeout', 10), **options)


def install(app, *, approved_update=False):
    validate_bundle(app)
    target = installed_app()
    if target.exists():
        info = plistlib.loads((target / 'Contents/Info.plist').read_bytes())
        if info.get('CFBundleIdentifier') != APP_ID:
            raise RuntimeError('The launcher location is already used by another application.')
    target.parent.mkdir(parents=True, exist_ok=True)
    if shutil.disk_usage(target.parent).free < 2 * 1024 ** 3:
        raise RuntimeError('Drive 424 needs 2 GiB of free space to update safely.')
    # Stage the complete signed bundle before asking an existing connection to retire.
    with tempfile.TemporaryDirectory(prefix='.drive424-setup-', dir=target.parent) as temporary:
        candidate = Path(temporary) / target.name
        shutil.copytree(app, candidate, symlinks=True)
        validate_bundle(candidate)
        service = 'gui/' + str(os.getuid()) + '/' + LABEL
        loaded = subprocess.run(['/bin/launchctl', 'print', service], capture_output=True, timeout=10).returncode == 0
        previous = Path(temporary) / 'Previous.app'
        agent = Path.home() / 'Library/LaunchAgents' / (LABEL + '.plist')
        old_agent = agent.read_bytes() if agent.exists() else None
        configuration = {'Label': LABEL, 'ProgramArguments': [str(target / 'Contents/MacOS/Drive424Launcher'), '--serve'],
                         'RunAtLoad': True, 'LimitLoadToSessionType': 'Aqua'}
        try:
            same_agent = old_agent is not None and plistlib.loads(old_agent) == configuration
        except (ValueError, plistlib.InvalidFileException):
            same_agent = False
        reuse_registration = loaded and same_agent
        if approved_update:
            if listening():
                raise RuntimeError('The previous Drive 424 connection is still running. Try the update again.')
        else:
            try:
                retired = prepare_update(target, mac_installer=True)
            except InstallNotApproved:
                return
            if not retired and listening():
                raise RuntimeError('Drive 424 started during setup. Reopen the installer to update it.')
        try:
            if loaded and not reuse_registration:
                run(['/bin/launchctl', 'bootout', service])
            if target.exists():
                target.rename(previous)
            candidate.rename(target)
            run([LSREGISTER, '-f', str(target)])
            if not same_agent:
                agent.parent.mkdir(parents=True, exist_ok=True)
                temporary_agent = agent.with_suffix('.plist.tmp')
                temporary_agent.write_bytes(plistlib.dumps(configuration))
                temporary_agent.replace(agent)
            # The connection is approved and idle. Restart the retained job, also
            # retiring an instance still exiting after closing its loopback listener.
            # Allow launchd's minimum-runtime delay within a fixed 20-second deadline.
            if reuse_registration:
                run(['/bin/launchctl', 'kickstart', '-k', service], timeout=20)
            else:
                run(['/bin/launchctl', 'bootstrap', 'gui/' + str(os.getuid()), str(agent)])
            wait_ready((target/'Contents/Resources/Connection/launcher-id.txt').read_text().strip())
        except Exception:
            replaced = not candidate.exists()
            if replaced:
                if not reuse_registration:
                    subprocess.run(['/bin/launchctl', 'bootout', service], capture_output=True, timeout=10)
                target.rename(candidate)
            if previous.exists():
                previous.rename(target)
                subprocess.run([LSREGISTER, '-f', str(target)], capture_output=True, timeout=10)
            if old_agent is None:
                agent.unlink(missing_ok=True)
            else:
                if not same_agent:
                    agent.write_bytes(old_agent)
                if loaded:
                    if reuse_registration:
                        # Restart the restored app, terminating any failed replacement.
                        command = ['/bin/launchctl', 'kickstart'] + (['-k'] if replaced else []) + [service]
                    else:
                        command = ['/bin/launchctl', 'bootstrap', 'gui/' + str(os.getuid()), str(agent)]
                    subprocess.run(command, timeout=20 if reuse_registration else 10)
            raise
    run(['/usr/bin/open', RETURN_URL])


def main(arguments=None):
    arguments = sys.argv[1:] if arguments is None else arguments
    if arguments not in ([], ['--serve'], ['--self-check'], ['--install-update'], ['--forget-browser'], ['perrinn-drive424://start']):
        raise ValueError('Unsupported Drive 424 link.')
    if not getattr(sys, 'frozen', False) or sys.platform != 'darwin':
        raise RuntimeError('Use the packaged Drive 424 Mac launcher.')
    app = Path(sys.executable).resolve().parents[2]
    if arguments == ['--forget-browser']:
        BrowserApproval(Path.home() / 'Library/Application Support/PERRINN/Drive424').forget()
        run(['/usr/bin/osascript', '-e', 'display alert "Drive 424" message "Remembered browser permission removed."'])
    elif arguments == ['--install-update']:
        if app != installed_app().resolve():raise ValueError('Use the installed launcher to verify updates.')
        install_update(app, install)
    elif arguments == ['--self-check']:
        import http.client
        import threading
        with tempfile.TemporaryDirectory(prefix='drive424-self-check-') as data:
            server=Connection(app/'Contents/Resources/Connection',data=Path(data),port=0)
            thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
            try:
                if not server.launcher_id or any(not server.base_compatible(track) for track in server.stores):
                    raise RuntimeError('Packaged base verification failed.')
                client=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=3)
                try:
                    client.request('OPTIONS','/api/approve',headers={'Origin':'https://www.perrinn.com'})
                    response=client.getresponse();response.read()
                    if response.status!=204 or response.getheader('X-Drive424-Version')!=server.launcher_id:
                        raise RuntimeError('Packaged version probe failed.')
                finally:client.close()
                # Exercise the actual frozen authorization path with isolated data.
                # No native dialog, download, player or cloud action is permitted here.
                for body, expected in (({}, 200), ({'resumeOnly': True}, 403)):
                    client=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=3)
                    try:
                        client.request('POST','/api/approve',body=json.dumps(body),
                            headers={'Origin':'https://www.perrinn.com','Content-Type':'application/json'})
                        response=client.getresponse();reply=json.loads(response.read())
                        if response.status!=expected or expected==200 and not reply.get('token'):
                            raise RuntimeError('Packaged app-action authorization failed.')
                    finally:client.close()
            finally:server.shutdown();server.server_close();thread.join(timeout=3)
    elif arguments == ['--serve']:
        server = Connection(app / 'Contents/Resources/Connection')
        handoff = None
        try:
            try:
                handoff, server.installer_secret = publish_mac_handoff(server.store.root)
            except (OSError, RuntimeError):
                if sys.stderr:
                    print('Private installer handoff unavailable. Manual approval is required.', file=sys.stderr)
            server.serve_forever()
        finally:
            if handoff is not None:
                handoff.unlink(missing_ok=True)
            server.closing.set(); server.stop(server.pending); server.server_close()
    elif app != installed_app().resolve():
        install(app)
    else:
        try:
            with socket.create_connection(('127.0.0.1', 42485), timeout=1):
                return
        except ConnectionRefusedError:
            data = Path.home() / 'Library/Application Support/PERRINN/Drive424'
            data.mkdir(parents=True, exist_ok=True)
            with (data / 'connection.log').open('ab') as log:
                subprocess.Popen([sys.executable, '--serve'], stdin=subprocess.DEVNULL, stdout=log,
                                 stderr=log, start_new_session=True, close_fds=True)


if __name__ == '__main__':
    try:
        main()
    except Exception as error:
        if '--self-check' in sys.argv:
            if sys.stderr:print(error,file=sys.stderr)
            sys.exit(1)
        subprocess.run(['/usr/bin/osascript', '-e', 'display alert "Drive 424" message ' + json.dumps(str(error))], timeout=45)
        sys.exit(1)
