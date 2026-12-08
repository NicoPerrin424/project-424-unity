import hashlib
import json
from pathlib import Path
import plistlib
import tempfile
import types
import unittest
from unittest.mock import MagicMock, patch

from browser_approval import BrowserApproval, fingerprint
import install_macos
import install_windows
import start_connection


class StartupTests(unittest.TestCase):
    def test_links_cannot_select_commands_paths_or_other_actions(self):
        with patch.object(start_connection, 'start', return_value=True) as start:
            self.assertTrue(start_connection.main([]))
            self.assertTrue(start_connection.main([start_connection.START_URL]))
            for arguments in [['perrinn-drive424://stop'], ['perrinn-drive424://start?path=other'],
                              ['perrinn-drive424://start', '--command'], ['http://example.com']]:
                with self.assertRaises(ValueError):
                    start_connection.main(arguments)
            self.assertEqual(start.call_count, 2)

    def test_windows_start_menu_opens_the_fixed_page_and_starts_the_existing_helper(self):
        with patch('start_connection.sys.platform', 'win32'), \
                patch('start_connection.start', return_value=False) as start, \
                patch('webbrowser.open', return_value=True) as page:
            self.assertTrue(start_connection.main(['--open-page']))
            start.assert_called_once_with()
            page.assert_called_once_with('https://www.perrinn.com/drive-424')
        with patch('start_connection.sys.platform', 'darwin'):
            with self.assertRaises(ValueError):
                start_connection.main(['--open-page'])

    def test_manual_start_reuses_existing_connection_without_replacing_approval(self):
        with patch('start_connection.socket.create_connection') as connect, patch('start_connection.subprocess.Popen') as spawn:
            self.assertFalse(start_connection.start(Path('/fixed/Connection')))
            connect.assert_called_once_with(('127.0.0.1', 42485), timeout=1)
            spawn.assert_not_called()

    def test_windows_start_menu_can_revoke_remembered_approval(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            approval = BrowserApproval(root)
            digest = fingerprint('https://perrinn.com', 'a' * 64)
            approval.remember(digest)
            with patch('start_connection.sys.platform', 'win32'), \
                    patch('start_connection.windows_data', return_value=root), \
                    patch('ctypes.windll', create=True):
                with self.assertRaises(ValueError):
                    start_connection.main(['perrinn-drive424://--forget-browser'])
                self.assertTrue(approval.accepts(digest))
                self.assertTrue(start_connection.main(['--forget-browser']))
                self.assertFalse(approval.accepts(digest))

    def test_stopped_connection_starts_only_the_fixed_server_without_browser_arguments(self):
        with tempfile.TemporaryDirectory() as folder:
            home = Path(folder)
            tool = home / 'Connection'; tool.mkdir(); (tool / 'serve.py').write_text('# fixed')
            with patch('start_connection.socket.create_connection', side_effect=ConnectionRefusedError), \
                    patch('start_connection.Path.home', return_value=home), \
                    patch('start_connection.sys.platform', 'darwin'), \
                    patch('start_connection.subprocess.Popen') as spawn:
                self.assertTrue(start_connection.start(tool))
                self.assertEqual(spawn.call_args.args[0], [start_connection.sys.executable, '-B', str(tool / 'serve.py')])
                self.assertTrue(spawn.call_args.kwargs['start_new_session'])
                self.assertEqual(spawn.call_args.kwargs['cwd'], tool)

    def test_windows_connection_does_not_hold_the_replaceable_directory(self):
        with tempfile.TemporaryDirectory() as folder:
            data = Path(folder); tool = data/'Connection'; tool.mkdir(); (tool/'serve.py').write_text('# fixed')
            with patch('start_connection.sys.platform', 'win32'), \
                    patch('start_connection.windows_data', return_value=data), \
                    patch('start_connection.socket.create_connection', side_effect=ConnectionRefusedError), \
                    patch('start_connection.subprocess.DETACHED_PROCESS', 8, create=True), \
                    patch('start_connection.subprocess.CREATE_NEW_PROCESS_GROUP', 512, create=True), \
                    patch('start_connection.subprocess.Popen') as spawn:
                self.assertTrue(start_connection.start(tool))
                self.assertEqual(spawn.call_args.kwargs['cwd'], data)
                self.assertEqual(spawn.call_args.args[0][-1], str(tool/'serve.py'))

    def test_windows_uri_registration_is_current_user_and_always_uses_the_fixed_launcher(self):
        registry = MagicMock()
        registry.HKEY_CURRENT_USER = 'current-user'; registry.REG_SZ = 'string'
        with patch.dict('sys.modules', {'winreg': registry}):
            install_windows.register_start_link(Path('C:/Users/With space/PERRINN/Drive424'))
        self.assertEqual([call.args[0] for call in registry.CreateKey.call_args_list], ['current-user', 'current-user'])
        values = [call.args[-1] for call in registry.SetValueEx.call_args_list]
        self.assertEqual(values[:2], ['URL:Drive 424 connection', ''])
        self.assertIn('Runtime/pythonw.exe', values[-1])
        self.assertIn('Connection/start_connection.py', values[-1])
        self.assertTrue(values[-1].endswith('"%1"'))

    def test_mac_install_registers_login_and_manual_start_and_opens_immediately(self):
        with tempfile.TemporaryDirectory() as folder:
            home = Path(folder); calls = []
            def run(arguments, **options):
                calls.append(arguments)
                if arguments[:2] == ['/bin/launchctl', 'print']:
                    return types.SimpleNamespace(returncode=1)
                if arguments[0] == '/usr/bin/osacompile':
                    target = Path(arguments[2]); (target / 'Contents').mkdir(parents=True)
                    (target / 'Contents/Info.plist').write_bytes(plistlib.dumps({}))
                return types.SimpleNamespace(returncode=0)
            with patch('install_macos.sys.platform', 'darwin'), patch('install_macos.Path.home', return_value=home), \
                    patch('install_macos.check_installation'), patch('install_macos.subprocess.run', side_effect=run):
                install_macos.install()
            app = home / 'Applications/PERRINN Drive 424.app'
            info = plistlib.loads((app / 'Contents/Info.plist').read_bytes())
            self.assertEqual(info['CFBundleURLTypes'][0]['CFBundleURLSchemes'], ['perrinn-drive424'])
            agent = plistlib.loads((home / 'Library/LaunchAgents' / (install_macos.LABEL + '.plist')).read_bytes())
            self.assertTrue(agent['RunAtLoad']); self.assertNotIn('KeepAlive', agent)
            self.assertEqual(agent['ProgramArguments'], ['/usr/bin/open', '-g', str(app)])
            self.assertIn(['/usr/bin/open', '-g', str(app)], calls)
            self.assertTrue(any(call[:2] == ['/bin/launchctl', 'bootstrap'] for call in calls))

    def test_disabling_mac_startup_preserves_the_manual_launcher(self):
        with tempfile.TemporaryDirectory() as folder:
            home = Path(folder); app = home / 'Applications/PERRINN Drive 424.app'; app.mkdir(parents=True)
            plist = home / 'Library/LaunchAgents' / (install_macos.LABEL + '.plist')
            plist.parent.mkdir(parents=True); plist.write_bytes(b'owned')
            with patch('install_macos.sys.platform', 'darwin'), patch('install_macos.Path.home', return_value=home), \
                    patch('install_macos.subprocess.run', return_value=types.SimpleNamespace(returncode=0)) as run:
                install_macos.install(remove=True)
            self.assertFalse(plist.exists()); self.assertTrue(app.exists())
            self.assertFalse(any(call.args[0][0] == '/usr/bin/open' for call in run.call_args_list))

    def test_mac_setup_requires_a_compatible_base_before_registering_startup(self):
        with tempfile.TemporaryDirectory() as folder:
            project = Path(folder); tool = project / 'Tools/Drive424Release'; tool.mkdir(parents=True)
            for name in ('serve.py','start_connection.py','release_store.py','native_consent.py','native_window.py','release.json'):
                (tool / name).write_text('# fixture')
            player = project / 'Builds/Drive424/Nordschleife/Player'; player.mkdir(parents=True)
            marker = player / 'content-api.json'
            marker.write_text(json.dumps({'contentApi':2,'settingsSchema':1,'assemblySha256':hashlib.sha256(b'assembly').hexdigest()}))
            executable = player / 'Drive424.app/Contents/MacOS/Drive424'; executable.parent.mkdir(parents=True); executable.write_text('base'); executable.chmod(0o755)
            assembly = player / 'Drive424.app/Contents/Resources/Data/Managed/Assembly-CSharp.dll'; assembly.parent.mkdir(parents=True); assembly.write_bytes(b'assembly')
            install_macos.check_installation(tool)
            assembly.write_bytes(b'changed')
            with self.assertRaises(RuntimeError):
                install_macos.check_installation(tool)


if __name__ == '__main__':
    unittest.main()
