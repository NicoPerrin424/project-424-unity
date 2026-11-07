"""Open only the fixed Drive 424 connection, including from the registered URI."""
import os
from pathlib import Path
import socket
import subprocess
import sys

START_URL = 'perrinn-drive424://start'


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
    data = (Path(os.environ['LOCALAPPDATA']) / 'PERRINN/Drive424' if sys.platform == 'win32'
            else Path.home() / 'Library/Application Support/PERRINN/Drive424')
    data.mkdir(parents=True, exist_ok=True)
    options = {'creationflags': subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP} if sys.platform == 'win32' else {'start_new_session': True}
    with (data / 'connection.log').open('ab') as log:
        subprocess.Popen([sys.executable, '-B', str(server)], cwd=root, stdin=subprocess.DEVNULL,
                         stdout=log, stderr=log, close_fds=True, **options)
    return True


def main(arguments=None):
    arguments = sys.argv[1:] if arguments is None else arguments
    if arguments not in ([], [START_URL]):
        raise ValueError('Unsupported Drive 424 link.')
    return start()


if __name__ == '__main__':
    main()
