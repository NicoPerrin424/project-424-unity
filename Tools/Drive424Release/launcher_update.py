"""One approved setup transfer, bounded to 256 MiB and ten minutes, without cloud access."""
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
from update_signature import public_key, message, signature_bytes, verify

MAX_BYTES = 256 * 1024 ** 2
CHUNK = 1024 ** 2


class LauncherUpdate:
    def __init__(self, connection, *, data=None):
        self.platform = 'macos' if sys.platform == 'darwin' else 'windows'
        self.folder = ((Path(data) if data is not None else Path.home()/'Library/Application Support/PERRINN/Drive424').resolve()/'LauncherUpdate'
                       if self.platform == 'macos' else Path(connection).resolve().parent/'LauncherUpdate')
        self.path = self.folder / ('Drive424Setup.dmg' if self.platform == 'macos' else 'Drive424Setup.exe')
        self.key = None
        self.sequence = 0
        self.expected = None
        self.received = 0
        self.deadline = 0
        config = Path(connection) / 'updater.json'
        if sys.platform in ('win32', 'darwin') and config.is_file() and config.stat().st_size <= 2048:
            value = json.loads(config.read_text())
            self.key = public_key(value.get('key'))
            self.sequence = value.get('sequence')
            if type(self.sequence) is not int or not 0 < self.sequence <= 9007199254740991:
                raise ValueError('Invalid installed update sequence.')

    @property
    def available(self):return self.key is not None

    def cancel(self):
        self.expected = None
        self.received = 0
        if self.folder.is_symlink():raise ValueError('Invalid update directory.')
        try:self.path.unlink(missing_ok=True)
        except PermissionError:
            # Windows may still be executing the completed setup when the new
            # connection is approved. Retain that one bounded file for later cleanup.
            # A subsequent begin still requires exclusive creation of a fresh file.
            pass
        if self.platform == 'macos':(self.folder/'update.json').unlink(missing_ok=True)

    def begin(self, body):
        if not self.available or set(body) != {'action', 'size', 'sha256', 'launcherId', 'sequence', 'signature'}:
            raise ValueError('Signed launcher updates are unavailable.')
        if (type(body['size']) is not int or not 0 < body['size'] <= MAX_BYTES
                or not isinstance(body['sha256'], str) or not re.fullmatch('[a-f0-9]{64}', body['sha256'])):
            raise ValueError('Invalid launcher package.')
        message(body['size'], body['sha256'], body['launcherId'], body['sequence'], self.platform)
        signature_bytes(body['signature'])
        if body['sequence'] <= self.sequence:raise ValueError('An older launcher update cannot replace this installation.')
        self.cancel()
        self.folder.mkdir(parents=True, exist_ok=True)
        if self.folder.is_symlink() or self.folder.resolve() != self.folder.absolute():
            raise ValueError('Invalid update directory.')
        if shutil.disk_usage(self.folder).free < body['size'] + 128 * 1024 ** 2:
            raise OSError('Not enough space for the update.')
        with self.path.open('xb'):pass
        self.expected = (body['size'], body['sha256'], body['launcherId'], body['sequence'], body['signature'])
        self.deadline = time.monotonic() + 600
        return {'received': 0}

    def check(self):
        if self.expected is None or time.monotonic() >= self.deadline:
            self.cancel()
            raise ValueError('The update expired. Try again.')

    def receive(self, offset, data):
        self.check()
        if (type(offset) is not int or offset != self.received or not 0 < len(data) <= CHUNK
                or self.received + len(data) > self.expected[0]):
            raise ValueError('Invalid setup chunk.')
        with self.path.open('ab') as target:target.write(data)
        self.received += len(data)
        return {'received': self.received}

    def install(self):
        self.check()
        if self.received != self.expected[0] or self.path.stat().st_size != self.received:
            raise ValueError('Incomplete launcher update.')
        digest = hashlib.sha256()
        with self.path.open('rb') as source:
            while data := source.read(CHUNK):digest.update(data)
        if digest.hexdigest() != self.expected[1]:
            self.cancel()
            raise ValueError('Launcher verification failed.')
        # Only the installed public key can authorize a replacement. The browser
        # cannot provide a trusted key or authorize execution with its hash alone.
        verify(self.key, message(*self.expected[:4], platform=self.platform), self.expected[4])
        self.check()
        if self.platform == 'macos':
            (self.folder/'update.json').write_text(json.dumps(dict(zip(
                ('size', 'sha256', 'launcherId', 'sequence', 'signature'), self.expected))))
            subprocess.Popen([sys.executable, '--install-update'], stdin=subprocess.DEVNULL,
                             stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                             close_fds=True, start_new_session=True)
        else:
            subprocess.Popen([str(self.path), '/S', '/AUTOMATED'], cwd=self.folder, stdin=subprocess.DEVNULL,
                             stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, close_fds=True,
                             creationflags=subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP)
        self.expected = None
        return {'updating': True}
