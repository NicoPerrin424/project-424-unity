import base64
import hashlib
import json
from pathlib import Path
import plistlib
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


class MacRegistrationUpdateTests(unittest.TestCase):
    def setUp(self):
        import mac_launcher
        self.launcher = mac_launcher
        self.temp = tempfile.TemporaryDirectory(prefix='drive424-registration-test-')
        self.root = Path(self.temp.name).resolve()
        self.addCleanup(self.temp.cleanup)
        self.source = self.root / 'Candidate.app'
        self.target = self.root / 'Applications/PERRINN Drive 424.app'
        for app, identity in ((self.source, 'c' * 64), (self.target, 'a' * 64)):
            contents = app / 'Contents'
            contents.mkdir(parents=True)
            (contents / 'Info.plist').write_bytes(plistlib.dumps({'CFBundleIdentifier': mac_launcher.APP_ID}))
            executable = contents / 'Resources/Base/Drive424.app/Contents/MacOS/Drive424'
            executable.parent.mkdir(parents=True)
            executable.write_text('fixture player')
            connection = contents / 'Resources/Connection'
            connection.mkdir()
            (connection / 'launcher-id.txt').write_text(identity)
        self.agent = self.root / 'Library/LaunchAgents' / (mac_launcher.LABEL + '.plist')
        self.agent.parent.mkdir(parents=True)
        self.configuration = {'Label': mac_launcher.LABEL,
                              'ProgramArguments': [str(self.target / 'Contents/MacOS/Drive424Launcher'), '--serve'],
                              'RunAtLoad': True, 'LimitLoadToSessionType': 'Aqua'}
        # Binary plists prove preservation is semantic, not a particular serialization.
        self.original = plistlib.dumps(self.configuration, fmt=plistlib.FMT_BINARY)
        self.agent.write_bytes(self.original)
        self.inode = self.agent.stat().st_ino
        self.stamp = self.agent.stat().st_mtime_ns
        self.loaded = True
        self.commands = []
        self.failure = None
        self.data = self.root / 'Library/Application Support/PERRINN/Drive424'
        self.data.mkdir(parents=True)
        (self.data / 'installed.json').write_text('existing receipt')
        (self.data / 'browser-approval.json').write_text('existing approval')

    def command(self, arguments, **options):
        self.commands.append(arguments)
        if arguments[:2] == ['/bin/launchctl', 'print']:
            return subprocess.CompletedProcess(arguments, 0 if self.loaded else 1)
        if self.failure and arguments[:2] == ['/bin/launchctl', self.failure]:
            self.failure = None
            raise subprocess.CalledProcessError(1, arguments)
        return subprocess.CompletedProcess(arguments, 0)

    def perform(self, *, ready_error=None, approved_update=False, consent_error=None, occupied=False):
        with patch('mac_launcher.Path.home', return_value=self.root), \
                patch('mac_launcher.subprocess.run', side_effect=self.command), \
                patch('mac_launcher.prepare_update', side_effect=consent_error) as prepare, \
                patch('mac_launcher.listening', return_value=occupied), \
                patch('mac_launcher.wait_ready', side_effect=ready_error) as ready, \
                patch('mac_launcher.shutil.disk_usage', return_value=Mock(free=3 * 1024 ** 3)):
            self.launcher.install(self.source, approved_update=approved_update)
        return prepare, ready

    def actions(self):
        return [args[1] for args in self.commands if args[0] == '/bin/launchctl']

    def assert_agent_untouched(self):
        self.assertEqual(self.agent.read_bytes(), self.original)
        self.assertEqual(self.agent.stat().st_ino, self.inode)
        self.assertEqual(self.agent.stat().st_mtime_ns, self.stamp)

    def assert_identity(self, expected):
        self.assertEqual((self.target / 'Contents/Resources/Connection/launcher-id.txt').read_text(), expected * 64)
        self.assertEqual((self.data / 'installed.json').read_text(), 'existing receipt')
        self.assertEqual((self.data / 'browser-approval.json').read_text(), 'existing approval')

    def test_loaded_matching_agent_is_reused_for_manual_and_approved_updates(self):
        prepare, ready = self.perform()
        prepare.assert_called_once_with(self.target, mac_installer=True)
        ready.assert_called_once_with('c' * 64)
        self.assertEqual(self.actions(), ['print', 'kickstart'])
        self.assert_agent_untouched()
        self.assert_identity('c')
        self.commands.clear()
        prepare, ready = self.perform(approved_update=True)
        prepare.assert_not_called()
        ready.assert_called_once_with('c' * 64)
        self.assertEqual(self.actions(), ['print', 'kickstart'])
        self.assert_agent_untouched()

    def test_unloaded_matching_agent_is_bootstrapped_without_rewriting_it(self):
        self.loaded = False
        self.perform()
        self.assertEqual(self.actions(), ['print', 'bootstrap'])
        self.assert_agent_untouched()
        self.assert_identity('c')

    def test_first_install_creates_and_bootstraps_the_agent(self):
        self.loaded = False
        self.agent.unlink()
        shutil.rmtree(self.target)
        self.perform()
        self.assertEqual(self.actions(), ['print', 'bootstrap'])
        self.assertEqual(plistlib.loads(self.agent.read_bytes()), self.configuration)
        self.assert_identity('c')

    def test_legacy_configuration_is_replaced_and_registered(self):
        legacy = {**self.configuration, 'ProgramArguments': ['/usr/bin/open', '-g', str(self.target)]}
        self.agent.write_bytes(plistlib.dumps(legacy))
        self.perform()
        self.assertEqual(self.actions(), ['print', 'bootout', 'bootstrap'])
        self.assertEqual(plistlib.loads(self.agent.read_bytes()), self.configuration)
        self.assert_identity('c')

    def test_readiness_failure_restores_bundle_and_restarts_retained_job(self):
        with self.assertRaisesRegex(RuntimeError, 'not ready'):
            self.perform(ready_error=RuntimeError('not ready'))
        self.assertEqual(self.actions(), ['print', 'kickstart', 'kickstart'])
        restart = [args for args in self.commands if args[:2] == ['/bin/launchctl', 'kickstart']]
        self.assertIn('-k', restart[0])
        self.assertIn('-k', restart[1])
        self.assert_agent_untouched()
        self.assert_identity('a')
        self.assertFalse(any(args[0] == '/usr/bin/open' for args in self.commands))

    def test_kickstart_failure_also_restores_the_retained_job_and_bundle(self):
        self.failure = 'kickstart'
        with self.assertRaises(subprocess.CalledProcessError):
            self.perform()
        self.assertEqual(self.actions(), ['print', 'kickstart', 'kickstart'])
        self.assert_agent_untouched()
        self.assert_identity('a')

    def test_failed_legacy_migration_restores_original_plist_and_bundle(self):
        legacy = plistlib.dumps({'Label': self.launcher.LABEL, 'ProgramArguments': ['/usr/bin/open', '-g', str(self.target)]})
        self.agent.write_bytes(legacy)
        self.failure = 'bootstrap'
        with self.assertRaises(subprocess.CalledProcessError):
            self.perform()
        self.assertEqual(self.actions(), ['print', 'bootout', 'bootstrap', 'bootout', 'bootstrap'])
        self.assertEqual(self.agent.read_bytes(), legacy)
        self.assert_identity('a')

    def test_failed_first_install_removes_the_new_bundle_and_registration(self):
        self.loaded = False
        self.agent.unlink()
        shutil.rmtree(self.target)
        with self.assertRaisesRegex(RuntimeError, 'not ready'):
            self.perform(ready_error=RuntimeError('not ready'))
        self.assertEqual(self.actions(), ['print', 'bootstrap', 'bootout'])
        self.assertFalse(self.agent.exists())
        self.assertFalse(self.target.exists())

    def test_declined_manual_install_does_not_change_registration_or_bundle(self):
        self.perform(consent_error=self.launcher.InstallNotApproved('declined'))
        self.assertEqual(self.actions(), ['print'])
        self.assert_agent_untouched()
        self.assert_identity('a')

    def test_approved_update_refuses_an_occupied_connection_before_replacement(self):
        with self.assertRaisesRegex(RuntimeError, 'still running'):
            self.perform(approved_update=True, occupied=True)
        self.assertEqual(self.actions(), ['print'])
        self.assert_agent_untouched()
        self.assert_identity('a')


if __name__ == '__main__': unittest.main()
