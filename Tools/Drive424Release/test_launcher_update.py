import base64
import hashlib
import http.client
import json
from pathlib import Path
import plistlib
import tempfile
import threading
import types
import unittest
import ctypes
import subprocess
import sys
from unittest.mock import MagicMock, patch

import installer_update
import launcher_version
import mac_launcher
import install_windows
from serve import Connection


class LauncherUpdateTests(unittest.TestCase):
    def test_windows_free_port_does_not_depend_on_delayed_tcp_refusal(self):
        with patch('installer_update.sys.platform', 'win32'), \
                patch('installer_update.socket.SO_EXCLUSIVEADDRUSE', 1, create=True), \
                patch('installer_update.socket.socket') as socket, \
                patch('installer_update.socket.create_connection', side_effect=TimeoutError('timed out')) as connect:
            self.assertFalse(installer_update.listening())
            socket.return_value.__enter__.return_value.bind.assert_called_once_with(('127.0.0.1', 42485))
            connect.assert_not_called()

    def test_windows_occupied_or_inaccessible_port_cannot_be_treated_as_free(self):
        with patch('installer_update.sys.platform', 'win32'), \
                patch('installer_update.socket.SO_EXCLUSIVEADDRUSE', 1, create=True), \
                patch('installer_update.socket.socket') as socket:
            for error in (OSError('in use'), PermissionError('denied')):
                socket.return_value.__enter__.return_value.bind.side_effect = error
                self.assertTrue(installer_update.listening())

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='drive424-updater-test-')
        self.root = Path(self.temp.name)
        config = {'bucket':'perrinn-d5fc1.appspot.com','prefix':'fixture','id':'a'*20,
                  'track':'nordschleife','platform':'macos','version':1,
                  'files':{'v1/catalog.json':{'size':2,'sha256':hashlib.sha256(b'{}').hexdigest()}}}
        (self.root / 'release.json').write_text(json.dumps(config))
        self.marker = self.root / 'content-api.json'; self.marker.write_text('{}')

    def tearDown(self):
        self.temp.cleanup()

    def test_package_identity_changes_for_launcher_release_and_base_but_not_user_files(self):
        first = launcher_version.launcher_id(self.root, 'macos', self.marker)
        (self.root / 'installed.json').write_text('user receipt')
        self.assertEqual(first, launcher_version.launcher_id(self.root, 'macos', self.marker))
        (self.root / 'serve.py').write_text('new helper')
        second = launcher_version.launcher_id(self.root, 'macos', self.marker)
        self.assertNotEqual(first, second)
        self.marker.write_text('{"assemblySha256":"new"}')
        self.assertNotEqual(second, launcher_version.launcher_id(self.root, 'macos', self.marker))
        (self.root / 'serve.py').write_bytes(b'x' * (256 * 1024 + 1))
        with self.assertRaises(ValueError):
            launcher_version.launcher_id(self.root, 'macos', self.marker)

    def test_packaged_connection_imports_in_an_isolated_python_process(self):
        import shutil
        tool = Path(__file__).resolve().parent
        package = self.root/'Connection'
        package.mkdir()
        for name in launcher_version.SOURCES:
            shutil.copy2(tool/name, package/name)
        completed = subprocess.run([sys.executable, '-I', '-c',
            'import sys; sys.path.insert(0, sys.argv[1]); import serve, game_radio, setup_mailbox', str(package)],
            capture_output=True, text=True, timeout=15)
        self.assertEqual(completed.returncode, 0, completed.stderr)
        first = launcher_version.launcher_id(package, 'windows', self.marker)
        helper = package/'local_clock.py'
        helper.write_text(helper.read_text()+'\n# Changed clock implementation\n')
        self.assertNotEqual(first, launcher_version.launcher_id(package, 'windows', self.marker))

    def test_version_probe_has_no_approval_and_shutdown_requires_owned_idle_approval(self):
        confirms = []
        server = Connection(self.root, data=self.root / 'Data', confirm=lambda *_: confirms.append(True) or True, port=0)
        server.launcher_id = 'b' * 64
        thread = threading.Thread(target=server.serve_forever, daemon=True); thread.start()
        def call(method, path, body=None, token=None, origin='https://www.perrinn.com'):
            connection = http.client.HTTPConnection('127.0.0.1', server.server_address[1], timeout=3)
            headers = {'Origin':origin,'Content-Type':'application/json'}
            if token: headers['Authorization'] = 'Bearer ' + token
            try:
                connection.request(method, '/api/' + path, json.dumps(body) if body is not None else None, headers)
                response = connection.getresponse(); raw = response.read()
                return response.status, dict(response.getheaders()), json.loads(raw) if raw else None
            finally: connection.close()
        try:
            status, headers, _ = call('OPTIONS', 'approve')
            self.assertEqual(status, 204); self.assertEqual(headers['X-Drive424-Version'], 'b'*64)
            self.assertEqual(confirms, [])
            self.assertEqual(call('OPTIONS', 'approve', origin='https://attacker.example')[0], 403)
            self.assertEqual(call('POST', 'action', {'action':'prepare-update'})[0], 401)
            pair = call('POST', 'approve', {})[2]; token = pair['token']
            self.assertEqual(pair['launcherProtocol'], 2)
            self.assertEqual(pair['launchClockProtocol'], 1)
            server.app = types.SimpleNamespace(poll=lambda: None)
            self.assertEqual(call('POST', 'action', {'action':'prepare-update'}, token)[0], 409)
            self.assertFalse(server.closing.is_set())
            server.app = None
            receipt = server.store.root / 'installed.json'; receipt.write_text('preserve')
            self.assertEqual(call('POST', 'action', {'action':'prepare-update'}, token, origin='https://perrinn.com')[0], 401)
            self.assertEqual(call('POST', 'action', {'action':'prepare-update'}, token)[2], {'updating':True})
            thread.join(timeout=3); self.assertFalse(thread.is_alive())
            self.assertEqual(receipt.read_text(), 'preserve'); self.assertIsNone(server.token)
        finally:
            if thread.is_alive(): server.shutdown()
            server.server_close(); thread.join(timeout=3)

    def test_packaged_setup_protocol_eight_is_recognised_without_accepting_future_or_boolean_versions(self):
        package=self.root/'Packaged';connection=package/'Connection';connection.mkdir(parents=True)
        (connection/'release.json').write_bytes((self.root/'release.json').read_bytes())
        player=package/'Base/Drive424.app/Contents/MacOS/Drive424';player.parent.mkdir(parents=True);player.write_bytes(b'player')
        marker=package/'Base/content-api.json'
        for version,expected in [(1,0),(2,0),(3,0),(4,0),(5,0),(6,0),(7,0),(8,8),(9,0),(True,0)]:
            with self.subTest(version=version):
                marker.write_text(json.dumps(dict(carSetupApi=version,driverAppearanceApi=1,recordingSessionApi=2)))
                server=Connection(connection,data=self.root/'ProtocolData',port=0)
                try:self.assertEqual(server.car_setup_api,expected)
                finally:server.server_close()

    def test_http_launch_accepts_replay_permission_and_keeps_other_actions_strict(self):
        from pair_session import validate_replay
        import time
        access=dict(version=1,accountUid='driver',trackId='nordschleife',token='signed.permission',
                    serverTime=int(time.time()*1000),expiresAt=int(time.time()*1000)+60000,
                    indexUrl='https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex',
                    chunkUrl='https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk')
        server=Connection(self.root,data=self.root/'ReplayData',confirm=lambda *_:True,port=0)
        server.recording_replay_api=True
        def launch(handler,track,owner,appearance=None,pair=None,replay_access=None):
            if replay_access is not None:validate_replay(replay_access,owner,track)
            return {'state':'ready','runningTrack':None,'track':track}
        server.launch=MagicMock(side_effect=launch)
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        def call(path,body,token=None):
            client=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=3)
            headers={'Origin':'https://www.perrinn.com','Content-Type':'application/json'}
            if token:headers['Authorization']='Bearer '+token
            try:
                client.request('POST','/api/'+path,json.dumps(body),headers)
                response=client.getresponse();return response.status,json.loads(response.read())
            finally:client.close()
        try:
            token=call('approve',{})[1]['token']
            body=dict(action='launch',track='nordschleife',accountUid='driver',replayAccess=access)
            self.assertEqual(call('action',body,token)[0],200)
            self.assertEqual(server.launch.call_args.args[-1],access)
            self.assertEqual(call('action',dict(body,replayAccess=dict(access,accountUid='other')),token)[0],400)
            self.assertEqual(call('action',dict(body,unexpected=True),token)[0],400)
            self.assertEqual(call('action',dict(body,action='install'),token)[0],400)
            self.assertEqual(call('action',dict(body,action='stop'),token)[0],400)
            self.assertEqual(call('action',{k:v for k,v in body.items() if k!='replayAccess'},token)[0],200)
        finally:server.shutdown();server.server_close();thread.join(timeout=3)

    def test_installer_refuses_running_simulation_and_never_falls_back_to_killing(self):
        pair = {'platform':'macos','token':'a'*32,'releases':{'nordschleife':'a'*20,'silverstone':'b'*20},'launcherProtocol':2}
        with patch('installer_update.sys.platform','darwin'), patch('installer_update.listening',return_value=True), \
                patch('installer_update.request', side_effect=[pair, {'state':'ready'}, {'state':'running'}]) as request, \
                patch('installer_update.stop_legacy') as legacy:
            with self.assertRaisesRegex(RuntimeError,'Close the simulation'):
                installer_update.prepare_update(self.root)
            self.assertEqual(request.call_count,3); legacy.assert_not_called()

    def test_le_mans_is_checked_before_an_installer_can_replace_the_three_circuit_launcher(self):
        pair = {'platform':'macos','token':'a'*32,'releases':{'nordschleife':'a'*20,'silverstone':'b'*20,'le-mans':'c'*20},'launcherProtocol':2}
        for running in (False,True):
            replies=[pair, {'state':'ready'}, {'state':'ready'}, {'state':'running' if running else 'ready'}, {'updating':True}]
            with patch('installer_update.sys.platform','darwin'), patch('installer_update.listening',side_effect=[True,False]), \
                    patch('installer_update.request',side_effect=replies) as request, patch('installer_update.stop_legacy') as legacy:
                if running:
                    with self.assertRaisesRegex(RuntimeError,'Close the simulation'):installer_update.prepare_update(self.root)
                else:installer_update.prepare_update(self.root)
                self.assertEqual(request.call_args_list[3].args,('status',{'track':'le-mans'}))
                self.assertEqual(request.call_count,4 if running else 5)
                legacy.assert_not_called()

    def test_installer_retires_an_idle_approved_helper_then_clears_its_token(self):
        pair = {'platform':'macos','token':'a'*32,'releaseId':'a'*20,'launcherProtocol':2}
        with patch('installer_update.sys.platform','darwin'), patch('installer_update.listening',side_effect=[True,False]), \
                patch('installer_update.request', side_effect=[pair, {'state':'ready'}, {'updating':True}]) as request:
            installer_update.prepare_update(self.root)
            self.assertEqual(request.call_args_list[1].args,('status',{}))
            self.assertEqual(request.call_args_list[-1].args,('action',{'action':'prepare-update'}))
            self.assertIsNone(request.token)

    def test_mac_handoff_requires_no_approval_for_current_connections(self):
        pair = {'platform': 'macos', 'token': 'a' * 32, 'launcherProtocol': 2,
                'releases': {'nordschleife': 'a' * 20, 'silverstone': 'b' * 20, 'le-mans': 'c' * 20}}
        for supported in (False, True):
            replies = [{'updating': True}] if supported else [pair, {'updating': True}]
            expected = [('action', {'action': 'prepare-update'})]
            if not supported:
                expected.insert(0, ('approve', {}))
            with self.subTest(supported=supported), \
                    patch('installer_update.listening', side_effect=[True, False]), \
                    patch('installer_update.supports_mac_installer', return_value=supported), \
                    patch('installer_update.mac_handoff_token', return_value='a' * 43), \
                    patch('installer_update.request', side_effect=replies) as request:
                self.assertTrue(installer_update.prepare_update(self.root, mac_installer=True))
                self.assertEqual([call.args for call in request.call_args_list], expected)
                self.assertIsNone(request.token)

    def test_private_mac_credential_only_retires_an_idle_connection(self):
        def confirm(*_args):
            self.fail('The private installer handoff must not open a dialog')

        server = Connection(self.root, data=self.root / 'MacInstaller', confirm=confirm, port=0)
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        handoff, server.installer_secret = installer_update.publish_mac_handoff(server.store.root)
        thread.start()
        endpoint = f'http://127.0.0.1:{server.server_address[1]}/api/'
        try:
            self.assertEqual(handoff.stat().st_mode & 0o777, 0o600)
            self.assertEqual(handoff.parent.stat().st_mode & 0o777, 0o700)
            with patch('installer_update.ENDPOINT', endpoint):
                self.assertTrue(installer_update.supports_mac_installer())
                with self.assertRaises(RuntimeError):
                    installer_update.request('action', {'action': 'prepare-update'})
                installer_update.request.token = server.installer_secret
                with self.assertRaises(RuntimeError):
                    installer_update.request('status', {})
                with self.assertRaises(RuntimeError):
                    installer_update.request('action', {'action': 'launch'})
                self.assertFalse(server.closing.is_set())
                server.app = types.SimpleNamespace(poll=lambda: None)
                with self.assertRaisesRegex(RuntimeError, 'Close the simulation'):
                    installer_update.request('action', {'action': 'prepare-update'})
                self.assertFalse(server.closing.is_set())
                server.app = None
                self.assertEqual(installer_update.request('action', {'action': 'prepare-update'}), {'updating': True})
            thread.join(timeout=3)
            self.assertFalse(thread.is_alive())
        finally:
            installer_update.request.token = None
            if thread.is_alive():
                server.shutdown()
            server.server_close()
            thread.join(timeout=3)

    def test_mac_handoff_rejects_public_or_linked_credentials(self):
        data = self.root / 'Library/Application Support/PERRINN/Drive424'
        handoff, secret = installer_update.publish_mac_handoff(data)
        with patch('installer_update.Path.home', return_value=self.root):
            self.assertEqual(installer_update.mac_handoff_token(), secret)
            handoff.chmod(0o644)
            with self.assertRaisesRegex(RuntimeError, 'not private'):
                installer_update.mac_handoff_token()
            handoff.rename(handoff.with_name('other'))
            handoff.symlink_to('other')
            with self.assertRaises(OSError):
                installer_update.mac_handoff_token()

    def test_legacy_cleanup_rejects_unrecognised_registration_without_signalling_processes(self):
        with patch('installer_update.sys.platform','darwin'), patch('installer_update.Path.home',return_value=self.root), \
                patch('installer_update.os.kill') as kill:
            with self.assertRaises(OSError): installer_update.stop_legacy(self.root)
            kill.assert_not_called()

    def test_windows_command_parser_uses_native_quoting_and_always_frees_its_result(self):
        shell, kernel = MagicMock(), MagicMock()
        values = (ctypes.c_wchar_p * 4)('runtime', '-B', 'server', 'extra')
        def parse(_command, count):
            count._obj.value = argument_count
            return values
        shell.CommandLineToArgvW.side_effect = parse
        with patch('ctypes.WinDLL', side_effect=lambda name, **_: shell if name == 'shell32' else kernel, create=True):
            argument_count = 3
            self.assertEqual(installer_update.windows_arguments('"runtime" -B "server"'), ['runtime', '-B', 'server'])
            argument_count = 2
            self.assertEqual(installer_update.windows_arguments('runtime -B'), ['runtime', '-B'])
            argument_count = 4
            with self.assertRaisesRegex(RuntimeError, 'does not match'):
                installer_update.windows_arguments('runtime -B server extra')
            self.assertEqual(kernel.LocalFree.call_count, 3)
            shell.CommandLineToArgvW.return_value = None
            shell.CommandLineToArgvW.side_effect = None
            with self.assertRaisesRegex(RuntimeError, 'Cannot read'):
                installer_update.windows_arguments('runtime -B server')
            self.assertEqual(kernel.LocalFree.call_count, 3)
            for command in (None, '', 'x' * 8193, 'runtime\0 -B server'):
                with self.assertRaisesRegex(RuntimeError, 'Invalid'):
                    installer_update.windows_arguments(command)
            self.assertEqual(shell.CommandLineToArgvW.call_count, 4)

    @unittest.skipUnless(sys.platform == 'win32', 'Windows native parser acceptance')
    def test_windows_native_parser_accepts_equivalent_quotes_and_rejects_extra_arguments(self):
        runtime = r'C:\Users\Drive424\Runtime\pythonw.exe'
        server = r'C:\Users\Drive 424\Connection\serve.py'
        for command in (subprocess.list2cmdline([runtime, '-B', server]), f'"{runtime}" "-B" "{server}"'):
            self.assertEqual(installer_update.windows_arguments(command), [runtime, '-B', server])
        for command in (subprocess.list2cmdline([runtime, server]), f'"{runtime}" "{server}"'):
            self.assertEqual(installer_update.windows_arguments(command), [runtime, server])
        with self.assertRaises(RuntimeError):
            installer_update.windows_arguments(f'"{runtime}" -B "{server}" --extra')

    def windows_fixture(self):
        runtime = self.root / 'Runtime/pythonw.exe'
        server = self.root / 'Connection/serve.py'
        runtime.parent.mkdir(); server.parent.mkdir()
        runtime.write_text('fixed runtime'); server.write_text('fixed connection')
        process = {'ProcessId': 424, 'ExecutablePath': str(runtime),
                   'CommandLine': f'"{runtime}" -B "{server}"'}
        return runtime, server, process

    def test_original_windows_installer_command_retires_only_after_approved_idle_status(self):
        # The published f8e46cbd installer/desktop shortcut used [pythonw.exe, serve.py].
        # Startup/manual-link installers later added -B (5169dddf). Both own the same files.
        runtime, server, process = self.windows_fixture()
        arguments = [str(runtime), str(server)]
        process['CommandLine'] = subprocess.list2cmdline(arguments)
        shell, kernel = MagicMock(), MagicMock()
        values = (ctypes.c_wchar_p * len(arguments))(*arguments)
        def parse(_command, count):
            self.assertEqual(_command, process['CommandLine'])
            count._obj.value = len(arguments)
            return values
        def image(_handle, _flags, buffer, _length):
            buffer.value = str(runtime)
            return True
        shell.CommandLineToArgvW.side_effect = parse
        kernel.QueryFullProcessImageNameW.side_effect = image
        kernel.OpenProcess.return_value = 42
        kernel.WaitForSingleObject.return_value = 0
        pair = {'platform': 'windows', 'token': 'a' * 32, 'releaseId': 'b' * 20}
        for status in ('ready', 'running'):
            shell.reset_mock(); kernel.reset_mock()
            with self.subTest(status=status), patch('installer_update.sys.platform', 'win32'), \
                    patch.dict('installer_update.os.environ', {'SystemRoot': str(self.root)}), \
                    patch('installer_update.listening', side_effect=[True, False]), \
                    patch('installer_update.request', side_effect=[pair, {'state': status}]) as request, \
                    patch('installer_update.subprocess.run', return_value=types.SimpleNamespace(stdout=json.dumps(process))), \
                    patch('ctypes.WinDLL', side_effect=lambda name, **_: shell if name == 'shell32' else kernel, create=True):
                if status == 'ready':
                    installer_update.prepare_update(self.root)
                    kernel.TerminateProcess.assert_called_once_with(42, 0)
                    kernel.WaitForSingleObject.assert_called_once_with(42, 5000)
                    kernel.CloseHandle.assert_called_once_with(42)
                    kernel.LocalFree.assert_called_once()
                else:
                    with self.assertRaisesRegex(RuntimeError, 'Close the simulation'):
                        installer_update.prepare_update(self.root)
                    kernel.OpenProcess.assert_not_called()
                    kernel.TerminateProcess.assert_not_called()
                    shell.CommandLineToArgvW.assert_not_called()
                self.assertEqual([call.args for call in request.call_args_list], [('approve', {}), ('status', {})])
                self.assertIsNone(request.token)

    def test_windows_legacy_identity_compares_canonical_paths_and_arguments_instead_of_raw_text(self):
        runtime, server, process = self.windows_fixture()
        # A canonical alias models the short Windows paths observed in installer launches.
        alias = self.root / 'PERRIN~1'
        try:
            alias.symlink_to(self.root, target_is_directory=True)
        except OSError:
            self.skipTest('Creating a directory alias is unavailable')
        arguments = [str(alias / 'Runtime/pythonw.exe'), '-B', str(alias / 'Connection/serve.py')]
        process['CommandLine'] = subprocess.list2cmdline(arguments)
        self.assertNotEqual(process['CommandLine'], subprocess.list2cmdline([str(runtime.resolve()), '-B', str(server.resolve())]))
        with patch('installer_update.windows_arguments', return_value=arguments):
            self.assertTrue(installer_update.windows_process_matches(process, self.root))

    def test_windows_legacy_identity_rejects_other_executables_scripts_flags_relative_paths_and_invalid_pids(self):
        runtime, server, process = self.windows_fixture()
        other = self.root / 'other.exe'; other.write_text('unrelated executable')
        other_server = self.root / 'serve.py'; other_server.write_text('unrelated server')
        arguments = [str(runtime), '-B', str(server)]
        for changes, command in [({'ExecutablePath': str(other)}, arguments),
                                 ({}, [str(other), '-B', str(server)]),
                                 ({}, [str(other), str(server)]),
                                 ({}, [str(runtime), '-B', str(other_server)]),
                                 ({}, [str(runtime), str(other_server)]),
                                 ({}, [str(runtime), '-c', str(server)]),
                                 ({}, [str(runtime), '-c']),
                                 ({}, [str(runtime), str(server), '--extra']),
                                 ({}, [str(runtime), '-B', str(server), '--extra']),
                                 ({}, ['Runtime/pythonw.exe', '-B', str(server)]),
                                 ({}, ['Runtime/pythonw.exe', str(server)]),
                                 ({}, [str(runtime), '-B', 'Connection/serve.py']),
                                 ({}, [str(runtime), 'Connection/serve.py']),
                                 *[({'ProcessId': pid}, arguments) for pid in (True, 0, -1, '424', 2**32)],
                                 ({'ExecutablePath': None}, arguments)]:
            with self.subTest(changes=changes, arguments=command), patch('installer_update.windows_arguments', return_value=command):
                self.assertFalse(installer_update.windows_process_matches({**process, **changes}, self.root))

    def test_windows_legacy_shutdown_rechecks_the_open_process_image_before_termination(self):
        runtime, server, process = self.windows_fixture()
        kernel = MagicMock()
        kernel.OpenProcess.return_value = 42
        kernel.WaitForSingleObject.return_value = 0
        def image(_handle, _flags, buffer, _length):
            buffer.value = executable
            return True
        kernel.QueryFullProcessImageNameW.side_effect = image
        for executable in (str(runtime), str(self.root / 'unrelated.exe')):
            kernel.reset_mock()
            with patch('installer_update.sys.platform', 'win32'), \
                    patch.dict('installer_update.os.environ', {'SystemRoot': str(self.root)}), \
                    patch('installer_update.subprocess.run', return_value=types.SimpleNamespace(stdout=json.dumps(process))), \
                    patch('installer_update.windows_arguments', return_value=[str(runtime), '-B', str(server)]), \
                    patch('ctypes.WinDLL', return_value=kernel, create=True):
                if executable == str(runtime):
                    installer_update.stop_legacy(self.root)
                    kernel.TerminateProcess.assert_called_once_with(42, 0)
                    kernel.WaitForSingleObject.assert_called_once_with(42, 5000)
                else:
                    with self.assertRaisesRegex(RuntimeError, 'Cannot stop'):
                        installer_update.stop_legacy(self.root)
                    kernel.TerminateProcess.assert_not_called()
                kernel.CloseHandle.assert_called_once_with(42)

    def test_windows_legacy_mismatch_never_opens_or_terminates_a_process(self):
        runtime, server, process = self.windows_fixture()
        with patch('installer_update.sys.platform', 'win32'), \
                patch.dict('installer_update.os.environ', {'SystemRoot': str(self.root)}), \
                patch('installer_update.subprocess.run', return_value=types.SimpleNamespace(stdout=json.dumps(process))), \
                patch('installer_update.windows_arguments', return_value=[str(runtime), '-c', str(server)]), \
                patch('ctypes.WinDLL', create=True) as library:
            with self.assertRaisesRegex(RuntimeError, 'does not match'):
                installer_update.stop_legacy(self.root)
            library.assert_not_called()

    def test_mac_install_preserves_user_data_and_rolls_back_bundle_on_registration_failure(self):
        source = self.root / 'Candidate.app'; (source / 'Contents').mkdir(parents=True)
        (source / 'Contents/Info.plist').write_bytes(plistlib.dumps({'CFBundleIdentifier':mac_launcher.APP_ID}))
        target = self.root / 'Applications/PERRINN Drive 424.app'; (target / 'Contents').mkdir(parents=True)
        (target / 'Contents/Info.plist').write_bytes(plistlib.dumps({'CFBundleIdentifier':mac_launcher.APP_ID}))
        (target / 'old').write_text('old launcher')
        data = self.root / 'Library/Application Support/PERRINN/Drive424'; data.mkdir(parents=True)
        (data / 'installed.json').write_text('receipt')
        def run(arguments, **_options):
            if arguments[0] == mac_launcher.LSREGISTER: raise RuntimeError('register failed')
            return types.SimpleNamespace(stdout='button returned:Install',returncode=1)
        with patch('mac_launcher.Path.home',return_value=self.root), patch('mac_launcher.validate_bundle'), \
                patch('mac_launcher.run',side_effect=run), patch('mac_launcher.prepare_update'), \
                patch('mac_launcher.subprocess.run',side_effect=lambda args,**kwargs:types.SimpleNamespace(returncode=0 if args[0]=='/usr/bin/osascript' else 1,stdout='button returned:Install')), \
                patch('mac_launcher.shutil.disk_usage',return_value=types.SimpleNamespace(free=3*1024**3)):
            with self.assertRaisesRegex(RuntimeError,'register failed'):mac_launcher.install(source)
        self.assertEqual((target / 'old').read_text(),'old launcher')
        self.assertEqual((data / 'installed.json').read_text(),'receipt')


    def test_windows_directory_replacement_waits_only_for_bounded_sharing_locks(self):
        source = MagicMock()
        for code in (32, 33):
            error = OSError('directory still held'); error.winerror = code
            source.rename.reset_mock(); source.rename.side_effect = [error, error, None]
            with patch('install_windows.time.sleep') as sleep:
                install_windows.rename_when_released(source, 'backup')
                self.assertEqual(source.rename.call_count, 3)
                self.assertEqual(sleep.call_count, 2)
            source.rename.reset_mock(); source.rename.side_effect = error
            with patch('install_windows.time.sleep') as sleep:
                with self.assertRaises(OSError): install_windows.rename_when_released(source, 'backup')
                self.assertEqual(source.rename.call_count, 10)
                self.assertEqual(sleep.call_count, 9)
        source.rename.reset_mock(); source.rename.side_effect = PermissionError('access denied')
        with patch('install_windows.time.sleep') as sleep:
            with self.assertRaises(PermissionError): install_windows.rename_when_released(source, 'backup')
            self.assertEqual(source.rename.call_count, 1); sleep.assert_not_called()

    def test_windows_update_commits_only_after_startup_and_restores_previous_files_on_failure(self):
        for fail, automated in ((False,False),(True,False),(False,True),(True,True),('locked',False),('locked',True)):
            with self.subTest(fail=fail,automated=automated), tempfile.TemporaryDirectory() as folder:
                home=Path(folder);source=home/'Source';source.mkdir()
                files={}
                for name,content in {'Base/new':'new base','Runtime/pythonw.exe':'new runtime',
                                     'Connection/launcher-id.txt':'c'*64+'\n'}.items():
                    path=source/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text(content)
                    files[name]={'size':path.stat().st_size,'sha256':hashlib.sha256(path.read_bytes()).hexdigest()}
                (source/'setup-files.json').write_text(json.dumps(files))
                local=home/'Local';root=local/'PERRINN/Drive424'
                for name in ('Base','Runtime','Connection'):
                    (root/name).mkdir(parents=True);(root/name/'old').write_text('old '+name)
                (root/'Runtime/pythonw.exe').write_text('old runtime')
                (root/'Connection/start_connection.py').write_text('old startup')
                (root/'installed.json').write_text('existing circuit receipt')
                process=types.SimpleNamespace(poll=lambda:None,terminate=lambda:None,wait=lambda **_:None)
                rename = Path.rename; locked = []
                def release_directory(path, target):
                    if path == root/'Connection' and '-before-setup-' in target.name and (fail == 'locked' or len(locked) < 2):
                        locked.append(path); error = OSError('old directory still held'); error.winerror = 32; raise error
                    return rename(path, target)
                with patch('install_windows.__file__',str(source/'Install.py')), patch('install_windows.sys.platform','win32'), \
                        patch.dict('install_windows.os.environ',{'LOCALAPPDATA':str(local),'SystemRoot':str(home)}), \
                        patch('install_windows.socket.SO_EXCLUSIVEADDRUSE',1,create=True),patch('install_windows.socket.socket'), \
                        patch('install_windows.prepare_update') as prepare,patch('install_windows.register_start_link'), \
                        patch('install_windows.subprocess.run'),patch('install_windows.subprocess.Popen',return_value=process) as launch, \
                        patch('install_windows.listening',return_value=False), \
                        patch('install_windows.subprocess.DETACHED_PROCESS',8,create=True), \
                        patch('install_windows.subprocess.CREATE_NEW_PROCESS_GROUP',512,create=True), \
                        patch('install_windows.os.chdir') as chdir, patch('install_windows.time.sleep'), \
                        patch('install_windows.Path.rename', new=release_directory), \
                        patch('install_windows.wait_ready',side_effect=RuntimeError('startup failed') if fail is True else None):
                    if fail == 'locked':
                        with self.assertRaisesRegex(OSError,'old directory still held'):install_windows.install(show_completion=False,automated=automated)
                    elif fail:
                        with self.assertRaisesRegex(RuntimeError,'startup failed'):install_windows.install(show_completion=False,automated=automated)
                    else:install_windows.install(show_completion=False,automated=automated)
                chdir.assert_called_once_with(root)
                self.assertEqual(len(locked), 10 if fail == 'locked' else 2)
                self.assertEqual(launch.call_args.kwargs['cwd'], root)
                if automated:prepare.assert_not_called()
                else:prepare.assert_called_once_with(root)
                self.assertEqual(launch.call_count,2 if fail is True else 1)
                self.assertEqual(launch.call_args.args[0][:2],[str(root/'Runtime/pythonw.exe'),'-B'])
                self.assertEqual((root/'installed.json').read_text(),'existing circuit receipt')
                if fail:
                    for name in ('Base','Runtime','Connection'):self.assertEqual((root/name/'old').read_text(),'old '+name)
                    self.assertFalse((root/'Base/new').exists())
                else:self.assertEqual((root/'Base/new').read_text(),'new base')
                self.assertFalse(list(root.glob('.setup-*')));self.assertFalse(list(root.glob('*-before-setup-*')))

    def test_startup_verification_waits_for_exact_package_and_has_ten_probe_ceiling(self):
        response=types.SimpleNamespace(status=204,headers={'X-Drive424-Version':'a'*64},__enter__=lambda self:self,__exit__=lambda *args:None)
        from unittest.mock import MagicMock
        opened=MagicMock();opened.__enter__.return_value=response
        opener=types.SimpleNamespace(open=MagicMock(return_value=opened))
        with patch('installer_update.build_opener',return_value=opener),patch('installer_update.time.sleep'):
            installer_update.wait_ready('a'*64);self.assertEqual(opener.open.call_count,1)
            with self.assertRaisesRegex(RuntimeError,'previous launcher'):installer_update.wait_ready('b'*64)
            self.assertEqual(opener.open.call_count,11)
            with self.assertRaisesRegex(RuntimeError,'Invalid installed'):installer_update.wait_ready('bad')
            self.assertEqual(opener.open.call_count,11)


