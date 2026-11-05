"""Run in Blender: turn the downloaded Onshape ZIP into a budgeted visual FBX.

The current export contains embedded-buffer glTF parts in native CAD coordinates.
This importer intentionally rejects features it does not support instead of silently
placing parts incorrectly. It never needs or reads Onshape credentials.
"""

import argparse
import base64
import json
import math
from pathlib import Path
import sys
import zipfile

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree


def accessor(gltf, buffers, index):
    item = gltf['accessors'][index]
    if item.get('sparse') or item.get('normalized'):
        raise ValueError('Sparse or normalized accessors are not supported by this CAD importer.')
    view = gltf['bufferViews'][item['bufferView']]
    dtype = {5121: '<u1', 5123: '<u2', 5125: '<u4', 5126: '<f4'}[item['componentType']]
    width = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4}[item['type']]
    size = np.dtype(dtype).itemsize
    offset = view.get('byteOffset', 0) + item.get('byteOffset', 0)
    return np.ndarray((item['count'], width), dtype=dtype, buffer=buffers[view['buffer']],
                      offset=offset, strides=(view.get('byteStride', size * width), size)).copy()


def read_part(archive, name):
    gltf = json.loads(archive.read(name))
    buffers = []
    for buffer in gltf['buffers']:
        uri = buffer['uri']
        if not uri.startswith('data:application/octet-stream;base64,'):
            raise ValueError('Expected embedded glTF buffers.')
        buffers.append(base64.b64decode(uri.split(',', 1)[1]))
    nodes = [n for n in gltf.get('nodes', []) if 'mesh' in n]
    if len(nodes) != 1 or any(k in nodes[0] for k in ('matrix', 'translation', 'rotation', 'scale')):
        raise ValueError('Expected one part with native CAD world coordinates.')
    vertices, normals, uv, faces = [], [], [], []
    offset = 0
    for primitive in gltf['meshes'][nodes[0]['mesh']]['primitives']:
        if primitive.get('mode', 4) != 4 or primitive.get('extensions'):
            raise ValueError('Only uncompressed triangle CAD meshes are supported.')
        attributes = primitive['attributes']
        points = accessor(gltf, buffers, attributes['POSITION'])
        vertices.append(points)
        normals.append(accessor(gltf, buffers, attributes['NORMAL']))
        uv.append(accessor(gltf, buffers, attributes['TEXCOORD_0']))
        indices = accessor(gltf, buffers, primitive['indices']).reshape(-1, 3)
        faces.append(indices + offset)
        offset += len(points)
    return nodes[0]['name'], np.concatenate(vertices), np.concatenate(normals), np.concatenate(uv), np.concatenate(faces)


def category(name, points):
    name = name.lower()
    if name.startswith(('windscreen', 'window ')):
        return 'Glass'
    if name.startswith('livery silver'):
        return 'Silver'
    if name.startswith('livery '):
        return 'White'
    if name.startswith('headrest'):
        return 'Headrest'
    if name.startswith('flap'):
        # Onshape retains the same node name for front and rear flap files.
        return 'RearFlap' if float(points[:, 0].mean()) > 2 else 'FrontFlap'
    if any(word in name for word in ('piston', 'actuator', 'rocker', 'spring', 'link')):
        return 'Mechanical'
    return 'Carbon'


def material(name):
    colors = {'Carbon': (0.045, 0.052, 0.06, 1), 'White': (0.82, 0.84, 0.86, 1),
              'Glass': (0.35, 0.48, 0.52, 1), 'Silver': (0.55, 0.58, 0.62, 1),
              'Headrest': (0.026, 0.03, 0.035, 1), 'Mechanical': (0.24, 0.26, 0.29, 1)}
    key = name if name in colors else 'Carbon'
    result = bpy.data.materials.new('CAD_' + key)
    result.diffuse_color = colors[key]
    result.use_nodes = True
    bsdf = result.node_tree.nodes.get('Principled BSDF')
    bsdf.inputs['Base Color'].default_value = colors[key]
    bsdf.inputs['Roughness'].default_value = 0.25 if key in ('White', 'Silver') else 0.42
    bsdf.inputs['Metallic'].default_value = 0.65 if key in ('Silver', 'Mechanical') else 0.08
    if key == 'Glass':
        bsdf.inputs['Transmission Weight'].default_value = 1
        bsdf.inputs['Roughness'].default_value = 0.08
        bsdf.inputs['IOR'].default_value = 1.45
    return result


