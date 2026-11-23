"""One revocable remembered browser for the current operating-system user."""
import hashlib
import hmac
from pathlib import Path
import re
import tempfile
import time


ORIGINS = frozenset(('https://perrinn.com', 'https://www.perrinn.com', 'http://localhost:4200', 'http://127.0.0.1:4200'))
LIFETIME = 30 * 24 * 60 * 60
FILENAME = 'browser-approval'


def fingerprint(origin, key):
    if not isinstance(key, str) or not re.fullmatch('[a-f0-9]{64}', key):
        raise ValueError('Invalid browser key.')
    return hashlib.sha256(f'{origin}\n{key}'.encode('ascii')).hexdigest()


class BrowserApproval:
    def __init__(self, root):
        self.path = Path(root) / FILENAME

    def accepts(self, digest):
        try:
            with self.path.open('rb') as source:
                record = source.read(128)
            match = re.fullmatch(rb'(\d{1,12}) ([a-f0-9]{64})\n', record)
            return bool(match and 0 < int(match[1]) - time.time() <= LIFETIME
                        and hmac.compare_digest(match[2], digest.encode('ascii')))
        except OSError:
            return False

    def remember(self, digest):
        expires = int(time.time()) + LIFETIME
        record = tempfile.NamedTemporaryFile(dir=self.path.parent, delete=False)
        temporary = Path(record.name)
        try:
            with record:
                record.write(f'{expires} {digest}\n'.encode('ascii'))
            temporary.replace(self.path)
        finally:
            temporary.unlink(missing_ok=True)

    def forget(self):
        self.path.unlink(missing_ok=True)
