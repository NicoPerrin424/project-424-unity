"""Conservatively remove triangles enclosed by fixed opaque production meshes.

Input is the world-space triangle export from HiddenFaces.cs. Requires NumPy,
SciPy, trimesh, rtree and embreex. This never uses sampled camera visibility as
evidence for deletion: the complete triangle must be inside a closed shell.
"""

import argparse
import hashlib
import json
from pathlib import Path

import numpy as np
import trimesh
from trimesh.ray.ray_pyembree import RayMeshIntersector


# Protect the cockpit and a generous range of head movement, not just one eye.
COCKPIT_MIN = np.array([-.35, .35, -1.9])
COCKPIT_MAX = np.array([.35, 1.15, -.25])
MARGIN = 0.00005  # 50 um; larger than the 1 um topology weld.


def eligible(name):
    return not any(word in name for word in ('Glass', 'Headrest', 'Hatch', 'Flap'))


def separated(triangle, boundaries, margin):
    """A separating projection proves two complete triangles cannot touch.

    Include plane normals, edge cross products and in-plane edge normals (for
    coplanar triangles). A missed/degenerate axis only retains an extra face.
    Normalize axes so the projection gap is measured in metres.
    """
    edges_a = np.roll(triangle, -1, axis=0) - triangle
    edges_b = np.roll(boundaries, -1, axis=1) - boundaries
    normal_a = np.cross(edges_a[0], edges_a[1])
    normal_b = np.cross(edges_b[:, 0], edges_b[:, 1])
    count = len(boundaries)
    axes = np.concatenate([
        np.tile(normal_a, (count, 1, 1)), normal_b[:, None, :],
        np.cross(edges_a[None, :, None, :], edges_b[:, None, :, :]).reshape(count, 9, 3),
        np.tile(np.cross(normal_a, edges_a), (count, 1, 1)),
        np.cross(normal_b[:, None, :], edges_b),
    ], axis=1)
    length = np.linalg.norm(axes, axis=2)
    axes /= np.where(length > 1e-15, length, np.inf)[:, :, None]
    a = np.einsum('naj,vj->nav', axes, triangle)
    b = np.einsum('naj,nvj->nav', axes, boundaries)
    gap = np.maximum(a.min(axis=2) - b.max(axis=2), b.min(axis=2) - a.max(axis=2))
    return (gap > margin).any(axis=1)


def certified_inside(triangles, shell, margin=MARGIN):
    """Certify entire triangles, retaining all contact/crossing/uncertain cases.

    A closed, consistently wound shell separates space into inside/outside.
    First all vertices must be inside. Then test the complete triangle against
    every potentially intersecting boundary triangle, using separating axes.
    Every pair must have a strictly positive gap larger than the margin. This
    proves there is no boundary crossing anywhere in the triangle, rather than
    checking a finite set of surface samples.
    """
    if not len(triangles):
        return np.zeros(0, dtype=bool)
    inside = RayMeshIntersector(shell).contains_points(triangles.reshape(-1, 3))
    result = inside.reshape(-1, 3).all(axis=1)
    tree = shell.triangles_tree

    for index in np.flatnonzero(result):
        triangle = triangles[index]
        bounds = np.r_[triangle.min(axis=0) - margin, triangle.max(axis=0) + margin]
        candidates = list(tree.intersection(bounds))
        if candidates:
            result[index] = separated(triangle, shell.triangles[candidates], margin).all()
    return result


def build_topology(entries, directory):
    vertices, faces, owners = [], [], []
    offset = 0
    for owner, entry in enumerate(entries):
        data = (directory / (entry['name'] + '.bin')).read_bytes()
        v = np.frombuffer(data, dtype='<f4', count=entry['vertices'] * 3).reshape(-1, 3)
        f = np.frombuffer(data, dtype='<i4', offset=entry['vertices'] * 12).reshape(-1, 3)
        assert len(f) == entry['triangles']
        vertices.append(v)
        faces.append(f + offset)
        owners.extend([owner] * len(f))
        offset += len(v)
    # Keep the original geometry for certification/output. Welding is only used
    # to discover topology across UV/material seams; no production vertex moves.
    original = trimesh.Trimesh(np.concatenate(vertices), np.concatenate(faces), process=False)
    welded = original.copy()
    welded.merge_vertices(digits_vertex=6)
    components = trimesh.graph.connected_components(
        welded.face_adjacency, nodes=np.arange(len(welded.faces)), min_len=1)
    labels = np.empty(len(welded.faces), dtype=int)
    for label, component in enumerate(components):
        labels[component] = label
    return original, welded, components, labels, np.array(owners)


