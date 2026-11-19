import tempfile
import unittest
from pathlib import Path
from package_windows import copy_player

class RuntimePayloadTests(unittest.TestCase):
    def test_runtime_and_crash_handler_stay_but_generated_debug_artifacts_do_not(self):
        with tempfile.TemporaryDirectory() as directory:
            root=Path(directory);source=root/'Player';source.mkdir()
            for name in ('Drive424.exe','UnityCrashHandler64.exe','Drive424_Data/Managed/Assembly-CSharp.dll',
                         'Drive424_BurstDebugInformation_DoNotShip/Data/debug.pdb','mono_crash.mem.1.blob','crash.dmp','Player.log'):
                file=source/name;file.parent.mkdir(parents=True,exist_ok=True);file.write_bytes(b'test')
            destination=root/'Base';copy_player(source,destination)
            self.assertTrue((destination/'Drive424.exe').is_file())
            self.assertTrue((destination/'UnityCrashHandler64.exe').is_file())
            self.assertTrue((destination/'Drive424_Data/Managed/Assembly-CSharp.dll').is_file())
            self.assertFalse((destination/'Drive424_BurstDebugInformation_DoNotShip').exists())
            self.assertFalse(any((destination/name).exists() for name in ('mono_crash.mem.1.blob','crash.dmp','Player.log')))
