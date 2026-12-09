"""An explicitly opened installer may retire only an approved, idle Drive 424 connection."""
import json
import os
from pathlib import Path
import re
import shlex
import secrets
import signal
import socket
import stat
import subprocess
import sys
import tempfile
import time
from urllib.error import HTTPError
from urllib.request import Request, build_opener, ProxyHandler, HTTPRedirectHandler

ORIGIN = 'https://www.perrinn.com'
ENDPOINT = 'http://127.0.0.1:42485/api/'


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, request, file, code, message, headers, url):
        raise RuntimeError('The local connection attempted a redirect.')


class InstallNotApproved(RuntimeError):
    pass


def handoff_file(data):
    folder = data / 'InstallerHandoff'
    folder.mkdir(mode=0o700, parents=True, exist_ok=True)
    info = folder.lstat()
    if not stat.S_ISDIR(info.st_mode) or info.st_uid != os.getuid() or info.st_mode & 0o077:
        raise RuntimeError('The Mac installer handoff folder is not private.')
    return folder / 'connection'


def publish_mac_handoff(data):
    path = handoff_file(data)
    secret = secrets.token_urlsafe(32)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as handle:
        temporary = Path(handle.name)
        try:
            handle.write(secret.encode('ascii'))
            handle.close()
            temporary.replace(path)
        finally:
            temporary.unlink(missing_ok=True)
    return path, secret


