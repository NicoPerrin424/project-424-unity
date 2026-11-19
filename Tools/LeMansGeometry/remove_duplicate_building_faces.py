#!/usr/bin/env python3
"""Remove exact repeated nontransparent building faces; dry-run unless --write."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import struct
import math
import tempfile


def opaque_material(root, name):
    path = root / 'Assets/Locations/Le Mans/Environment/Materials' / (name + '.mat')
    if not path.is_file():
        raise ValueError('Unknown building material: ' + name)
    text = path.read_text()
    shader = re.search(r'm_Shader: \{fileID: (\d+), guid: ([^,]+)', text)
    mode = re.search(r'^\s*- _Mode: ([\d.]+)\s*$', text, re.M)
    queue = re.search(r'm_CustomRenderQueue: (-?\d+)', text)
    if not shader or shader.groups() != ('46', '0000000000000000f000000000000000') or not mode:
        raise ValueError('Review unsupported material shader before cleanup: ' + name)
    opaque = (float(mode[1]) in (0, 1) and (not queue or int(queue[1]) < 3000)
              and not re.search(r'_ALPHABLEND_ON|_ALPHAPREMULTIPLY_ON', text)
              and not re.search(r'^\s*RenderType:\s*Transparent\s*$', text, re.M))
    if opaque and re.search(r'_NORMALMAP|_DETAIL_MULX2', text):
        raise ValueError('Review tangent-dependent material before source-face cleanup: ' + name)
    return opaque


def face_key(tokens, counts, values):
    # Resolve negative OBJ indices at this face's location, preserving UV/normal refs.
    vertices = []
    for token in tokens:
        refs = []
        for kind, value in enumerate(token.split(b'/')):
            if not value:
                refs.append(b'')
                continue
            index = int(value)
            if index == 0 or kind >= 3:
                raise ValueError('Invalid OBJ face reference')
            resolved = index if index > 0 else counts[kind] + index + 1
            if resolved < 1 or resolved > counts[kind]:
                raise ValueError('Out-of-range OBJ vertex reference')
            refs.append(values[kind][resolved - 1])
        refs.extend([b''] * (3 - len(refs)))
        vertices.append(tuple(refs))
    # Cyclic rotations preserve winding; reversing a face remains distinct.
    return min(tuple(vertices[i:] + vertices[:i]) for i in range(3))


def clean(source, destination, classify):
    if source.stat().st_size > 128 * 1024**2:
        raise ValueError('Building OBJ exceeds 128 MiB cleanup bound')
    seen = set()
    counts = [0, 0, 0]
    values = [[], [], []]
    material = None
    supported = {}
    faces = removed = transparent = 0
    with source.open('rb') as raw, destination.open('wb') as out:
        for line in raw:
            parts = line.split()
            if parts:
                kind = parts[0]
                if kind in (b'v', b'vt', b'vn'):
                    slot = {b'v': 0, b'vt': 1, b'vn': 2}[kind]
                    numeric = [float(v) for v in parts[1:]]
                    if not all(math.isfinite(v) for v in numeric):
                        raise ValueError('Nonfinite OBJ vertex attribute')
                    values[slot].append(struct.pack('<' + 'f' * len(numeric), *[0 if v == 0 else v for v in numeric]))
                    counts[slot] += 1
                elif kind == b'usemtl':
                    material = b' '.join(parts[1:]).decode('utf-8')
                    if material not in supported:
                        supported[material] = classify(material)
                elif kind == b'f':
                    faces += 1
                    if faces > 1000000 or len(parts) != 4 or material is None:
                        raise ValueError('Expected bounded, material-assigned triangulated building OBJ')
                    if supported[material]:
                        key = material, face_key(parts[1:], counts, values)
                        if key in seen:
                            removed += 1
                            continue
                        seen.add(key)
                    else:
                        transparent += 1
            out.write(line)
    return {'sourceFaces': faces, 'removedOpaqueFaces': removed, 'remainingFaces': faces-removed,
            'transparentFacesPreserved': transparent, 'opaqueMaterials': sorted(k for k,v in supported.items() if v)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--project', type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument('--write', action='store_true')
    args = parser.parse_args()
    root = args.project.resolve()
    source = root / 'Assets/Locations/Le Mans/Environment/buildings.obj'
    handle, temporary = tempfile.mkstemp(prefix='buildings-clean-', suffix='.obj', dir=source.parent)
    os.close(handle)
    temporary = Path(temporary)
    try:
        result = clean(source, temporary, lambda name: opaque_material(root, name))
        if args.write and result['removedOpaqueFaces']:
            manifest = json.loads((root / 'Tools/LeMansGeometry/manifest.json').read_text())
            entry = next(e for e in manifest['files'] if e['path'] == source.relative_to(root).as_posix())
            if hashlib.sha256(source.read_bytes()).hexdigest() != entry['sha256']:
                raise ValueError('Building OBJ has unrepacked local edits; preserve/repack those before cleanup')
            temporary.chmod(source.stat().st_mode & 0o777)
            temporary.replace(source)
        result['written'] = bool(args.write and result['removedOpaqueFaces'])
        print(json.dumps(result, indent=2))
    finally:
        temporary.unlink(missing_ok=True)


if __name__ == '__main__':
    main()
