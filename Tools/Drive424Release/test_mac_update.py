import base64
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
from unittest.mock import patch, Mock

import mac_update
from launcher_update import LauncherUpdate


class MacUpdateTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='drive424-mac-update-test-')
        self.root = Path(self.temp.name).resolve()
        self.addCleanup(self.temp.cleanup)
        self.installed = self.root/'Installed.app'
        connection = self.installed/'Contents/Resources/Connection'
        connection.mkdir(parents=True)
        self.key = {'modulus': base64.b64encode(bytes([128])+bytes(383)).decode(), 'exponent': 'AQAB'}
        (connection/'updater.json').write_text(json.dumps({'key': self.key, 'sequence': 1}))
        self.folder = self.root/'Library/Application Support/PERRINN/Drive424/LauncherUpdate'
        self.folder.mkdir(parents=True)
        self.image = self.folder/'Drive424Setup.dmg'
        self.image.write_bytes(b'test-image')
        self.metadata = {'size': 10, 'sha256': hashlib.sha256(b'test-image').hexdigest(),
                         'launcherId': 'c'*64, 'sequence': 2, 'signature': 'A'*512}
        self.write_metadata()
        self.commands = []
        self.next_key = {'key': self.key, 'sequence': 2}

    def write_metadata(self):
        (self.folder/'update.json').write_text(json.dumps(self.metadata))

    def command(self, args, **kwargs):
        self.commands.append(args)
        if args[:2] == ['/usr/bin/hdiutil', 'attach']:
            mount = Path(args[args.index('-mountpoint')+1])
            candidate = mount/'Install Drive 424.app/Contents/Resources/Payload/Drive 424.app/Contents/Resources/Connection'
            candidate.mkdir(parents=True)
            (candidate/'launcher-id.txt').write_text(self.metadata['launcherId'])
            (candidate/'updater.json').write_text(json.dumps(self.next_key))
        elif args[:2] == ['/usr/bin/hdiutil', 'detach']:
            mount = Path(args[2]); shutil.rmtree(mount); mount.mkdir()
        return subprocess.CompletedProcess(args, 0)

    def perform(self, install):
        with patch('mac_update.Path.home', return_value=self.root), patch('mac_update.listening', return_value=False), \
                patch('mac_update.verify') as verify, patch('mac_update.subprocess.run', side_effect=self.command):
            mac_update.install_update(self.installed, install)
            return verify

    def test_verified_update_mounts_only_the_owned_image_and_uses_the_existing_installer(self):
        install = Mock()
        verify = self.perform(install)
        self.assertTrue(verify.called)
        install.assert_called_once()
        self.assertEqual(install.call_args.kwargs, {'approved_update': True})
        self.assertIn('-readonly', self.commands[0])
        self.assertEqual(self.commands[0][-1], str(self.image))
        self.assertEqual(self.commands[-1][:2], ['/usr/bin/hdiutil', 'detach'])
        self.assertEqual(list(self.folder.glob('mount-*')), [])

    def test_invalid_signature_or_image_never_mounts_or_installs(self):
        install = Mock()
        with patch('mac_update.Path.home', return_value=self.root), \
                patch('mac_update.verify', side_effect=ValueError('signature rejected')), \
                patch('mac_update.subprocess.run') as run:
            with self.assertRaises(ValueError): mac_update.install_update(self.installed, install)
            run.assert_not_called(); install.assert_not_called()
        self.image.write_bytes(b'bad-image!')
        with self.assertRaisesRegex(ValueError, 'verification failed'): self.perform(install)
        self.assertEqual(self.commands, []); install.assert_not_called()

    def test_older_sequence_or_key_change_never_installs_and_detaches(self):
        install = Mock()
        self.metadata['sequence'] = 1; self.write_metadata()
        with self.assertRaisesRegex(ValueError, 'older'): self.perform(install)
        self.assertEqual(self.commands, [])
        self.metadata['sequence'] = 2; self.write_metadata()
        self.next_key['sequence'] = 3
        with self.assertRaisesRegex(ValueError, 'pinned release key'): self.perform(install)
        install.assert_not_called()
        self.assertEqual(self.commands[-1][:2], ['/usr/bin/hdiutil', 'detach'])

    def test_packaged_forget_command_revokes_local_record_without_starting_or_updating(self):
        import mac_launcher
        from browser_approval import BrowserApproval
        approval = BrowserApproval(self.root/'Library/Application Support/PERRINN/Drive424')
        approval.path.parent.mkdir(parents=True, exist_ok=True)
        approval.remember('a'*64)
        with patch('mac_launcher.sys.platform', 'darwin'), patch('mac_launcher.sys.frozen', True, create=True), patch('mac_launcher.sys.executable', str(self.installed/'Contents/MacOS/Drive424Launcher')), patch('mac_launcher.Path.home', return_value=self.root), patch('mac_launcher.run') as run, patch('mac_launcher.Connection') as connection, patch('mac_launcher.install') as install:
            mac_launcher.main(['--forget-browser'])
            connection.assert_not_called()
            install.assert_not_called()
            self.assertEqual(run.call_args.args[0][0], '/usr/bin/osascript')
        self.assertFalse(approval.path.exists())

    def test_mac_transfer_uses_user_data_outside_the_app_and_a_fixed_handoff(self):
        connection = self.installed/'Contents/Resources/Connection'
        with patch('launcher_update.sys.platform', 'darwin'):
            updater = LauncherUpdate(connection, data=self.root/'Data')
        self.assertFalse(updater.folder.is_relative_to(self.installed))
        self.assertEqual(updater.path.name, 'Drive424Setup.dmg')
        body = {'action': 'begin', **self.metadata}
        updater.begin(body); updater.receive(0, b'test-image')
        with patch('launcher_update.verify') as verify, patch('launcher_update.subprocess.Popen') as launch:
            self.assertEqual(updater.install(), {'updating': True})
            self.assertIn(b'\nmacos\n', verify.call_args.args[1])
            self.assertEqual(launch.call_args.args[0][1:], ['--install-update'])
            self.assertTrue(launch.call_args.kwargs['start_new_session'])
            self.assertFalse(launch.call_args.kwargs.get('shell', False))
        self.assertEqual(json.loads((updater.folder/'update.json').read_text()), self.metadata)


if __name__ == '__main__': unittest.main()
