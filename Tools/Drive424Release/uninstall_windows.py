"""Remove only owned Drive 424 content after the existing idle/approval handshake."""
import ctypes
import os
from pathlib import Path
import shutil
import sys
from browser_approval import BrowserApproval
from installer_update import prepare_update


def prepare(*, delete_content=False):
    if sys.platform != 'win32':
        raise RuntimeError('This uninstaller needs Windows.')
    root = Path(__file__).resolve().parent.parent
    expected = Path(os.environ['LOCALAPPDATA']) / 'PERRINN' / 'Drive424'
    if root != expected.absolute() or expected.is_symlink() or (os.name == 'nt' and os.path.isjunction(expected)):
        raise RuntimeError('Unrecognised Drive 424 installation folder.')
    for name in ('Base', 'Runtime', 'Connection'):
        path = root / name
        if path.is_symlink() or (os.name == 'nt' and os.path.isjunction(path)):
            raise RuntimeError('An app folder has been redirected. Restore it before uninstalling.')
    # Same native approval, idle checks and bounded shutdown used by setup. No process-name kills.
    prepare_update(root)
    BrowserApproval(root).forget()
    if delete_content:
        for name in ('Content', 'Objects'):
            path = root / name
            if path.is_symlink():
                path.unlink()
            elif path.exists():
                # Python on Windows removes directory junctions without following their targets.
                shutil.rmtree(path)
        for track in ('nordschleife', 'silverstone', 'le-mans', 'spa-francorchamps', 'goodwood'):
            stem = 'installed' if track == 'nordschleife' else 'installed-' + track
            for suffix in ('.json', '-v1.backup.json'):
                (root / (stem + suffix)).unlink(missing_ok=True)
        (root / 'selected-content.json').unlink(missing_ok=True)
    # Recordings live in Documents and are never visited or deleted.


def main():
    if sys.argv[1:] not in ([], ['--delete-content']):
        raise ValueError('Unsupported uninstall option.')
    prepare(delete_content=sys.argv[1:] == ['--delete-content'])


if __name__ == '__main__':
    try:
        main()
    except Exception as error:
        ctypes.windll.user32.MessageBoxW(None, str(error), 'Uninstall Drive 424', 16)
        sys.exit(1)
