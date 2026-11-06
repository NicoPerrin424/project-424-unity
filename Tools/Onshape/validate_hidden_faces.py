"""Compare original/optimized geometry and exterior/cockpit ray intersections."""
import argparse
import json
from pathlib import Path

import numpy as np
import trimesh
from trimesh.ray.ray_pyembree import RayMeshIntersector


def load(directory):
    manifest = json.loads((directory / 'meshes.json').read_text())['entries']
    result = {}
    for entry in manifest:
        data = (directory / (entry['name'] + '.bin')).read_bytes()
        v = np.frombuffer(data, '<f4', count=entry['vertices'] * 3).reshape(-1, 3)
        f = np.frombuffer(data, '<i4', offset=entry['vertices'] * 12).reshape(-1, 3)
        result[entry['name']] = v[f]
    return result


def scene(meshes, lod, exclude):
    triangles = np.concatenate([v for k, v in meshes.items()
                                if k.endswith(str(lod)) and not any(s in k for s in exclude)])
    return trimesh.Trimesh(triangles.reshape(-1, 3), np.arange(triangles.size // 3).reshape(-1, 3), process=False)


def first_hits(query, origins, directions):
    locations, rays, _ = query.intersects_location(origins, directions, multiple_hits=False)
    output = np.full((len(origins), 3), np.nan)
    output[rays] = locations
    return output


def validate(directory):
    before, after = load(directory), load(directory / 'after')
    report = json.loads((directory / 'hidden-faces-report.json').read_text())
    removed = {m['name']: m['removed'] for l in report['lods'] for m in l['meshes']}
    for name, original in before.items():
        keep = np.ones(len(original), dtype=bool)
        if removed.get(name, 0):
            ids = np.frombuffer((directory / (name + '.remove')).read_bytes(), '<i4')
            keep[ids] = False
        if not np.array_equal(original[keep], after[name]):
            raise AssertionError('Retained triangles changed: ' + name)
    rng = np.random.default_rng(4242026)
    # Target every triangle, from a randomly chosen external direction, plus
    # independent random-volume targets. Include low/underside exterior views.
    target = np.concatenate([v.mean(axis=1) for k, v in before.items() if k.endswith('0')])
    target = np.tile(target, (4, 1))
    direction = rng.normal(size=target.shape)
    direction /= np.linalg.norm(direction, axis=1, keepdims=True)
    center = np.array([0, .5, -1.4])
    origins = center + direction * 10
    directions = target - origins
    directions /= np.linalg.norm(directions, axis=1, keepdims=True)
    # All directions from 27 cockpit positions around the nominal driver eye.
    eye_origins, eye_directions = [], []
    for x in [-.2, 0, .2]:
        for y in [.62, .744, .86]:
            for z in [-1.53, -1.328, -1.13]:
                d = rng.normal(size=(8192, 3))
                d /= np.linalg.norm(d, axis=1, keepdims=True)
                eye_origins.append(np.tile([x,y,z], (len(d), 1)))
                eye_directions.append(d)
    origins = np.concatenate([origins] + eye_origins)
    directions = np.concatenate([directions] + eye_directions)
    checks = []
    for lod in [0, 1]:
        for state, exclude in [('fitted', ['Glass']), ('hatch_removed', ['Glass', 'Hatch']),
                               ('hatch_headrest_removed', ['Glass', 'Hatch', 'Headrest']),
                               ('flaps_removed', ['Glass', 'Hatch', 'Headrest', 'Flap'])]:
            a = RayMeshIntersector(scene(before, lod, exclude))
            b = RayMeshIntersector(scene(after, lod, exclude))
            hits_a = first_hits(a, origins, directions)
            hits_b = first_hits(b, origins, directions)
            valid_a, valid_b = np.isfinite(hits_a[:,0]), np.isfinite(hits_b[:,0])
            if not np.array_equal(valid_a, valid_b):
                raise AssertionError(f'Hit coverage changed: {lod} {state}')
            differences = np.linalg.norm(hits_a[valid_a] - hits_b[valid_a], axis=1)
            worst = float(differences.max(initial=0))
            if worst > .00001:
                raise AssertionError(f'Visible surface changed: {lod} {state} {worst}')
            check = {'lod': lod, 'state': state, 'rays': len(origins), 'maxHitDifferenceM': worst}
            checks.append(check)
            print('PASS', check, flush=True)
    result = {'retainedTrianglesExactlyEqual': True, 'checks': checks,
              'totalRayComparisons': sum(c['rays'] for c in checks)}
    (directory / 'hidden-faces-validation.json').write_text(json.dumps(result, indent=2) + '\n')
    return result


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory', type=Path)
    validate(parser.parse_args().directory)
