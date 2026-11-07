import hashlib
import http.client
import json
from pathlib import Path
import plistlib
import tempfile
import threading
import types
import unittest
from unittest.mock import patch

import installer_update
import launcher_version
import mac_launcher
import install_windows
from serve import Connection


class LauncherUpdateTests(unittest.TestCase):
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

    def test_installer_refuses_running_simulation_and_never_falls_back_to_killing(self):
        pair = {'platform':'macos','token':'a'*32,'releases':{'nordschleife':'a'*20,'silverstone':'b'*20},'launcherProtocol':2}
        with patch('installer_update.sys.platform','darwin'), patch('installer_update.listening',return_value=True), \
                patch('installer_update.request', side_effect=[pair, {'state':'ready'}, {'state':'running'}]) as request, \
                patch('installer_update.stop_legacy') as legacy:
            with self.assertRaisesRegex(RuntimeError,'Close the simulation'):
                installer_update.prepare_update(self.root)
            self.assertEqual(request.call_count,3); legacy.assert_not_called()

    def test_installer_retires_an_idle_approved_helper_then_clears_its_token(self):
        pair = {'platform':'macos','token':'a'*32,'releaseId':'a'*20,'launcherProtocol':2}
        with patch('installer_update.sys.platform','darwin'), patch('installer_update.listening',side_effect=[True,False]), \
                patch('installer_update.request', side_effect=[pair, {'state':'ready'}, {'updating':True}]) as request:
            installer_update.prepare_update(self.root)
            self.assertEqual(request.call_args_list[1].args,('status',{}))
            self.assertEqual(request.call_args_list[-1].args,('action',{'action':'prepare-update'}))
            self.assertIsNone(request.token)

    def test_legacy_cleanup_rejects_unrecognised_registration_without_signalling_processes(self):
        with patch('installer_update.sys.platform','darwin'), patch('installer_update.Path.home',return_value=self.root), \
                patch('installer_update.os.kill') as kill:
            with self.assertRaises(OSError): installer_update.stop_legacy(self.root)
            kill.assert_not_called()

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


    def test_windows_update_commits_only_after_startup_and_restores_previous_files_on_failure(self):
        for fail in (False, True):
            with self.subTest(fail=fail), tempfile.TemporaryDirectory() as folder:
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
                (root/'installed.json').write_text('existing circuit receipt')
                process=types.SimpleNamespace(poll=lambda:None,terminate=lambda:None,wait=lambda **_:None)
                with patch('install_windows.__file__',str(source/'Install.py')), patch('install_windows.sys.platform','win32'), \
                        patch.dict('install_windows.os.environ',{'LOCALAPPDATA':str(local),'SystemRoot':str(home)}), \
                        patch('install_windows.socket.SO_EXCLUSIVEADDRUSE',1,create=True),patch('install_windows.socket.socket'), \
                        patch('install_windows.prepare_update') as prepare,patch('install_windows.register_start_link'), \
                        patch('install_windows.subprocess.run'),patch('install_windows.subprocess.Popen',return_value=process), \
                        patch('install_windows.subprocess.DETACHED_PROCESS',8,create=True), \
                        patch('install_windows.subprocess.CREATE_NEW_PROCESS_GROUP',512,create=True), \
                        patch('install_windows.wait_ready',side_effect=RuntimeError('startup failed') if fail else None):
                    if fail:
                        with self.assertRaisesRegex(RuntimeError,'startup failed'):install_windows.install(show_completion=False)
                    else:install_windows.install(show_completion=False)
                prepare.assert_called_once_with(root)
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


if __name__ == '__main__':
    unittest.main()
