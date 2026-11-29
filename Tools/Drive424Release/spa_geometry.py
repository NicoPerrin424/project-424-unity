"""Restore the two original Spa models in an owned build copy, before Unity imports."""
import gzip
import hashlib
import json
from pathlib import Path
import re
import tempfile

PATHS = {'Assets/Locations/Spa/Geometry/Spa_Graphics.fbx', 'Assets/Locations/Spa/Geometry/Spa_Physics.fbx'}


def digest(path):
    sha = hashlib.sha256()
    with path.open('rb') as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            sha.update(chunk)
    return sha.hexdigest()


def restore(root):
    root = Path(root)
    directory = root/'Tools/SpaGeometry'
    manifest = directory/'manifest.json'
    if manifest.stat().st_size > 16384:
        raise ValueError('Oversized Spa geometry manifest.')
    entries = json.loads(manifest.read_text()).get('files')
    if not isinstance(entries, list) or len(entries) != 2 or {e.get('path') for e in entries} != PATHS:
        raise ValueError('Invalid Spa geometry manifest.')
    for entry in entries:
        size, archives, metadata = entry.get('size'), entry.get('archives'), entry.get('metadata')
        if (type(size) is not int or not 0 < size <= 1024**3
                or not isinstance(entry.get('sha256'), str) or not re.fullmatch('[a-f0-9]{64}', entry['sha256'])
                or not isinstance(archives, list) or not 1 <= len(archives) <= 16
                or len(set(archives)) != len(archives)
                or not all(isinstance(a, str) and re.fullmatch(r'Spa_(?:Graphics|Physics)\.fbx\.part[0-9]{2}\.gz', a) for a in archives)
                or not isinstance(metadata, str) or not re.search(r'^guid: [a-f0-9]{32}$', metadata, re.M)):
            raise ValueError('Invalid Spa geometry entry.')
        destination = root/entry['path']
        if destination.exists():
            if destination.is_symlink() or destination.stat().st_size != size or digest(destination) != entry['sha256']:
                raise ValueError('Local Spa geometry differs from its archive; the local file was preserved.')
        else:
            destination.parent.mkdir(parents=True, exist_ok=True)
            temporary = None
            try:
                with tempfile.NamedTemporaryFile(dir=destination.parent, suffix='.tmp', delete=False) as output:
                    temporary = Path(output.name)
                    written = 0
                    for archive in archives:
                        path = directory/archive
                        if path.is_symlink() or path.stat().st_size > 64*1024**2:
                            raise ValueError('Invalid Spa geometry archive.')
                        with gzip.open(path, 'rb') as stream:
                            while True:
                                chunk = stream.read(min(1024*1024, size-written+1))
                                if not chunk:
                                    break
                                written += len(chunk)
                                if written > size:
                                    raise ValueError('Spa geometry exceeds its declared size.')
                                output.write(chunk)
                if written != size or digest(temporary) != entry['sha256']:
                    raise ValueError('Spa geometry failed its size/SHA-256 check.')
                # Original metadata must exist before the restored asset is visible to Unity.
                destination.with_suffix('.fbx.meta').write_text(metadata)
                temporary.replace(destination)
            finally:
                if temporary is not None:
                    temporary.unlink(missing_ok=True)
        meta = destination.with_suffix('.fbx.meta')
        if not meta.exists():
            meta.write_text(metadata)
        original_guid = re.search(r'^guid: ([a-f0-9]{32})$', metadata, re.M).group(1)
        if not re.search(r'^guid: '+original_guid+'$', meta.read_text(), re.M):
            raise ValueError('Spa model GUID differs from the archived original; metadata was preserved.')