def mesh_object(name, vertices, normals, uv, faces):
    # Native CAD: X rearward, Z up. Blender: Y rearward, Z up.
    points = np.column_stack((-vertices[:, 1], vertices[:, 0], vertices[:, 2]))
    normal = np.column_stack((-normals[:, 1], normals[:, 0], normals[:, 2]))
    mesh = bpy.data.meshes.new(name)
    mesh.vertices.add(len(points))
    mesh.vertices.foreach_set('co', points.reshape(-1))
    mesh.loops.add(faces.size)
    mesh.loops.foreach_set('vertex_index', faces.reshape(-1))
    mesh.polygons.add(len(faces))
    mesh.polygons.foreach_set('loop_start', np.arange(0, faces.size, 3, dtype=np.int32))
    mesh.polygons.foreach_set('loop_total', np.full(len(faces), 3, dtype=np.int32))
    mesh.polygons.foreach_set('use_smooth', np.ones(len(faces), dtype=bool))
    layer = mesh.uv_layers.new(name='UVMap')
    layer.data.foreach_set('uv', uv[faces.reshape(-1)].reshape(-1))
    mesh.update()
    mesh.normals_split_custom_set_from_vertices(normal.tolist())
    result = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(result)
    return result


def activate(obj):
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def modifier(obj, kind, **settings):
    activate(obj)
    mod = obj.modifiers.new(kind, kind)
    for key, value in settings.items():
        setattr(mod, key, value)
    bpy.ops.object.modifier_apply(modifier=mod.name)


def triangle_count(obj):
    obj.data.calc_loop_triangles()
    return len(obj.data.loop_triangles)


def simplify(obj, budget):
    before = triangle_count(obj)
    modifier(obj, 'WELD', merge_threshold=0.000001)
    # Dissolve flat tessellation before reducing curved surfaces.
    modifier(obj, 'DECIMATE', decimate_type='DISSOLVE', angle_limit=math.radians(0.2),
             use_dissolve_boundaries=False)
    current = triangle_count(obj)
    if current > budget:
        modifier(obj, 'DECIMATE', ratio=max(0.001, budget / current), use_collapse_triangulate=True)
    modifier(obj, 'TRIANGULATE')
    obj.data.set_sharp_from_angle(angle=math.radians(40))
    return before, triangle_count(obj)