def mac_handoff_token():
    data = Path.home() / 'Library/Application Support/PERRINN/Drive424'
    path = handoff_file(data)
    with os.fdopen(os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK), 'rb') as handle:
        info = os.fstat(handle.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_uid != os.getuid() or info.st_mode & 0o077:
            raise RuntimeError('The Mac installer handoff file is not private.')
        token = handle.read(65)
    if not re.fullmatch(rb'[A-Za-z0-9_-]{43}', token):
        raise RuntimeError('The Mac installer handoff is invalid. Restart Drive 424 and try again.')
    return token.decode('ascii')


def supports_mac_installer():
    opener = build_opener(ProxyHandler({}), NoRedirect())
    try:
        with opener.open(Request(ENDPOINT + 'approve', method='OPTIONS', headers={'Origin': ORIGIN}), timeout=3) as response:
            return response.status == 204 and response.headers.get('X-Drive424-Mac-Installer') == '1'
    except OSError:
        return False


def request(path, body):
    headers = {'Origin': ORIGIN, 'Content-Type': 'application/json'}
    if request.token:
        headers['Authorization'] = 'Bearer ' + request.token
    # Never use a system HTTP proxy for native approval or send the token off loopback.
    opener = build_opener(ProxyHandler({}), NoRedirect())
    try:
        with opener.open(Request(ENDPOINT + path, data=json.dumps(body).encode(), headers=headers), timeout=45) as response:
            data = response.read(16385)
    except HTTPError as error:
        with error:
            if path == 'approve' and error.code == 403:
                raise InstallNotApproved('The Drive 424 connection did not authorize the update.') from None
            if error.code == 409:
                try:
                    reason = json.loads(error.read(1024)).get('error')
                except (ValueError, AttributeError, OSError):
                    reason = None
                if reason in ('Close the simulation before updating Drive 424.', 'The launcher is updating.'):
                    raise RuntimeError(reason) from None
                raise RuntimeError('Wait for the current Drive 424 operation to finish, then reopen the installer.') from None
            if error.code == 429:
                raise RuntimeError('Wait a minute before reopening the Drive 424 installer.') from None
        raise RuntimeError('The Drive 424 connection could not authorize the update. Reopen the installer.') from None
    if len(data) > 16384:
        raise RuntimeError('Invalid local connection response.')
    result = json.loads(data)
    if not isinstance(result, dict):
        raise RuntimeError('Invalid local connection response.')
    return result


request.token = None


def listening():
    if sys.platform == 'win32':
        # A closed Windows loopback port can take longer than our TCP deadline to
        # refuse a connection. Prove availability directly; any bind failure is
        # conservatively treated as occupied, never permission to replace files.
        with socket.socket() as probe:
            probe.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
            try:
                probe.bind(('127.0.0.1', 42485))
                return False
            except OSError:
                return True
    try:
        with socket.create_connection(('127.0.0.1', 42485), timeout=1):
            return True
    except ConnectionRefusedError:
        return False


def legacy_mac_process():
    """Resolve the old fixed launcher registration rather than guessing from a process name."""
    import plistlib
    app = Path.home() / 'Applications/PERRINN Drive 424.app'
    info = plistlib.loads((app / 'Contents/Info.plist').read_bytes())
    if info.get('CFBundleIdentifier') != 'com.perrinn.drive424.launcher':
        raise RuntimeError('Unrecognised old launcher.')
    source = subprocess.run(['/usr/bin/osadecompile', str(app / 'Contents/Resources/Scripts/main.scpt')],
                            check=True, capture_output=True, text=True, timeout=5).stdout
    if len(source) > 16384:
        raise RuntimeError('Invalid old launcher.')
    line = next(line.strip() for line in source.splitlines() if line.strip().startswith('do shell script '))
    command = shlex.split(json.loads(line[len('do shell script '):]))
    if len(command) != 3 or command[1] != '-B' or Path(command[2]).name != 'start_connection.py':
        raise RuntimeError('Unrecognised old launcher command.')
    found = subprocess.run(['/usr/sbin/lsof', '-nP', '-t', '-iTCP@127.0.0.1:42485', '-sTCP:LISTEN'],
                           check=True, capture_output=True, text=True, timeout=5).stdout.split()
    if len(found) != 1 or not found[0].isdigit():
        raise RuntimeError('Cannot identify the old connection.')
    pid = int(found[0])
    def process_value(field):
        return subprocess.run(['/bin/ps', '-ww', '-p', str(pid), '-o', field + '='], check=True,
                              capture_output=True, text=True, timeout=5).stdout.strip()
    expected = [command[0], '-B', str(Path(command[2]).with_name('serve.py'))]
    actual = shlex.split(process_value('args'))
    if (process_value('uid') != str(os.getuid()) or len(actual) != 3 or actual[1:] != expected[1:]
            or Path(actual[0]).resolve() != Path(expected[0]).resolve()):
        raise RuntimeError('The running connection does not match the installed launcher.')
    return pid


def windows_arguments(command):
    """Use Windows quoting rules, with a fixed input/argument budget and no shell execution."""
    import ctypes
    from ctypes import wintypes
    if not isinstance(command, str) or not command or len(command) > 8192 or '\0' in command:
        raise RuntimeError('Invalid old connection command.')
    shell = ctypes.WinDLL('shell32', use_last_error=True)
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    shell.CommandLineToArgvW.argtypes = [wintypes.LPCWSTR, ctypes.POINTER(ctypes.c_int)]
    shell.CommandLineToArgvW.restype = ctypes.POINTER(wintypes.LPWSTR)
    kernel.LocalFree.argtypes = [wintypes.HLOCAL]
    kernel.LocalFree.restype = wintypes.HLOCAL
    count = ctypes.c_int()
    arguments = shell.CommandLineToArgvW(command, ctypes.byref(count))
    if not arguments:
        raise RuntimeError('Cannot read the old connection command.')
    try:
        if count.value not in (2, 3):
            raise RuntimeError('The running connection does not match the installed launcher.')
        return list(arguments[:count.value])
    finally:
        kernel.LocalFree(arguments)


def windows_process_matches(process, root):
    """Recognise only the installed runtime and server, independent of path spelling/quoting."""
    if (not isinstance(process, dict) or type(process.get('ProcessId')) is not int
            or not 0 < process['ProcessId'] <= 0xffffffff
            or not isinstance(process.get('ExecutablePath'), str) or not process['ExecutablePath']):
        return False
    arguments = windows_arguments(process.get('CommandLine'))
    # The original installer started [pythonw.exe, serve.py]. Later startup/link
    # installers added -B. Accept only those two shipped forms, never other flags.
    if len(arguments) not in (2, 3) or (len(arguments) == 3 and arguments[1] != '-B'):
        return False
    runtime = (Path(root) / 'Runtime/pythonw.exe').resolve(strict=True)
    server = (Path(root) / 'Connection/serve.py').resolve(strict=True)
    # Resolve each absolute path: Windows may report short (8.3) names or different casing.
    # Extra interpreter flags/scripts remain forbidden, even for the correct executable.
    paths = [Path(process['ExecutablePath']), Path(arguments[0]), Path(arguments[-1])]
    return (all(path.is_absolute() for path in paths)
            and [path.resolve(strict=True) for path in paths] == [runtime, runtime, server])


def stop_legacy(root):
    """One-time migration from connections predating the authenticated update action."""
    if sys.platform == 'darwin':
        pid = legacy_mac_process()
        os.kill(pid, signal.SIGTERM)
    elif sys.platform == 'win32':
        import ctypes
        from ctypes import wintypes
        powershell = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
        script = ("$p=@(Get-NetTCPConnection -LocalAddress 127.0.0.1 -LocalPort 42485 -State Listen -ErrorAction Stop); "
                  "if($p.Count -ne 1){exit 1}; Get-CimInstance Win32_Process -Filter ('ProcessId='+$p[0].OwningProcess) | "
                  "Select-Object ProcessId,ExecutablePath,CommandLine | ConvertTo-Json -Compress")
        raw = subprocess.run([str(powershell), '-NoProfile', '-NonInteractive', '-Command', script],
                             check=True, capture_output=True, text=True, timeout=10).stdout
        if len(raw) > 8192:
            raise RuntimeError('Invalid old connection.')
        process = json.loads(raw)
        runtime = (Path(root) / 'Runtime/pythonw.exe').resolve()
        if not windows_process_matches(process, root):
            raise RuntimeError('The running connection does not match the installed launcher.')
        kernel = ctypes.WinDLL('kernel32', use_last_error=True)
        kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
        kernel.OpenProcess.restype = wintypes.HANDLE
        kernel.QueryFullProcessImageNameW.argtypes = [wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD)]
        kernel.TerminateProcess.argtypes = [wintypes.HANDLE, wintypes.UINT]
        kernel.CloseHandle.argtypes = [wintypes.HANDLE]
        kernel.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
        handle = kernel.OpenProcess(0x101001, False, process['ProcessId'])
        if not handle:
            raise RuntimeError('Cannot stop the old connection.')
        try:
            image = ctypes.create_unicode_buffer(32768); length = wintypes.DWORD(len(image))
            if (not kernel.QueryFullProcessImageNameW(handle, 0, image, ctypes.byref(length))
                    or Path(image.value).resolve() != runtime or not kernel.TerminateProcess(handle, 0)):
                raise RuntimeError('Cannot stop the old connection.')
            if kernel.WaitForSingleObject(handle, 5000) != 0:
                raise RuntimeError('The old connection did not exit in time.')
        finally:
            kernel.CloseHandle(handle)
    else:
        raise RuntimeError('Unsupported installation platform.')