class SignedTransferTests(unittest.TestCase):
    def setUp(self):
        from launcher_update import LauncherUpdate
        self.temp = tempfile.TemporaryDirectory(prefix='drive424-signed-update-')
        self.root = Path(self.temp.name)
        self.connection = self.root/'Connection'; self.connection.mkdir()
        with patch('launcher_update.sys.platform', 'win32'):
            self.updater = LauncherUpdate(self.connection)
        self.key = {'modulus':base64.b64encode(bytes([128])+bytes(383)).decode(),'exponent':'AQAB'}
        self.updater.key = self.key
        self.updater.sequence = 1
        self.data = b'MZ-signed-fixture'
        self.body = {'action':'begin','size':len(self.data),'sha256':hashlib.sha256(self.data).hexdigest(),
                     'launcherId':'c'*64,'sequence':2,'signature':'A'*512}

    def tearDown(self):self.temp.cleanup()

    def test_signature_verifier_uses_fixed_command_and_pinned_key_and_fails_closed(self):
        import update_signature
        payload=update_signature.message(len(self.data),self.body['sha256'],'c'*64,2)
        with patch('update_signature.sys.platform','win32'), \
                patch.dict('update_signature.os.environ',{'SystemRoot':str(self.root)}), \
                patch('update_signature.subprocess.run') as run:
            update_signature.verify(self.key,payload,self.body['signature'])
            self.assertIn(self.key['modulus'],run.call_args.kwargs['env']['DRIVE424_UPDATE_KEY'])
            self.assertNotIn(self.key['modulus'],run.call_args.args[0][-1])
            self.assertEqual(run.call_args.kwargs['env']['DRIVE424_UPDATE_HASH'],base64.b64encode(hashlib.sha256(payload).digest()).decode())
            self.assertTrue(run.call_args.kwargs['check']);self.assertEqual(run.call_args.kwargs['timeout'],15)
            run.side_effect=subprocess.CalledProcessError(1,'powershell')
            with self.assertRaises(subprocess.CalledProcessError):update_signature.verify(self.key,payload,self.body['signature'])
        with patch('update_signature.sys.platform','linux'), patch('update_signature.subprocess.run') as run:
            with self.assertRaises(ValueError):update_signature.verify(self.key,payload,self.body['signature'])
            run.assert_not_called()

    def test_old_sequences_malformed_signatures_and_browser_supplied_keys_are_rejected(self):
        from update_signature import public_key
        for body in ({**self.body,'sequence':1},{**self.body,'sequence':0},{**self.body,'sequence':True},
                     {**self.body,'launcherId':'bad'},{**self.body,'signature':'A'*511},
                     {**self.body,'key':self.key}):
            with self.assertRaises(ValueError):self.updater.begin(body)
        for key in ({}, {**self.key,'exponent':'Aw=='},{**self.key,'modulus':'bad'},{**self.key,'private':'no'}):
            with self.assertRaises(ValueError):public_key(key)

    def test_bootstrap_without_a_pinned_key_cannot_offer_native_updates(self):
        from launcher_update import LauncherUpdate
        updater = LauncherUpdate(self.connection)
        self.assertFalse(updater.available)
        with self.assertRaises(ValueError):updater.begin(self.body)

    def test_transfer_is_sequential_bounded_and_expires_without_executing(self):
        from launcher_update import MAX_BYTES, CHUNK
        for body in ({**self.body,'size':MAX_BYTES+1},{**self.body,'size':True},
                     {**self.body,'sha256':'bad'},{**self.body,'path':'other.exe'}):
            with self.assertRaises(ValueError):self.updater.begin(body)
        self.updater.begin(self.body)
        with self.assertRaises(ValueError):self.updater.receive(1,self.data)
        with self.assertRaises(ValueError):self.updater.receive(0,b'x'*(CHUNK+1))
        self.updater.receive(0,self.data[:2])
        with self.assertRaises(ValueError):self.updater.receive(0,self.data)
        with patch('launcher_update.verify') as verify, patch('launcher_update.subprocess.Popen') as execute:
            with self.assertRaises(ValueError):self.updater.install()
            self.updater.deadline = 0
            with self.assertRaises(ValueError):self.updater.receive(2,self.data[2:])
            verify.assert_not_called();execute.assert_not_called()
        self.assertFalse(self.updater.path.exists())

    def test_hash_and_release_signature_verification_both_precede_the_fixed_installer_command(self):
        self.updater.begin(self.body);self.updater.receive(0,self.data)
        with patch('launcher_update.verify',side_effect=subprocess.CalledProcessError(1,'verify')), \
                patch('launcher_update.subprocess.Popen') as execute:
            with self.assertRaises(subprocess.CalledProcessError):self.updater.install()
            execute.assert_not_called()
        with patch('launcher_update.verify') as verify, patch('launcher_update.subprocess.Popen') as execute, \
                patch('launcher_update.subprocess.DETACHED_PROCESS',8,create=True), \
                patch('launcher_update.subprocess.CREATE_NEW_PROCESS_GROUP',512,create=True):
            self.assertEqual(self.updater.install(),{'updating':True})
            from update_signature import message
            verify.assert_called_once_with(self.key,message(len(self.data),self.body['sha256'],'c'*64,2),self.body['signature'])
            self.assertEqual(execute.call_args.args[0],[str(self.updater.path),'/S','/AUTOMATED'])
            self.assertEqual(execute.call_args.kwargs['cwd'], self.updater.folder)
            self.assertFalse(execute.call_args.kwargs.get('shell',False))
        self.assertIsNone(self.updater.expected)
        self.updater.begin(self.body);self.updater.receive(0,b'X'*len(self.data))
        with patch('launcher_update.verify') as verify,patch('launcher_update.subprocess.Popen') as execute:
            with self.assertRaises(ValueError):self.updater.install()
            verify.assert_not_called();execute.assert_not_called()

    def test_cancel_preserves_owned_circuit_content_and_next_attempt_replaces_partial_setup(self):
        cache=self.root/'Objects';cache.mkdir();(cache/'car').write_bytes(b'keep')
        self.updater.begin(self.body);self.updater.receive(0,self.data[:2])
        self.updater.begin(self.body);self.assertEqual(self.updater.path.read_bytes(),b'')
        self.updater.cancel();self.assertFalse(self.updater.path.exists())
        self.assertEqual((cache/'car').read_bytes(),b'keep')

    def test_reconnection_is_not_blocked_by_the_completed_installer_still_executing(self):
        self.updater.begin(self.body);self.updater.receive(0,self.data)
        with patch('launcher_update.Path.unlink',side_effect=PermissionError('setup is still executing')):
            self.updater.cancel()
            self.assertIsNone(self.updater.expected)
            with self.assertRaises(FileExistsError):self.updater.begin(self.body)
        self.assertEqual(self.updater.path.read_bytes(),self.data)
        self.updater.cancel();self.assertFalse(self.updater.path.exists())

    def test_remembered_browser_can_stage_updates_but_must_pass_signature_checks(self):
        from browser_approval import fingerprint

        config={'bucket':'perrinn-d5fc1.appspot.com','prefix':'fixture','id':'a'*20,
                'track':'nordschleife','platform':'macos','version':1,
                'files':{'v1/catalog.json':{'size':2,'sha256':hashlib.sha256(b'{}').hexdigest()}}}
        (self.connection/'release.json').write_text(json.dumps(config))
        confirm = MagicMock(return_value=False)
        server=Connection(self.connection,data=self.root/'Data',confirm=confirm,port=0)
        server.platform='windows';server.updater=self.updater
        key = 'a' * 64
        server.browser_approval.remember(fingerprint('https://www.perrinn.com', key))
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        def call(path,body,token=None,origin='https://www.perrinn.com',binary=False):
            connection=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=3)
            headers={'Origin':origin,'Content-Type':'application/octet-stream' if binary else 'application/json'}
            if token:headers['Authorization']='Bearer '+token
            try:
                connection.request('POST','/api/'+path,body if binary else json.dumps(body),headers)
                response=connection.getresponse();raw=response.read()
                return response.status,json.loads(raw)
            finally:connection.close()
        try:
            self.assertEqual(call('launcher',self.body)[0],401)
            token=call('approve',{'browserKey':key})[1]['token']
            confirm.assert_not_called()
            self.assertEqual(call('launcher',self.body,token,origin='https://attacker.example')[0],403)
            self.assertEqual(call('launcher',self.body,token,origin='https://perrinn.com')[0],401)
            server.app=types.SimpleNamespace(poll=lambda:None)
            self.assertEqual(call('launcher',self.body,token)[0],400)
            server.app=None
            self.assertEqual(call('launcher',self.body,token),(200,{'received':0}))
            self.assertEqual(call('action',{'action':'launch'},token)[0],400)
            self.assertEqual(call('launcher-content?offset=0',self.data,token,binary=True),(200,{'received':len(self.data)}))
            with patch('launcher_update.verify',side_effect=subprocess.CalledProcessError(1,'verify')), \
                    patch('launcher_update.subprocess.Popen') as execute:
                self.assertEqual(call('launcher',{'action':'install'},token)[0],502)
                execute.assert_not_called()
            self.assertEqual(call('launcher',{'action':'cancel'},token),(200,{'cancelled':True}))
            self.assertFalse(self.updater.path.exists())
        finally:server.shutdown();server.server_close();thread.join(timeout=3)


if __name__ == '__main__':
    unittest.main()