def surface_error(source_points, obj):
    tree = BVHTree.FromPolygons([v.co for v in obj.data.vertices],
                               [p.vertices[:] for p in obj.data.polygons], all_triangles=True)
    distances = []
    for point in source_points:
        result = tree.find_nearest(Vector(point))
        if result[0] is not None:
            distances.append(result[3] * 1000)
    return {'sampleCount': len(distances), 'p95Mm': float(np.percentile(distances, 95)),
            'maxMm': max(distances)} if distances else {}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--archive', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path)
    parser.add_argument('--budget', type=int, default=125000)
    args = parser.parse_args(sys.argv[sys.argv.index('--') + 1:])
    manifest_path = args.archive.parent / 'assembly-manifest.json'
    if not manifest_path.exists():
        raise ValueError('Build assembly-manifest.json first; the export contains native, unplaced parts.')
    manifest = json.loads(manifest_path.read_text())
    args.output.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.object.delete(use_global=False)
    groups, samples = {}, {}
    placement_audit = []
    raw_triangles = 0
    with zipfile.ZipFile(args.archive) as archive:
        for occurrence in manifest['occurrences']:
            filename = occurrence['file']
            name, points, normals, uv, faces = read_part(archive, filename)
            matrix = np.array(occurrence['transform'], dtype=float).reshape(4, 4)
            rotation = matrix[:3, :3]
            points = points @ rotation.T + matrix[:3, 3]
            normals = normals @ np.linalg.inv(rotation)
            normals /= np.linalg.norm(normals, axis=1, keepdims=True)
            if np.linalg.det(rotation) < 0:
                faces = faces[:, ::-1].copy()
            placement_audit.append({'name': name, 'partId': occurrence['partId'],
                                    'minCadM': points.min(axis=0).tolist(), 'maxCadM': points.max(axis=0).tolist()})
            obj = mesh_object(name, points, normals, uv, faces)
            group = category(name, points)
            groups.setdefault(group, []).append(obj)
            raw_triangles += len(faces)
    # Merge static parts by material; front/rear flaps remain separate objects.
    merged, counts = {}, {}
    for group, objects in groups.items():
        bpy.ops.object.select_all(action='DESELECT')
        for obj in objects:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = objects[0]
        bpy.ops.object.join()
        obj = bpy.context.object
        obj.name = group
        obj.data.materials.clear()
        obj.data.materials.append(material(group))
        merged[group] = obj
        counts[group] = triangle_count(obj)
        step = max(1, len(obj.data.vertices) // 3000)
        samples[group] = [obj.data.vertices[i].co.copy() for i in range(0, len(obj.data.vertices), step)]
    total = sum(counts.values())
    report = {'sourceArchive': args.archive.name, 'sourceTriangles': raw_triangles,
              'visibleAssemblyOccurrences': manifest['count'],
              'assemblyPlacements': placement_audit,
              'bodyBudget': args.budget, 'lods': [],
              'coordinateMapping': 'CAD (X rearward, Z up) to Blender (-Y forward, Z up); FBX Y up',
              'materials': 'Review materials; source livery surfaces preserved, no baked logos or normal maps',
              'wheelsAndSteering': 'Excluded from CAD model; retained from the existing Unity prefab'}
    pillars = [part for part in placement_audit if part['name'] == 'pillar']
    if len(pillars) != 2 or not any(part['maxCadM'][1] < 0 for part in pillars) or not any(part['minCadM'][1] > 0 for part in pillars):
        raise ValueError('Rear-wing pillar placement check failed: expected one pillar on each side.')
    for level, factor in enumerate((1, 0.32)):
        lod = {'level': level, 'triangles': 0, 'parts': []}
        objects = []
        for group, source in merged.items():
            obj = source.copy()
            obj.data = source.data.copy()
            bpy.context.collection.objects.link(obj)
            obj.name = group + '_LOD' + str(level)
            budget = max(100, int(args.budget * factor * counts[group] / total))
            before, after = simplify(obj, budget)
            error = surface_error(samples[group], obj)
            if group in ('Carbon', 'FrontFlap', 'RearFlap'):
                activate(obj)
                bpy.ops.object.mode_set(mode='EDIT')
                bpy.ops.mesh.select_all(action='SELECT')
                bpy.ops.uv.cube_project(cube_size=0.032, correct_aspect=False,
                                        clip_to_bounds=False, scale_to_bounds=False)
                bpy.ops.object.mode_set(mode='OBJECT')
            lod['parts'].append({'name': group, 'triangles': after, 'surfaceError': error})
            lod['triangles'] += after
            objects.append(obj)
        bpy.ops.object.select_all(action='DESELECT')
        for obj in objects:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = objects[0]
        fbx = args.output / ('424_Onshape_LOD' + str(level) + '.fbx')
        bpy.ops.export_scene.fbx(filepath=str(fbx), use_selection=True, object_types={'MESH'},
                                 axis_forward='-Z', axis_up='Y', apply_unit_scale=True,
                                 bake_space_transform=True, mesh_smooth_type='FACE',
                                 use_mesh_modifiers=True, add_leaf_bones=False, bake_anim=False)
        print('CAD_LOD', level, lod['triangles'], flush=True)
        report['lods'].append(lod)
        for obj in objects:
            bpy.data.objects.remove(obj, do_unlink=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(args.output / '424_Onshape_Source.blend'))
    # Small repeatable twill maps: one 32 mm tile contains eight 4 mm tows.
    size = 512
    y, x = np.mgrid[0:size, 0:size].astype(float) / (size / 8)
    along = ((np.floor(x) + np.floor(y)) % 4) < 2
    cross = np.where(along, x % 1, y % 1)
    crown = np.sin(np.pi * cross) ** 2
    filament = np.sin(np.where(along, x, y) * 2 * np.pi * 8) * 0.025
    shade = 0.62 + 0.36 * crown + filament
    color = np.ones((size, size, 4), dtype=np.float32)
    for channel, strength in enumerate((0.24, 0.25, 0.26)):
        color[:, :, channel] = shade * strength
    height = crown * 0.000015
    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) / (2 * 0.032 / size)
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) / (2 * 0.032 / size)
    normal = np.stack((-dx, -dy, np.ones_like(dx)), axis=-1)
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
    bump = np.ones((size, size, 4), dtype=np.float32)
    bump[:, :, :3] = normal * 0.5 + 0.5
    for name, pixels in (('CarbonTwill_Albedo', color), ('CarbonTwill_Normal', bump)):
        image = bpy.data.images.new(name, width=size, height=size, alpha=False)
        image.colorspace_settings.name = 'Non-Color'
        image.pixels.foreach_set(pixels.reshape(-1))
        image.filepath_raw = str(args.output / (name + '.png'))
        image.file_format = 'PNG'
        image.save()
    (args.output / 'preparation-report.json').write_text(json.dumps(report, indent=2))
    print('CAD_PREPARATION_COMPLETE', flush=True)


if __name__ == '__main__':
    main()