def prepare_update(root, *, mac_installer=False):
    request.token = None
    if not listening():
        return False
    try:
        if mac_installer and supports_mac_installer():
            try:
                request.token = mac_handoff_token()
            except OSError:
                raise RuntimeError('The Mac installer handoff is unavailable. Restart Drive 424 and try again.') from None
            return retire_connection()
        pair = request('approve', {})
        token = pair.get('token')
        if (pair.get('platform') != ('windows' if sys.platform == 'win32' else 'macos')
                or not isinstance(token, str) or not re.fullmatch(r'[a-zA-Z0-9_-]{32,64}', token)):
            raise RuntimeError('Unrecognised running connection.')
        request.token = token
        releases = pair.get('releases', {'nordschleife': pair.get('releaseId')})
        if (not isinstance(releases, dict) or not 1 <= len(releases) <= 5
                or any(track not in ('nordschleife', 'silverstone', 'le-mans', 'spa-francorchamps', 'goodwood') for track in releases)):
            raise RuntimeError('Invalid running connection.')
        protocol_two = pair.get('launcherProtocol') == 2
        # The current Mac connection checks idleness and commits shutdown under the same lock.
        # Older connections still need status checks before their owned legacy process can retire.
        if not (mac_installer and protocol_two):
            for track in releases:
                status = request('status', {} if track == 'nordschleife' else {'track': track})
                if status.get('state') not in ('ready', 'not-installed', 'update-required', 'running'):
                    raise RuntimeError('Cannot verify that Drive 424 is closed.')
                if status['state'] == 'running' or status.get('runningTrack'):
                    raise RuntimeError('Close the simulation, then open the installer again.')
        if protocol_two:
            return retire_connection()
        stop_legacy(root)
        return wait_for_exit()
    finally:
        request.token = None


def retire_connection():
    if request('action', {'action': 'prepare-update'}).get('updating') is not True:
        raise RuntimeError('The connection could not prepare the update.')
    return wait_for_exit()


def wait_for_exit():
    # At most ten probes over five seconds, without stopping an unrelated process.
    for _ in range(10):
        if not listening():
            return True
        time.sleep(.5)
    raise RuntimeError('The old connection did not close. Try the installer again.')


def wait_ready(expected):
    """At most ten credential-free probes/35 seconds; an old listener cannot prove success."""
    if not re.fullmatch('[a-f0-9]{64}', expected):
        raise RuntimeError('Invalid installed package identity.')
    opener = build_opener(ProxyHandler({}), NoRedirect())
    for _ in range(10):
        try:
            with opener.open(Request(ENDPOINT + 'approve', method='OPTIONS', headers={'Origin': ORIGIN}), timeout=3) as response:
                if response.status == 204 and response.headers.get('X-Drive424-Version') == expected:
                    return
        except OSError:
            pass
        time.sleep(.5)
    raise RuntimeError('The updated connection did not start. The previous launcher will be restored.')
