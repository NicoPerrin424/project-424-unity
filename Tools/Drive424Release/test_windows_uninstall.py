import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from browser_approval import BrowserApproval, fingerprint
import uninstall_windows


class WindowsUninstallTests(unittest.TestCase):
    def test_default_keeps_content_and_reinstall_receipts_but_forgets_browser(self):
        self.check_removal(delete_content=False)

    def test_explicit_content_removal_keeps_recordings_and_unrelated_files(self):
        self.check_removal(delete_content=True)

    def check_removal(self, *, delete_content):
        with tempfile.TemporaryDirectory() as folder:
            home = Path(folder).resolve(); root = home / 'PERRINN/Drive424'
            (root/'Connection').mkdir(parents=True)
            for name in ('Content', 'Objects'):
                (root/name).mkdir(); (root/name/'bundle').write_text('download')
            for name in ('installed.json', 'installed-silverstone.json', 'selected-content.json'):
                (root/name).write_text('receipt')
            (root/'unrelated.txt').write_text('keep')
            laps = home/'Documents/lap.csv'; laps.parent.mkdir(); laps.write_text('recording')
            digest = fingerprint('https://www.perrinn.com', 'a'*64)
            BrowserApproval(root).remember(digest)
            with patch.object(uninstall_windows, '__file__', str(root/'Connection/uninstall_windows.py')), \
                    patch.object(uninstall_windows.sys, 'platform', 'win32'), \
                    patch.dict(os.environ, {'LOCALAPPDATA':str(home)}), \
                    patch.object(uninstall_windows, 'prepare_update') as prepare:
                uninstall_windows.prepare(delete_content=delete_content)
            prepare.assert_called_once_with(root)
            self.assertFalse(BrowserApproval(root).accepts(digest))
            self.assertEqual((root/'Objects/bundle').exists(), not delete_content)
            self.assertEqual((root/'Content/bundle').exists(), not delete_content)
            self.assertEqual((root/'installed.json').exists(), not delete_content)
            self.assertEqual((root/'selected-content.json').exists(), not delete_content)
            self.assertEqual(laps.read_text(), 'recording')
            self.assertEqual((root/'unrelated.txt').read_text(), 'keep')

    def test_busy_or_declined_connection_prevents_any_deletion_or_revocation(self):
        with tempfile.TemporaryDirectory() as folder:
            home = Path(folder).resolve(); root = home/'PERRINN/Drive424'
            (root/'Connection').mkdir(parents=True); (root/'Objects').mkdir()
            bundle=root/'Objects/bundle'; bundle.write_text('download')
            digest=fingerprint('https://www.perrinn.com', 'a'*64)
            BrowserApproval(root).remember(digest)
            with patch.object(uninstall_windows,'__file__',str(root/'Connection/uninstall_windows.py')), \
                    patch.object(uninstall_windows.sys,'platform','win32'), \
                    patch.dict(os.environ,{'LOCALAPPDATA':str(home)}), \
                    patch.object(uninstall_windows,'prepare_update',side_effect=RuntimeError('Busy')):
                with self.assertRaisesRegex(RuntimeError,'Busy'):
                    uninstall_windows.prepare(delete_content=True)
            self.assertEqual(bundle.read_text(),'download')
            self.assertTrue(BrowserApproval(root).accepts(digest))

    def test_foreign_installation_is_rejected_before_contact_or_deletion(self):
        with patch.object(uninstall_windows.sys,'platform','win32'), \
                patch.dict(os.environ,{'LOCALAPPDATA':'/unrelated'}), \
                patch.object(uninstall_windows,'prepare_update') as prepare:
            with self.assertRaisesRegex(RuntimeError,'Unrecognised'):
                uninstall_windows.prepare(delete_content=True)
            prepare.assert_not_called()

    def test_content_symlink_never_removes_external_files(self):
        with tempfile.TemporaryDirectory() as folder:
            home=Path(folder).resolve(); root=home/'PERRINN/Drive424'
            (root/'Connection').mkdir(parents=True); external=home/'External'; external.mkdir()
            (external/'keep').write_text('safe'); (root/'Content').symlink_to(external, target_is_directory=True)
            with patch.object(uninstall_windows,'__file__',str(root/'Connection/uninstall_windows.py')), \
                    patch.object(uninstall_windows.sys,'platform','win32'), \
                    patch.dict(os.environ,{'LOCALAPPDATA':str(home)}), \
                    patch.object(uninstall_windows,'prepare_update'):
                uninstall_windows.prepare(delete_content=True)
            self.assertEqual((external/'keep').read_text(),'safe')
            self.assertFalse((root/'Content').exists())


if __name__ == '__main__':
    unittest.main()
