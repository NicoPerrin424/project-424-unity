import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from types import SimpleNamespace
from unittest.mock import patch
from serve import Connection
from driver_appearance import appearance_arguments, validate_appearance, COLOURS

class AppearanceTests(unittest.TestCase):
    def value(self, **patch):
        return dict(version=1, accountUid='driver', displayName='Nicolas Perrin', colourId='white', **patch)

    def test_all_nine_colours_and_name_are_carried_without_identity_replacement(self):
        for colour in COLOURS:
            value=self.value();value['colourId']=colour
            self.assertEqual(validate_appearance(value,'driver'),value)
        for patch in ({'accountUid':'other'}, {'colourId':'neon'}, {'version':True}, {'displayName':'\n'}, {'displayName':'x'*101}, {'displayName':'<b>Driver</b>\x00'}, {'avatarUrl':'https://example.com/private'}):
            value=self.value();value.update(patch)
            with self.assertRaises(ValueError):validate_appearance(value,'driver')

    def test_legacy_photo_is_discarded_without_decoding_or_writing_it(self):
        for photo in ('not-an-image', 'A'*65536):
            value=self.value(avatarPng=photo)
            self.assertEqual(validate_appearance(value,'driver'),self.value())
            with tempfile.TemporaryDirectory() as folder:
                appearance_arguments(Path(folder),value,'driver')
                self.assertNotIn('avatarPng',json.loads((Path(folder)/'driver-appearance.json').read_text()))
        for photo in (None, 'A'*65537):
            with self.assertRaises(ValueError):validate_appearance(self.value(avatarPng=photo),'driver')

    def test_failed_process_start_removes_the_private_snapshot(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder);player=root/'player';player.write_bytes(b'')
            store=SimpleNamespace(root=root,content=root,config={'files':{'v1/catalog.json':{'sha256':'a'*64}}},settings=lambda:None)
            connection=object.__new__(Connection)
            connection.selected=lambda _:store;connection.appearance_api=True;connection.recording_session_api=True
            connection.running=lambda:False;connection.status=lambda _:dict(state='ready');connection.base_compatible=lambda _:True
            connection.player=player;connection.app=None;connection.pending=None
            with patch('serve.LapStore.session',return_value={}), patch('serve.subprocess.Popen',side_effect=OSError('cannot start')):
                with self.assertRaises(OSError):connection.launch(None,owner='driver',appearance=self.value())
            self.assertFalse((root/'driver-appearance.json').exists())
            self.assertIsNone(connection.pending)

    def test_file_and_hash_match_and_legacy_launch_needs_no_file(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder)
            self.assertEqual(appearance_arguments(root,None,None),[])
            args=appearance_arguments(root,self.value(),'driver')
            raw=(root/'driver-appearance.json').read_bytes()
            self.assertEqual(json.loads(raw),self.value())
            self.assertEqual(args,['-drive424Appearance',str(root/'driver-appearance.json'),'-drive424AppearanceSha256',hashlib.sha256(raw).hexdigest()])
            self.assertFalse((root/'driver-appearance.tmp').exists())

if __name__=='__main__':unittest.main()
