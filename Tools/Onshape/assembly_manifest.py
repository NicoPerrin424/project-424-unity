#!/usr/bin/env python3
"""Resolve native glTF parts to visible assembly occurrences and their absolute transforms."""

import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import re
from urllib.parse import quote, urlencode
import zipfile

from onshape import API, Client, OnshapeError, load_credentials


def occurrences(assembly):
    definitions = assembly.get('subAssemblies', [])
    instances = {}

    def walk(definition, path=()):
        for item in definition.get('instances', []):
            current = path + (item['id'],)
            instances[current] = item
            if item['type'] == 'Assembly':
                matches = [value for value in definitions if
                           all(value.get(k) == item.get(k) for k in
                               ('documentId', 'elementId', 'fullConfiguration', 'documentMicroversion'))]
                if not matches:
                    raise ValueError('Missing assembly definition: ' + item['name'])
                walk(matches[0], current)

    walk(assembly['rootAssembly'])
    result = []
    for occurrence in assembly['rootAssembly']['occurrences']:
        instance = instances.get(tuple(occurrence['path']))
        if instance is None:
            raise ValueError('Unresolved occurrence path.')
        if instance['type'] != 'Part' or occurrence.get('hidden') or instance.get('suppressed'):
            continue
        result.append((instance, occurrence))
    return result


def geometry_catalog(archive):
    catalog = {}
    with zipfile.ZipFile(archive) as source:
        for filename in source.namelist():
            gltf = json.loads(source.read(filename))
            name = gltf['nodes'][0]['name']
            digest = hashlib.sha256(json.dumps(gltf['buffers'], sort_keys=True).encode()).hexdigest()
            group = catalog.setdefault(name, {})
            if digest in group:
                continue
            lower, upper = [float('inf')] * 3, [float('-inf')] * 3
            for mesh in gltf['meshes']:
                for primitive in mesh['primitives']:
                    accessor = gltf['accessors'][primitive['attributes']['POSITION']]
                    for axis in range(3):
                        lower[axis] = min(lower[axis], accessor['min'][axis])
                        upper[axis] = max(upper[axis], accessor['max'][axis])
            group[digest] = {'file': filename, 'min': lower, 'max': upper}
    return {name: list(group.values()) for name, group in catalog.items()}


def part_key(item):
    return '|'.join(item.get(k, '') for k in
                    ('documentId', 'documentMicroversion', 'elementId', 'partId', 'fullConfiguration'))


def build(assembly, catalog, boxes):
    result = []
    for item, occurrence in occurrences(assembly):
        name = re.sub(r' <\d+>$', '', item['name'])
        options = catalog[name]
        if len(options) > 1:
            box = boxes[part_key(item)]
            lower = [box['low' + axis] for axis in 'XYZ']
            upper = [box['high' + axis] for axis in 'XYZ']
            scores = sorted((sum(abs(a - b) for a, b in zip(option['min'] + option['max'], lower + upper)), index)
                            for index, option in enumerate(options))
            # CAD bounding boxes can include spline control bounds, while a
            # tessellated surface has tighter extrema. Require a clear match.
            if scores[0][0] > 0.25 or (len(scores) > 1 and scores[1][0] - scores[0][0] < 0.05):
                raise ValueError('Cannot unambiguously match native geometry: ' + name)
            geometry = options[scores[0][1]]
        else:
            geometry = options[0]
        result.append({'name': name, 'file': geometry['file'], 'transform': occurrence['transform'],
                       'partId': item['partId'], 'elementId': item['elementId'], 'path': occurrence['path']})
    return {'coordinateSpace': 'Native part vertices plus row-major absolute assembly occurrence transform',
            'count': len(result), 'occurrences': result}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path)
    args = parser.parse_args()
    assembly = json.loads((args.folder / 'assembly.json').read_text())
    catalog = geometry_catalog(args.folder / 'geometry-1.zip')
    cache = args.folder / 'native-part-bounds.json'
    boxes = json.loads(cache.read_text()) if cache.exists() else {}
    required = {}
    for item, _ in occurrences(assembly):
        name = re.sub(r' <\d+>$', '', item['name'])
        if len(catalog[name]) > 1 and part_key(item) not in boxes:
            required[part_key(item)] = item
    credentials = load_credentials() if required else None

    def retrieve(pair):
        key, item = pair
        path = (f"{API}/parts/d/{item['documentId']}/m/{item['documentMicroversion']}"
                f"/e/{item['elementId']}/partid/{quote(item['partId'], safe='')}/boundingboxes")
        configuration = item.get('fullConfiguration') or item.get('configuration')
        if configuration:
            path += '?' + urlencode({'configuration': configuration})
        return key, Client(*credentials).request(path)

    try:
        with ThreadPoolExecutor(max_workers=3) as pool:
            for key, value in pool.map(retrieve, required.items()):
                boxes[key] = value
        cache.write_text(json.dumps(boxes, indent=2))
        manifest = build(assembly, catalog, boxes)
        (args.folder / 'assembly-manifest.json').write_text(json.dumps(manifest, indent=2))
        print('Resolved visible assembly occurrences:', manifest['count'])
    except OnshapeError as error:
        raise SystemExit(str(error)) from None


if __name__ == '__main__':
    main()
