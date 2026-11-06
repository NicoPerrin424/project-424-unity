"""Geometry regression checks for the conservative enclosure certificate."""
import unittest

try:
    import numpy as np
    import trimesh
    from remove_hidden_faces import certified_inside, eligible
    GEOMETRY_AVAILABLE = True
except ImportError:
    GEOMETRY_AVAILABLE = False


@unittest.skipUnless(GEOMETRY_AVAILABLE, 'Install requirements-hidden-faces.txt for geometry tests')
class EnclosureTests(unittest.TestCase):
    def setUp(self):
        self.box = trimesh.creation.box(extents=[2, 2, 2])

    def test_completely_buried_triangle(self):
        triangle = np.array([[[-.4, -.2, 0], [.4, -.2, 0], [0, .4, 0]]])
        self.assertTrue(certified_inside(triangle, self.box)[0])

    def test_touching_or_crossing_boundary_is_kept(self):
        triangles = np.array([
            [[0, 0, 0], [1, 0, 0], [0, .5, 0]],
            [[0, 0, 0], [1.1, 0, 0], [0, .5, 0]],
            [[0, 0, 0], [.99999, 0, 0], [0, .5, 0]],
        ])
        self.assertFalse(certified_inside(triangles, self.box).any())

    def test_triangle_bridging_concavity_is_kept(self):
        # All three vertices are inside this U, but its middle crosses the gap.
        # A vertex-only containment test would delete this visible triangle.
        polygon = [[-2,-2], [2,-2], [2,2], [1,2], [1,-1], [-1,-1], [-1,2], [-2,2]]
        vertices = np.array([[x,y,z] for z in [-1,1] for x,y in polygon])
        cap = [[0,1,4], [0,4,5], [1,2,3], [1,3,4], [0,5,7], [5,6,7]]
        faces = [t[::-1] for t in cap] + [[x+8 for x in t] for t in cap]
        for a in range(8):
            b=(a+1)%8
            faces.extend([[a,b,b+8],[a,b+8,a+8]])
        shell = trimesh.Trimesh(vertices, faces, process=False)
        self.assertTrue(shell.is_watertight)
        triangle = np.array([[[-1.5,1,0], [1.5,1,0], [0,-1.5,0]]])
        self.assertFalse(certified_inside(triangle, shell)[0])

    def test_curved_shell_certifies_triangle_despite_overlapping_boundary_boxes(self):
        sphere = trimesh.creation.icosphere(subdivisions=2)
        triangle = np.array([[[.6, -.1, .7], [.1, .6, .7], [-.2, -.2, .7]]])
        self.assertTrue(certified_inside(triangle, sphere)[0])

    def test_glass_and_movable_parts_never_occlude(self):
        for name in ['Glass_LOD0', 'Headrest_LOD1', 'Roof Hatch Carbon LOD0',
                     'FrontFlap_LOD0', 'RearFlap_LOD1']:
            self.assertFalse(eligible(name))
        self.assertTrue(eligible('Interior Carbon LOD0'))


if __name__ == '__main__':
    unittest.main()
