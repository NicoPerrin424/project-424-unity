"""Install the approved Windows test package for the current user only."""
import ctypes
import hashlib
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import time
from installer_update import prepare_update, wait_ready, listening


def digest(path):
    sha = hashlib.sha256()
    with path.open('rb') as source:
        while data := source.read(1024 * 1024):
            sha.update(data)
    return sha.hexdigest()


def checked_files(source):
    manifest = source / 'setup-files.json'
    if manifest.stat().st_size > 512 * 1024:
        raise ValueError('Invalid setup manifest.')
    files = json.loads(manifest.read_text())
    if not isinstance(files, dict) or not 1 <= len(files) <= 1024:
        raise ValueError('Invalid setup file count.')
    total = 0
    for name, expected in files.items():
        relative = Path(name)
        if relative.is_absolute() or '..' in relative.parts or relative.parts[0] not in ('Base', 'Connection', 'Runtime'):
            raise ValueError('Unexpected setup path.')
        path = source / relative
        if path.is_symlink() or not path.is_file() or path.stat().st_size != expected['size']:
            raise ValueError('Setup is incomplete. Extract the entire ZIP first.')
        total += expected['size']
        if total > 1024 ** 3 or digest(path) != expected['sha256']:
            raise ValueError('Setup verification failed. Download it again from Drive 424.')
    return files, total


def register_start_link(root):
    import winreg
    command = subprocess.list2cmdline([str(root / 'Runtime/pythonw.exe'), '-B',
                                     str(root / 'Connection/start_connection.py'), '%1'])
    # Quote the URI even when list2cmdline does not need quotes for the placeholder itself.
    command = command.removesuffix('%1') + '"%1"'
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, r'Software\Classes\perrinn-drive424') as key:
        winreg.SetValueEx(key, '', 0, winreg.REG_SZ, 'URL:Drive 424 connection')
        winreg.SetValueEx(key, 'URL Protocol', 0, winreg.REG_SZ, '')
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, r'Software\Classes\perrinn-drive424\shell\open\command') as key:
        winreg.SetValueEx(key, '', 0, winreg.REG_SZ, command)


def install(*, show_completion=True, automated=False):
    if sys.platform != 'win32' or sys.maxsize <= 2 ** 32:
        raise RuntimeError('This setup needs 64-bit Windows 10 or 11.')
    source = Path(__file__).resolve().parent
    files, total = checked_files(source)
    root = Path(os.environ['LOCALAPPDATA']) / 'PERRINN' / 'Drive424'
    root.mkdir(parents=True, exist_ok=True)
    if shutil.disk_usage(root).free < total + 128 * 1024 ** 2:
        raise RuntimeError('Not enough free space to install Drive 424.')
    stage = root / ('.setup-' + str(time.time_ns()))
    stage.mkdir()
    backups = []
    promoted = []
    process = None
    previous = (root/'Runtime/pythonw.exe').is_file()
    retired = False
    try:
        for name in files:
            target = stage / name
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(source / name, target)
        if automated:
            # The approving connection shuts itself down after spawning the verified setup.
            for _ in range(10):
                if not listening():break
                time.sleep(.5)
            else:raise RuntimeError('The old connection did not close. Try again.')
        else:prepare_update(root)
        with socket.socket() as probe:
            probe.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
            probe.bind(('127.0.0.1', 42485))
        retired = True
        for folder in ('Base', 'Runtime', 'Connection'):
            target = root / folder
            if target.exists():
                backup = root / (folder + '-before-setup-' + str(time.time_ns()))
                target.rename(backup)
                backups.append((target, backup))
            (stage / folder).rename(target)
            promoted.append(target)
        python = root / 'Runtime/pythonw.exe'
        # Track the actual connection process so failed startup can stop only this child.
        server = root / 'Connection/serve.py'
        def quote(value):
            return "'" + str(value).replace("'", "''") + "'"
        # Startup and desktop open the launcher. The Start menu also offers local revocation.
        start_arguments = subprocess.list2cmdline(['-B', str(root / 'Connection/start_connection.py')])
        script = ("$s=New-Object -ComObject WScript.Shell; "
                  "$drive424Folders=@([Environment]::GetFolderPath('Desktop'),[Environment]::GetFolderPath('Startup')); "
                  "foreach($drive424Folder in $drive424Folders) { "
                  "$l=$s.CreateShortcut([IO.Path]::Combine($drive424Folder,'Drive 424.lnk')); "
                  "$l.TargetPath=" + quote(python) + "; $l.Arguments=" + quote(start_arguments) +
                  "; $l.WorkingDirectory=" + quote(root / 'Connection') + "; $l.Save() }; "
                  "$programs=[Environment]::GetFolderPath('Programs'); "
                  "$l=$s.CreateShortcut([IO.Path]::Combine($programs,'Drive 424 - Forget this browser.lnk')); "
                  "$l.TargetPath=" + quote(python) + "; $l.Arguments=" + quote(start_arguments + ' --forget-browser') +
                  "; $l.WorkingDirectory=" + quote(root / 'Connection') + "; $l.Save()")
        powershell = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
        subprocess.run([str(powershell), '-NoProfile', '-NonInteractive', '-Command', script], check=True, timeout=10)
        register_start_link(root)
        with (root / 'connection.log').open('ab') as log:
            process = subprocess.Popen([str(python), '-B', str(server)], cwd=root / 'Connection', stdin=subprocess.DEVNULL,
                             stdout=log, stderr=log, close_fds=True,
                             creationflags=subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP)
        wait_ready((root/'Connection/launcher-id.txt').read_text().strip())
    except Exception:
        if process and process.poll() is None:
            process.terminate();process.wait(timeout=5)
        for target in reversed(promoted):
            target.rename(stage / target.name)
        for target, backup in reversed(backups):
            backup.rename(target)
        if retired and previous:
            # Restore service as well as files when the new connection cannot start.
            restored = root/'Runtime/pythonw.exe'
            if restored.is_file():
                subprocess.Popen([str(restored), '-B', str(root/'Connection/serve.py')],
                                 cwd=root/'Connection', stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                                 stderr=subprocess.DEVNULL, close_fds=True,
                                 creationflags=subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP)
        raise
    finally:
        shutil.rmtree(stage, ignore_errors=True)
    for _, backup in backups:
        shutil.rmtree(backup,ignore_errors=True)
    if show_completion:ctypes.windll.user32.MessageBoxW(None, 'Drive 424 is installed. Return to the Drive 424 page and click Connect.\n\nThe connection starts at Windows sign-in. Use Start connection on the page if needed.', 'Drive 424', 0)


if __name__ == '__main__':
    try:
        install(show_completion='--installer' not in sys.argv[1:], automated='--automated' in sys.argv[1:])
    except Exception as error:
        if sys.platform == 'win32':
            ctypes.windll.user32.MessageBoxW(None, str(error), 'Drive 424 setup', 16)
        raise
