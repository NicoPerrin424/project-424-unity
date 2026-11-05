import unittest

from assembly_manifest import build, occurrences, part_key


IDENTITY = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]


class AssemblyPlacementTests(unittest.TestCase):
    def test_repeated_parts_use_absolute_occurrence_placements(self):
        left = {'id': 'left', 'name': 'pillar <1>', 'type': 'Part', 'partId': 'P', 'elementId': 'E'}
        right = dict(left, id='right', name='pillar <2>')
        shifted = list(IDENTITY)
        shifted[7] = 0.36
        assembly = {'rootAssembly': {'instances': [left, right], 'occurrences': [
            {'path': ['left'], 'transform': IDENTITY}, {'path': ['right'], 'transform': shifted}]}}
        catalog = {'pillar': [{'file': 'pillar.gltf', 'min': [2.9, -0.195, 0.3], 'max': [3.75, -0.165, 0.97]}]}
        result = build(assembly, catalog, {})
        self.assertEqual(result['count'], 2)
        self.assertEqual(result['occurrences'][0]['file'], result['occurrences'][1]['file'])
        self.assertEqual(result['occurrences'][0]['transform'][7], 0)
        self.assertEqual(result['occurrences'][1]['transform'][7], 0.36)

    def test_excludes_hidden_and_suppressed_parts(self):
        parts = [{'id': name, 'name': name, 'type': 'Part', 'suppressed': name == 'suppressed'}
                 for name in ('visible', 'hidden', 'suppressed')]
        assembly = {'rootAssembly': {'instances': parts, 'occurrences': [
            {'path': [item['id']], 'transform': IDENTITY, 'hidden': item['id'] == 'hidden'} for item in parts]}}
        self.assertEqual([item['id'] for item, _ in occurrences(assembly)], ['visible'])

    def test_ambiguous_part_names_are_resolved_using_native_bounds(self):
        item = {'id': 'cover', 'name': 'cover <1>', 'type': 'Part', 'partId': 'P', 'elementId': 'E'}
        assembly = {'rootAssembly': {'instances': [item], 'occurrences': [{'path': ['cover'], 'transform': IDENTITY}]}}
        catalog = {'cover': [
            {'file': 'front.gltf', 'min': [-0.35, -0.35, 0.484], 'max': [0.095, 0.35, 0.645]},
            {'file': 'rear.gltf', 'min': [1.7, -0.675, 0.37], 'max': [3.2, 0.675, 0.95]}]}
        boxes = {part_key(item): {'lowX': 1.699, 'lowY': -0.675, 'lowZ': 0.32,
                                  'highX': 3.209, 'highY': 0.675, 'highZ': 0.97}}
        self.assertEqual(build(assembly, catalog, boxes)['occurrences'][0]['file'], 'rear.gltf')


if __name__ == '__main__':
    unittest.main()
