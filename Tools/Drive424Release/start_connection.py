"""Open only the fixed Drive 424 connection, including from the registered URI."""
import os
from pathlib import Path
import socket
import subprocess
import sys

from browser_approval import BrowserApproval

START_URL = 'perrinn-drive424://start'


def windows_data():
    return Path(os.environ['LOCALAPPDATA']) / 'PERRINN/Drive424'


def start(root=None):
    root = Path(root) if root is not None else Path(__file__).resolve().parent
    # A second click must leave the existing connection and its approval untouched.
    try:
        with socket.create_connection(('127.0.0.1', 42485), timeout=1):
            return False
    except OSError:
        pass
    server = root / 'serve.py'
    if not server.is_file():
        raise RuntimeError('Drive 424 connection is not installed.')
    data = (windows_data() if sys.platform == 'win32'
            else Path.home() / 'Library/Application Support/PERRINN/Drive424')
    data.mkdir(parents=True, exist_ok=True)
    options = {'creationflags': subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP} if sys.platform == 'win32' else {'start_new_session': True}
    with (data / 'connection.log').open('ab') as log:
        subprocess.Popen([sys.executable, '-B', str(server)], cwd=data if sys.platform == 'win32' else root, stdin=subprocess.DEVNULL,
                         stdout=log, stderr=log, close_fds=True, **options)
    return True


def main(arguments=None):
    arguments = sys.argv[1:] if arguments is None else arguments
    if arguments == ['--open-page'] and sys.platform == 'win32':
        import webbrowser
        start()
        webbrowser.open('https://www.perrinn.com/drive-424')
        return True
    if arguments == ['--forget-browser'] and sys.platform == 'darwin':
        BrowserApproval(Path.home() / 'Library/Application Support/PERRINN/Drive424').forget()
        subprocess.run(['/usr/bin/osascript', '-e', 'display alert "Drive 424" message "Drive 424 will ask for approval the next time you connect."'], check=True, timeout=45)
        return True
    if arguments == ['--forget-browser'] and sys.platform == 'win32':
        from ctypes import windll
        try:
            BrowserApproval(windows_data()).forget()
        except OSError:
            windll.user32.MessageBoxW(None, 'Couldn’t forget the browser. Try again.', 'Drive 424', 16)
            return False
        windll.user32.MessageBoxW(None, 'Drive 424 will ask for approval the next time you connect.', 'Drive 424', 0)
        return True
    if arguments not in ([], [START_URL]):
        raise ValueError('Unsupported Drive 424 link.')
    return start()


if __name__ == '__main__':
    main()
