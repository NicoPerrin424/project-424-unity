"""Install one release-signed Mac update using the installed launcher's fixed paths."""
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile
import time

from installer_update import listening
from update_signature import public_key, message, verify


def small_json(path, limit):
    if path.is_symlink() or path.stat().st_size > limit:raise ValueError('Invalid update metadata.')
    return json.loads(path.read_text())


def install_update(installed, install):
    connection = installed/'Contents/Resources/Connection'
    pinned = small_json(connection/'updater.json', 2048)
    key = public_key(pinned['key'])
    folder = Path.home()/'Library/Application Support/PERRINN/Drive424/LauncherUpdate'
    if folder.is_symlink() or folder.resolve() != folder.absolute():raise ValueError('Invalid update directory.')
    metadata = small_json(folder/'update.json', 16384)
    if set(metadata) != {'size', 'sha256', 'launcherId', 'sequence', 'signature'}:
        raise ValueError('Invalid signed update metadata.')
    payload = message(metadata['size'], metadata['sha256'], metadata['launcherId'], metadata['sequence'], 'macos')
    if metadata['sequence'] <= pinned['sequence']:raise ValueError('An older update cannot replace this installation.')
    image = folder/'Drive424Setup.dmg'
    if image.is_symlink() or image.stat().st_size != metadata['size']:raise ValueError('Invalid update image.')
    digest = hashlib.sha256()
    with image.open('rb') as source:
        while data := source.read(1024**2):digest.update(data)
    if digest.hexdigest() != metadata['sha256']:raise ValueError('Update image verification failed.')
    verify(key, payload, metadata['signature'])
    # The approved connection closes after handing off. Never kill another listener.
    for _ in range(10):
        if not listening():break
        time.sleep(.5)
    else:raise RuntimeError('The old connection did not close. Try the update again.')
    temporary = Path(tempfile.mkdtemp(prefix='mount-', dir=folder))
    mount = temporary/'volume'
    mount.mkdir()
    mounted = False
    try:
        subprocess.run(['/usr/bin/hdiutil', 'attach', '-readonly', '-nobrowse', '-mountpoint', str(mount), str(image)],
                       check=True, timeout=45, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        mounted = True
        app = mount/'Install Drive 424.app/Contents/Resources/Payload/Drive 424.app'
        candidate = app/'Contents/Resources/Connection'
        identity = candidate/'launcher-id.txt'
        if identity.is_symlink() or identity.stat().st_size > 65 or identity.read_text().strip() != metadata['launcherId']:
            raise ValueError('The update contains a different launcher.')
        next_key = small_json(candidate/'updater.json', 2048)
        if next_key != {'key': key, 'sequence': metadata['sequence']}:
            raise ValueError('The update must retain the pinned release key and signed sequence.')
        subprocess.run(['/usr/bin/codesign', '--verify', '--deep', '--strict', str(app)],
                       check=True, timeout=30, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        install(app, approved_update=True)
    finally:
        # A failed detach must leave the mount intact, never recursively remove its contents.
        if mounted:
            subprocess.run(['/usr/bin/hdiutil', 'detach', str(mount)], check=True, timeout=30,
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        mount.rmdir()
        temporary.rmdir()
