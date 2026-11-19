import tempfile
import unittest
from pathlib import Path
from remove_duplicate_building_faces import clean, opaque_material

HEADER = b'v 0 0 0\nv 1 0 0\nv 0 0 1\nvt 0 0\nvt 1 0\nvt 0 1\nvn 0 1 0\n'
FACE = b'f 1/1/1 2/2/1 3/3/1\n'

class BuildingFaceCleanupTests(unittest.TestCase):
    def apply(self, text):
        with tempfile.TemporaryDirectory() as folder:
            source, target = Path(folder)/'source.obj', Path(folder)/'clean.obj'
            source.write_bytes(text)
            result=clean(source,target,lambda name:name=='opaque')
            return result,target.read_bytes()

    def test_cyclic_duplicate_removed_but_reverse_and_uv_seam_kept(self):
        text=HEADER+b'usemtl opaque\n'+FACE+b'f 2/2/1 3/3/1 1/1/1\n'+b'f 1/1/1 3/3/1 2/2/1\n'+b'f 1/2/1 2/2/1 3/3/1\n'
        result,out=self.apply(text)
        self.assertEqual(result['removedOpaqueFaces'],1)
        self.assertEqual(out,HEADER+b'usemtl opaque\n'+FACE+b'f 1/1/1 3/3/1 2/2/1\n'+b'f 1/2/1 2/2/1 3/3/1\n')

    def test_transparent_faces_and_original_nonface_bytes_preserved(self):
        text=HEADER+b'# retained\r\n g window\r\nusemtl glass\n'+FACE+FACE
        result,out=self.apply(text)
        self.assertEqual(result['removedOpaqueFaces'],0);self.assertEqual(result['transparentFacesPreserved'],2);self.assertEqual(out,text)

    def test_material_identity_and_negative_indices(self):
        text=HEADER+b'usemtl opaque\nf 1 2 3\nf -3 -2 -1\nv 2 0 2\nf -3 -2 -1\nusemtl glass\nf 1 2 3\n'
        result,out=self.apply(text)
        self.assertEqual(result['removedOpaqueFaces'],1);self.assertIn(b'v 2 0 2\nf -3 -2 -1\n',out)

    def test_equal_vertex_attributes_with_different_indices_are_duplicates(self):
        extra=b'v 0 0 0\nv 1 0 0\nv 0 0 1\nvt 0 0\nvt 1 0\nvt 0 1\nvn 0 1 0\n'
        result,out=self.apply(HEADER+extra+b'usemtl opaque\n'+FACE+b'f 4/4/2 5/5/2 6/6/2\n')
        self.assertEqual(result['removedOpaqueFaces'],1)

    def test_second_pass_is_idempotent(self):
        _,out=self.apply(HEADER+b'usemtl opaque\n'+FACE+FACE)
        result,again=self.apply(out)
        self.assertEqual(result['removedOpaqueFaces'],0);self.assertEqual(out,again)

    def test_unsupported_shader_is_rejected_and_transparency_not_cleaned(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder);materials=root/'Assets/Locations/Le Mans/Environment/Materials';materials.mkdir(parents=True)
            material=materials/'test.mat'
            material.write_text('m_Shader: {fileID: 46, guid: 0000000000000000f000000000000000, type: 0}\nm_CustomRenderQueue: 3000\n - _Mode: 3\n')
            self.assertFalse(opaque_material(root,'test'))
            material.write_text('m_Shader: {fileID: 45, guid: 0000000000000000f000000000000000, type: 0}\n - _Mode: 0\n')
            with self.assertRaises(ValueError):opaque_material(root,'test')

if __name__=='__main__':unittest.main()
