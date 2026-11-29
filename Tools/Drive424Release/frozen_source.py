"""Capture the effective build inputs once, including invoking-checkout overlays."""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import time

PROJECT_ROOTS = ('Assets', 'Packages', 'ProjectSettings')
SHARED = 'Assets/Features/Drive424 Content'
TOOLS = 'Tools/Drive424Release'
GEOMETRY = ('Tools/LeMansGeometry', 'Tools/SpaGeometry')
MANIFEST = '.drive424-source.json'


def digest(files):
    return hashlib.sha256(json.dumps(files, sort_keys=True, separators=(',', ':')).encode()).hexdigest()


def inventory(roots):
    """Bound each complete content-hash pass to 16,384 files, 16 GiB and 180 seconds."""
    files = {}
    size = 0
    deadline = time.monotonic() + 180
    for prefix, root, excluded in roots:
        if not root.is_dir() or root.is_symlink():
            raise ValueError('Missing or linked source directory: ' + str(root))
        for path in sorted(root.rglob('*')):
            relative = path.relative_to(root)
            if excluded and (relative == excluded or excluded in relative.parents):
                continue
            if path.is_symlink():
                raise ValueError('Source snapshots require regular files/directories: ' + str(path))
            if not path.is_file():
                continue
            size += path.stat().st_size
            if len(files) >= 16384 or size > 16 * 1024**3:
                raise ValueError('Source snapshot exceeds 16,384 files / 16 GiB.')
            sha = hashlib.sha256()
            with path.open('rb') as stream:
                while True:
                    if time.monotonic() > deadline:
                        raise TimeoutError('Source hashing exceeded 180 seconds.')
                    data = stream.read(1024 * 1024)
                    if not data:
                        break
                    sha.update(data)
            files[(Path(prefix) / relative).as_posix()] = sha.hexdigest()
    return files


def roots(source, tool=None):
    result = [(name, source / name, Path('Features/Drive424 Content') if tool and name == 'Assets' else None)
              for name in PROJECT_ROOTS]
    if tool:
        result += [(SHARED, tool.parent.parent / SHARED, None), (TOOLS, tool, None)]
    else:
        result += [(TOOLS, source / TOOLS, None)]
    for geometry in GEOMETRY:
        if (source / geometry).is_dir():
            result.append((geometry, source / geometry, None))
    return result


def clone(source, target):
    target.parent.mkdir(parents=True, exist_ok=True)
    subprocess.run(['/bin/cp', '-cR', str(source), str(target)], check=True, timeout=120)


def freeze(source, tool, destination, copy=clone):
    # Compare both ends of capture, so edits during capture fail before Unity starts.
    before = inventory(roots(source, tool))
    destination.mkdir(exist_ok=False)
    for name in (*PROJECT_ROOTS, 'Library'):
        copy(source / name, destination / name)
    copy(tool, destination / TOOLS)
    for geometry in GEOMETRY:
        if (source / geometry).is_dir():
            copy(source / geometry, destination / geometry)
    shared = destination / SHARED
    if shared.exists():
        shutil.rmtree(shared)
    copy(tool.parent.parent / SHARED, shared)
    captured = inventory(roots(destination))
    if captured != before or inventory(roots(source, tool)) != before:
        raise ValueError('Build inputs changed during snapshot capture; keep evidence and use a new candidate directory.')
    manifest = {'id': digest(captured), 'files': captured,
                'source': str(source), 'toolSource': str(tool),
                'cacheNote': 'Library is a cloned import/build cache, not an authoritative source input.'}
    (destination / MANIFEST).write_text(json.dumps(manifest, indent=2, sort_keys=True) + '\n')
    return manifest


def read_manifest(path):
    manifest = json.loads(path.read_text())
    if digest(manifest['files']) != manifest['id']:
        raise ValueError('Frozen source manifest identity mismatch.')
    return manifest


def verify_snapshot(source, manifest):
    if inventory(roots(source)) != manifest['files']:
        raise ValueError('Frozen source changed during candidate preparation.')


def verify_project_copy(workspace, manifest):
    expected = {p: sha for p, sha in manifest['files'].items() if p.split('/')[0] in PROJECT_ROOTS}
    copied = inventory([(name, workspace / name, None) for name in PROJECT_ROOTS])
    if copied != expected:
        raise ValueError('Platform workspace does not match the frozen source inputs.')