def optimize(directory):
    manifest = json.loads((directory / 'meshes.json').read_text())['entries']
    report = {
        'method': 'Whole-triangle enclosure in consistently outward-wound closed opaque shells; conservative separating-axis boundary certificate',
        'marginM': MARGIN,
        'topologyWeldM': .000001,
        'cockpitProtectedMinM': COCKPIT_MIN.tolist(),
        'cockpitProtectedMaxM': COCKPIT_MAX.tolist(),
        'excludedOccludersAndTargets': ['Glass', 'Headrest', 'Hatch', 'FrontFlap', 'RearFlap'],
        'lods': [],
    }
    for lod in (0, 1):
        all_entries = [e for e in manifest if e['name'].endswith(str(lod))]
        entries = [e for e in all_entries if eligible(e['name'])]
        original, topology, components, labels, owners = build_topology(entries, directory)
        removed = np.zeros(len(original.faces), dtype=bool)
        certificates = []
        # A welded shell is used for topology, but the original triangles define
        # the actual boundary. Require the exact original geometric shell to be
        # closed too, after only *exact* duplicate vertex merging.
        for label, component in enumerate(components):
            shell = original.submesh([component], append=True, repair=False)
            shell.merge_vertices(digits_vertex=12)
            if not shell.is_watertight or not shell.is_winding_consistent or shell.volume <= 1e-10:
                continue
            if np.all(shell.bounds[1] > COCKPIT_MIN) and np.all(shell.bounds[0] < COCKPIT_MAX):
                continue
            centers = original.triangles_center
            candidates = np.flatnonzero(
                (labels != label) & ~removed
                & np.all(centers > shell.bounds[0] + MARGIN, axis=1)
                & np.all(centers < shell.bounds[1] - MARGIN, axis=1))
            if not len(candidates):
                continue
            query = RayMeshIntersector(shell)
            candidates = candidates[query.contains_points(centers[candidates])]
            if not len(candidates):
                continue
            passed = certified_inside(original.triangles[candidates], shell)
            ids = candidates[passed]
            if len(ids):
                removed[ids] = True
                certificates.append({'shellComponent': int(label), 'triangles': ids.tolist(),
                                     'shellTriangles': component.tolist()})
            print('ENCLOSURE', lod, label, 'candidates', len(candidates), 'certified', len(ids), flush=True)
        level = {'level': lod, 'before': sum(e['triangles'] for e in all_entries), 'meshes': []}
        for owner, entry in enumerate(entries):
            mask = removed[owners == owner]
            ids = np.flatnonzero(mask).astype('<i4')
            source = directory / (entry['name'] + '.bin')
            item = {'name': entry['name'], 'path': entry['path'], 'guid': entry['guid'],
                    'localId': entry['localId'], 'before': len(mask),
                    'removed': int(mask.sum()), 'after': int((~mask).sum()),
                    'sourceSha256': hashlib.sha256(source.read_bytes()).hexdigest()}
            level['meshes'].append(item)
            (directory / (entry['name'] + '.remove')).write_bytes(ids.tobytes())
        level['removed'] = int(removed.sum())
        level['after'] = level['before'] - level['removed']
        report['lods'].append(level)
        (directory / ('certificates-lod' + str(lod) + '.json')).write_text(json.dumps(certificates))
        print('LOD', lod, level['before'], '->', level['after'], 'saved', level['removed'], flush=True)
    (directory / 'hidden-faces-report.json').write_text(json.dumps(report, indent=2) + '\n')
    return report


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory', type=Path)
    args = parser.parse_args()
    optimize(args.directory)
