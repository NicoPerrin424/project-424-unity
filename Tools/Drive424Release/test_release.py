import hashlib
import http.client
import json
import copy
import os
from pathlib import Path
import tempfile
import threading
import unittest
from unittest.mock import patch
from release_store import ReleaseStore, CHUNK
from serve import Connection


class CircuitTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory(prefix='drive424-release-test-')
        self.root=Path(self.temp.name)
        self.bytes=b'circuit'*(CHUNK//7+1)
        self.config={'bucket':'perrinn-d5fc1.appspot.com','prefix':'drive-424/releases/nordschleife/'+'a'*20+'/StandaloneOSX',
            'id':'a'*20,'track':'nordschleife','platform':'macos','version':1,
            'files':{'v1/catalog.json':{'size':2,'sha256':hashlib.sha256(b'{}').hexdigest()},
            'v1/circuit.bundle':{'size':len(self.bytes),'sha256':hashlib.sha256(self.bytes).hexdigest()}}}
        (self.root/'release.json').write_text(json.dumps(self.config))
        self.store=ReleaseStore(self.root/'release.json',self.root/'Data')
    def tearDown(self):self.temp.cleanup()

    def test_partial_wrong_hash_and_bad_offsets_cannot_install(self):
        self.store.receive(0,0,b'{}')
        self.store.receive(1,0,self.bytes[:CHUNK])
        self.assertEqual(self.store.status()['state'],'not-installed')
        with self.assertRaises(ValueError):self.store.install()
        with self.assertRaises(ValueError):self.store.receive(1,CHUNK-1,b'x')
        with self.assertRaises(ValueError):self.store.receive(1,CHUNK,b'x'*(len(self.bytes)-CHUNK))
        self.assertFalse(self.store.path(1).exists())

    def test_verified_chunks_install_atomically_and_corruption_blocks_ready(self):
        self.store.receive(0,0,b'{}')
        self.store.receive(1,0,self.bytes[:CHUNK]);self.store.receive(1,CHUNK,self.bytes[CHUNK:])
        self.assertEqual(self.store.install()['state'],'ready')
        self.store.path(1).write_bytes(b'x'*len(self.bytes))
        self.assertEqual(self.store.status()['state'],'update-required')
        self.assertEqual(json.loads(self.store.receipt.read_text())['id'],self.config['id'])

    def test_paths_platform_and_total_budget_are_pinned(self):
        for patch_value in [{'track':'silverstone'},{'files':{'../bad':{'size':1,'sha256':'a'*64}}},{'files':{'v1/big.bundle':{'size':2*1024**3+1,'sha256':'a'*64}}}]:
            (self.root/'release.json').write_text(json.dumps(dict(self.config,**patch_value)))
            with self.assertRaises(ValueError):ReleaseStore(self.root/'release.json',self.root/'Other')

    def test_live_defaults_do_not_wait_for_the_save_mailbox_and_require_full_owner_permission(self):
        from unittest.mock import Mock
        from setup_defaults import NUMBERS
        from setup_mailbox import SetupMailbox
        server=Connection(self.root,data=self.root/'DefaultsApi',confirm=lambda *_:True,port=0)
        server.token='synthetic';server.origin='http://localhost:4200';server.expires=10**20;server.car_setup_api=8
        player=Mock();player.poll.return_value=None;server.app=player
        server.setup_mailbox=SetupMailbox(server.store.root,'alice')
        value=dict(schemaVersion=1,modelRevision=1,revision='a'*64,colourId='white',values=[d['value'] for d in NUMBERS],overrideIds=[])
        body={'accountUid':'alice','defaults':value}
        self.assertGreater(len(json.dumps(body)),512)
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        def call(data,token='synthetic',origin='http://localhost:4200'):
            client=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=3)
            try:
                client.request('POST','/api/setup-defaults',json.dumps(data),{'Origin':origin,'Authorization':'Bearer '+token,'Content-Type':'application/json'})
                response=client.getresponse();response.read();return response.status
            finally:client.close()
        try:
            server.setup_lock.acquire()
            self.assertEqual(call(body),200,'a pending save wait cannot block a defaults update')
            self.assertEqual(call(body,token='read-only'),401)
            self.assertEqual(call(body,origin='https://other.example'),403)
            self.assertEqual(call(dict(body,accountUid='bob')),400)
            player.poll.return_value=0;self.assertEqual(call(body),400)
        finally:
            server.setup_lock.release();server.shutdown();server.server_close();thread.join(timeout=3)

    def test_game_radio_requires_origin_account_approval_and_the_owned_running_player(self):
        import socket,time
        from game_radio import GameRadio
        from local_clock import milliseconds
        server=Connection(self.root,data=self.root/'RadioData',confirm=lambda *_:True,port=0)
        server.game_radio_api=True
        class Player:
            ended=False
            def poll(self):return 0 if self.ended else None
        player=Player();server.app=player;server.game_radio=GameRadio('alice')
        sender=socket.socket(socket.AF_INET,socket.SOCK_DGRAM)
        sender.sendto(GameRadio.PACKET.pack(b'D4R2',server.game_radio.key,1,0,milliseconds()),('127.0.0.1',server.game_radio.port))
        deadline=time.monotonic()+1
        while server.game_radio.sequence<1 and time.monotonic()<deadline:time.sleep(.002)
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        def call(path,body,token=None,origin='http://localhost:4200'):
            connection=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=3)
            try:
                headers={'Origin':origin,'Content-Type':'application/json'}
                if token:headers['Authorization']='Bearer '+token
                connection.request('POST','/api/'+path,json.dumps(body),headers)
                response=connection.getresponse();return response.status,json.loads(response.read())
            finally:connection.close()
        try:
            self.assertEqual(call('radio',{'op':'enable','accountUid':'alice'})[0],401)
            self.assertEqual(call('radio',{'op':'enable','accountUid':'alice'},origin='https://attacker.example')[0],403)
            status,pair=call('approve',{});self.assertEqual(status,200);token=pair['token']
            self.assertEqual(pair['gameRadioProtocol'],2)
            self.assertEqual(call('radio',{'op':'enable','accountUid':'bob'},token)[0],400)
            self.assertEqual(call('radio',{'op':'enable','accountUid':'alice','extra':True},token)[0],400)
            status,enabled=call('radio',{'op':'enable','accountUid':'alice'},token);self.assertEqual(status,200)
            session=enabled['session']
            self.assertEqual(call('radio-wait',{'op':'wait','accountUid':'alice','session':session},'wrong-token')[0],401)
            self.assertEqual(call('radio',{'op':'disable','accountUid':'bob','session':session},token)[0],400)
            self.assertTrue(server.game_radio.armed)
            self.assertEqual(call('radio',{'op':'disable','accountUid':'alice','session':session},token)[0],200)
            self.assertFalse(server.game_radio.armed)
            player.ended=True
            self.assertEqual(call('radio',{'op':'enable','accountUid':'alice'},token)[0],400)
        finally:
            sender.close();server.shutdown();server.server_close();thread.join(timeout=3)

    def test_paired_api_denies_untrusted_origins_credentials_and_unknown_actions(self):
        server=Connection(self.root,data=self.root/'ApiData',confirm=lambda *_:True,port=0)
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        def call(path,body=b'{}',token=None,origin='http://localhost:4200',kind='application/json'):
            connection=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=5)
            try:
                headers={'Origin':origin,'Content-Type':kind}
                if token:headers['Authorization']='Bearer '+token
                connection.request('POST','/api/'+path,body,headers)
                response=connection.getresponse();raw=response.read()
                return response.status,json.loads(raw)
            finally:connection.close()
        try:
            self.assertEqual(call('approve',origin='https://attacker.example')[0],403)
            self.assertEqual(call('status')[0],401)
            status,pair=call('approve');self.assertEqual(status,200);token=pair['token']
            self.assertEqual(pair['pairAppearanceProtocol'],0)
            self.assertNotIn('pairTimingCaptureProtocol',pair)
            self.assertNotIn('liveTimingCaptureProtocol',pair)
            server.pair_appearance_api=True
            status,updated=call('approve');self.assertEqual(status,200);token=updated['token']
            self.assertEqual(updated['pairAppearanceProtocol'],1)
            self.assertEqual(call('status',token=token)[0],200)
            self.assertEqual(call('status',token=token,origin='https://www.perrinn.com')[0],401)
            self.assertEqual(call('content?file=0&offset=0',b'{}',token,kind='application/octet-stream')[0],200)
            self.assertEqual(call('action',b'{"action":"execute"}',token)[0],400)
            self.assertEqual(call('action',b'{"action":"launch"}',token)[1]['state'],'not-installed')
            server.expires=0;self.assertEqual(call('status',token=token)[0],401)
        finally:server.shutdown();server.server_close();thread.join(timeout=3)

    def test_remembered_browser_reconnects_until_expiry_or_revocation(self):
        from browser_approval import ORIGINS
        for platform in ('windows', 'macos'):
            for origin in sorted(ORIGINS):
                with self.subTest(platform=platform, origin=origin):
                    self.store.root.joinpath('browser-approval').unlink(missing_ok=True)
                    self.check_remembered_browser(platform, origin)

    def check_remembered_browser(self, platform, origin):
        from browser_approval import LIFETIME
        from contextlib import contextmanager

        key = {'browserKey': 'a' * 64}
        prompts = []
        decisions = iter(['remembered', False, True, False, 'remembered', False])

        def confirm(_handler, requested_origin, remember=False):
            prompts.append((requested_origin, remember))
            return next(decisions)

        @contextmanager
        def run():
            server = Connection(self.root, data=self.store.root, confirm=confirm, port=0)
            server.platform = platform
            thread = threading.Thread(target=server.serve_forever, daemon=True)
            thread.start()

            def call(path, body=None, token=None, site=origin):
                connection = http.client.HTTPConnection('127.0.0.1', server.server_address[1], timeout=5)
                try:
                    headers = {'Origin': site, 'Content-Type': 'application/json'}
                    if token:
                        headers['Authorization'] = 'Bearer ' + token
                    method = 'OPTIONS' if body is None else 'POST'
                    connection.request(method, '/api/' + path, json.dumps(body) if body is not None else None, headers)
                    response = connection.getresponse()
                    return response.status, response.headers if body is None else json.loads(response.read())
                finally:
                    connection.close()

            try:
                yield server, call
            finally:
                server.shutdown()
                server.server_close()
                thread.join(timeout=3)

        with run() as (server, call):
            self.assertEqual(call('approve')[1]['X-Drive424-Remember-Browser'], '1')
            self.assertEqual(call('approve', key, site='http://localhost:4201')[0], 403)
            self.assertEqual(call('approve', {'browserKey': 'invalid'})[0], 400)
            status, initial = call('approve', key)
            self.assertEqual(status, 200)
            self.assertNotIn(key['browserKey'], server.browser_approval.path.read_text())

        with run() as (server, call):
            status, resumed = call('approve', key)
            self.assertEqual(status, 200)
            self.assertNotEqual(resumed['token'], initial['token'])
            self.assertEqual(prompts, [(origin, True)])
            token = resumed['token']
            saved = server.browser_approval.path.read_bytes()
            self.assertEqual(call('approve', key)[0], 200)
            self.assertEqual(server.browser_approval.path.read_bytes(), saved)
            self.assertEqual(call('status', {}, token)[0], 401)
            status, fresh = call('approve', key)
            self.assertEqual(status, 200)
            token = fresh['token']
            self.assertEqual(call('status', {}, token)[0], 200)
            self.assertEqual(call('action', {'action': 'prepare-update'}, token)[0], 403)
            self.assertEqual(call('approve', key, site='https://www.perrinn.com' if origin != 'https://www.perrinn.com' else 'https://perrinn.com')[0], 403)
            self.assertEqual(call('approve', {})[0], 200)
            self.assertEqual(prompts[-1], (origin, False))
            with patch.object(server.browser_approval, 'clock', (server.browser_approval.clock[0], lambda: int(saved.split()[3]))):
                self.assertEqual(call('approve', key)[0], 403)

        with run() as (server, call):
            new_key = {'browserKey': 'b' * 64}
            status, approval = call('approve', new_key)
            self.assertEqual(status, 200)
            server.browser_approval.forget()
            self.assertEqual(call('status', {}, approval['token'])[0], 401)
            self.assertEqual(call('approve', new_key)[0], 403)


class SettingsMigrationTests(unittest.TestCase):
    setUp = CircuitTests.setUp
    tearDown = CircuitTests.tearDown
    def updated(self, value=0.06, settings_version=1, release_id='b'*20):
        config=copy.deepcopy(self.config)
        config.update(schemaVersion=2,contentApi=2,settingsFile='car/car-settings.json',id=release_id,version=settings_version+1)
        for path,file in config['files'].items():file['object']=self.config['prefix']+'/'+path
        raw=(json.dumps({'schemaVersion':1,'carId':'424','settingsVersion':settings_version,'reverseGearLimiter':value},sort_keys=True)+'\n').encode()
        sha=hashlib.sha256(raw).hexdigest()
        config['files']['car/car-settings.json']={'size':len(raw),'sha256':sha,'object':'drive-424/releases/car-424-settings/'+sha+'/data/car-settings.json'}
        target=self.root/('release-'+release_id+'.json');target.write_text(json.dumps(config))
        return target,raw

    def test_split_owners_reuse_unchanged_bytes_and_reject_unapproved_locations(self):
        config,raw=self.updated()
        item=json.loads(config.read_text())
        owners=['car-424-geometry','car-424-textures','nordschleife-geometry','nordschleife-textures','session-424-nordschleife']
        for owner in owners:
            item['files']['v1/circuit.bundle']['object']='drive-424/releases/'+owner+'/'+'d'*64+'/StandaloneOSX/v1/circuit.bundle'
            config.write_text(json.dumps(item))
            store=ReleaseStore(config,self.root/'Split')
            for index,data in [(0,b'{}'),(2,raw)]:store.receive(index,0,data)
            store.receive(1,0,self.bytes[:CHUNK]);store.receive(1,CHUNK,self.bytes[CHUNK:]);store.install()
            self.assertEqual(store.status()['missingFiles'],[])
        valid=item['files']['v1/circuit.bundle']['object']
        for value in [valid.replace('session-424-nordschleife','lemans'),valid.replace('circuit.bundle','other.bundle'),valid.replace('/v1/','/../'),valid.replace('StandaloneOSX','data')]:
            item['files']['v1/circuit.bundle']['object']=value;config.write_text(json.dumps(item))
            with self.assertRaises(ValueError):ReleaseStore(config,self.root/'Rejected')

    def legacy_install(self):
        self.store.receive(0,0,b'{}');self.store.receive(1,0,self.bytes[:CHUNK]);self.store.receive(1,CHUNK,self.bytes[CHUNK:]);self.store.install()
        return self.store.receipt.read_bytes()

    def test_migration_reuses_verified_legacy_bytes_and_preserves_receipt(self):
        original=self.legacy_install();config,raw=self.updated();updated=ReleaseStore(config,self.root/'Data')
        with patch.object(updated,'hash',wraps=updated.hash) as checked:
            self.assertEqual(updated.status()['missingFiles'],[2]);self.assertEqual(checked.call_count,2)
        self.assertEqual(updated.receipt.read_bytes(),original)
        self.assertTrue(os.path.samefile(self.store.path(1),updated.path(1)))
        updated.receive(2,0,raw);self.assertEqual(updated.install()['state'],'ready')
        self.assertEqual((updated.root/'installed-v1.backup.json').read_bytes(),original)
        self.assertEqual(updated.read_receipt()['schemaVersion'],2)
        config2,raw2=self.updated(0.07,2,'c'*20);second=ReleaseStore(config2,self.root/'Data')
        state=second.status();self.assertEqual(state['missingFiles'],[2]);self.assertEqual(state['remainingBytes'],len(raw2))
        self.assertEqual(state['state'],'update-required')
        second.receive(2,0,raw2);self.assertEqual(second.install()['state'],'ready')
        self.assertTrue(os.path.samefile(second.path(1),updated.path(1)))
        self.assertEqual(second.settings()['reverseGearLimiter'],0.07)

    def test_invalid_or_interrupted_settings_never_advance_the_old_receipt(self):
        original=self.legacy_install();config,raw=self.updated(2.0);updated=ReleaseStore(config,self.root/'Data')
        self.assertEqual(updated.status()['missingFiles'],[2])
        updated.receive(2,0,raw[:10]);self.assertEqual(updated.receipt.read_bytes(),original)
        with self.assertRaises(ValueError):updated.install()
        updated.receive(2,10,raw[10:])
        with self.assertRaises(ValueError):updated.install()
        self.assertEqual(updated.receipt.read_bytes(),original)

    def test_settings_schema_unknown_duplicate_nonfinite_and_wrong_car_fail_closed(self):
        for raw in [b'{"schemaVersion":1,"carId":"other","settingsVersion":1,"reverseGearLimiter":0.06}',
            b'{"schemaVersion":1,"carId":"424","settingsVersion":1,"reverseGearLimiter":NaN}',
            b'{"schemaVersion":1,"carId":"424","settingsVersion":1,"reverseGearLimiter":0.06,"unknown":1}',
            b'{"schemaVersion":1,"carId":"424","settingsVersion":1,"settingsVersion":2,"reverseGearLimiter":0.06}']:
            with self.assertRaises(ValueError):ReleaseStore.parse_settings(raw)

    def test_fresh_schema_two_chunk_install_uses_objects_and_release_views(self):
        config,raw=self.updated();updated=ReleaseStore(config,self.root/'Fresh')
        updated.receive(0,0,b'{}');updated.receive(1,0,self.bytes[:CHUNK])
        with self.assertRaises(ValueError):updated.install()
        updated.receive(1,CHUNK,self.bytes[CHUNK:]);updated.receive(2,0,raw)
        self.assertEqual(updated.install()['state'],'ready')
        self.assertTrue(os.path.samefile(updated.path(1),updated.content/'v1/circuit.bundle'))

    def test_install_response_preserves_base_compatibility_and_rejects_old_bases(self):
        config,raw=self.updated();(self.root/'release.json').write_bytes(config.read_bytes())
        server=Connection(self.root,data=self.root/'ApiSettings',confirm=lambda *_:True,port=0)
        for index,data in [(0,b'{}'),(2,raw)]:server.store.receive(index,0,data)
        server.store.receive(1,0,self.bytes[:CHUNK]);server.store.receive(1,CHUNK,self.bytes[CHUNK:])
        server.base_compatible=lambda *_:False
        server.token='synthetic';server.origin='http://localhost:4200';server.expires=10**20
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        def install():
            connection=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=5)
            try:
                connection.request('POST','/api/action',b'{"action":"install"}',{'Origin':server.origin,'Authorization':'Bearer synthetic','Content-Type':'application/json'})
                response=connection.getresponse();return response.status,json.loads(response.read())
            finally:connection.close()
        try:
            self.assertEqual(install()[0],400);self.assertFalse(server.store.receipt.exists())
            server.base_compatible=lambda *_:True
            status,body=install();self.assertEqual(status,200);self.assertTrue(body['baseCompatible']);self.assertEqual(body['state'],'ready')
        finally:server.shutdown();server.server_close();thread.join(timeout=3)

    def test_base_api_and_assembly_are_verified_without_launching_a_process(self):
        config,raw=self.updated();(self.root/'release.json').write_bytes(config.read_bytes())
        server=Connection(self.root,data=self.root/'BaseData',confirm=lambda *_:True,port=0)
        try:
            server.player=self.root/'Player/Drive424.app/Contents/MacOS/Drive424'
            assembly=server.player.parents[1]/'Resources/Data/Managed/Assembly-CSharp.dll';assembly.parent.mkdir(parents=True)
            assembly.write_bytes(b'base-two')
            marker=server.player.parents[3]/'content-api.json'
            self.assertFalse(server.base_compatible())
            marker.write_text(json.dumps({'contentApi':2,'settingsSchema':1,'assemblySha256':hashlib.sha256(b'base-two').hexdigest()}))
            self.assertTrue(server.base_compatible())
            assembly.write_bytes(b'base-one');self.assertFalse(server.base_compatible())
        finally:server.server_close()


class StopAndWindowsTests(unittest.TestCase):
    setUp = CircuitTests.setUp
    tearDown = CircuitTests.tearDown

    def test_stop_only_targets_owned_process_and_repeated_stop_is_safe(self):
        from unittest.mock import Mock
        server=Connection(self.root,data=self.root/'Stop',port=0)
        try:
            owned=Mock();owned.poll.return_value=None;server.app=owned
            server.diagnostic_upload=Mock()
            server.stop_simulation();server.diagnostic_upload.mark_stopping.assert_called_once();owned.terminate.assert_called_once();owned.wait.assert_called_once_with(timeout=3)
            self.assertIsNone(server.app);server.stop_simulation();owned.terminate.assert_called_once()
        finally:server.server_close()

    def test_stop_is_authenticated_and_cannot_supply_a_pid_or_launch_while_running(self):
        from unittest.mock import Mock
        server=Connection(self.root,data=self.root/'StopApi',confirm=lambda *_:True,port=0)
        server.token='synthetic';server.origin='http://localhost:4200';server.expires=10**20
        owned=Mock();owned.poll.return_value=None;server.app=owned
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        def action(body,token='synthetic'):
            connection=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=5)
            try:
                connection.request('POST','/api/action',json.dumps(body),{'Origin':server.origin,'Authorization':'Bearer '+token,'Content-Type':'application/json'})
                response=connection.getresponse();response.read();return response.status
            finally:connection.close()
        try:
            self.assertEqual(action({'action':'stop'},'wrong'),401)
            self.assertEqual(action({'action':'stop','pid':123}),400)
            with patch('serve.subprocess.Popen') as start:
                self.assertEqual(action({'action':'launch'}),400);start.assert_not_called()
            owned.terminate.assert_not_called()
            self.assertEqual(action({'action':'stop'}),200);owned.terminate.assert_called_once()
        finally:server.shutdown();server.server_close();thread.join(timeout=3)

    def test_process_status_survives_file_errors_and_menu_exit_without_granting_other_access(self):
        from unittest.mock import Mock
        server=Connection(self.root,data=self.root/'ProcessApi',confirm=lambda *_:True,port=0)
        server.token='synthetic';server.origin='http://localhost:4200';server.expires=10**20
        owned=Mock();owned.poll.return_value=None;server.app=owned;server.active_track='silverstone'
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        def process(body=None,token='synthetic',origin=None):
            connection=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=5)
            try:
                connection.request('POST','/api/process',json.dumps(body or {}),
                    {'Origin':origin or server.origin,'Authorization':'Bearer '+token,'Content-Type':'application/json'})
                response=connection.getresponse();return response.status,json.loads(response.read())
            finally:connection.close()
        try:
            self.assertEqual(process(token='wrong')[0],401)
            self.assertEqual(process(origin='https://attacker.example')[0],403)
            self.assertEqual(process({'action':'stop'})[0],400)
            with patch.object(server.store,'status',side_effect=OSError('Unreadable content')), \
                 patch.object(server.laps,'history',side_effect=OSError('Unreadable recordings')):
                server.lock.acquire()
                try:
                    status,result=process()
                    self.assertEqual(status,200);self.assertEqual(result['runningTrack'],'silverstone')
                    owned.poll.return_value=0
                    status,result=process()
                    self.assertEqual(status,200);self.assertIsNone(result['runningTrack'])
                finally:server.lock.release()
            owned.terminate.assert_not_called()
            server.expires=0
            self.assertEqual(process()[0],401)
        finally:server.shutdown();server.server_close();thread.join(timeout=3)

    def test_drive_process_watch_outlives_commands_but_cannot_read_files_or_stop_a_process(self):
        from unittest.mock import Mock
        import time
        server=Connection(self.root,data=self.root/'WatchApi',confirm=lambda *_:True,port=0)
        server.token='synthetic';server.origin='http://localhost:4200';server.expires=10**20
        owned=Mock();owned.poll.return_value=None;server.app=owned;server.active_track='silverstone'
        server.drive_until=time.monotonic()+28800;server.issue_process_watch()
        watch=server.process_watch['token'];expiry=server.drive_until
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        def call(path,body,token=watch):
            connection=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=5)
            try:
                connection.request('POST','/api/'+path,json.dumps(body),{'Origin':server.origin,
                    'Authorization':'Bearer '+token,'Content-Type':'application/json'})
                result=connection.getresponse();return result.status,json.loads(result.read())
            finally:connection.close()
        try:
            server.expires=0
            with patch.object(server.store,'status',side_effect=OSError('Unreadable content')):
                status,result=call('process',{})
                self.assertEqual(status,200);self.assertEqual(result['runningTrack'],'silverstone')
                self.assertGreater(result['processWatch']['remainingMs'],0);self.assertLessEqual(result['processWatch']['remainingMs'],28800000)
                for wall in (time.time()-86400,time.time()+86400):
                    with patch('serve.time.time',return_value=wall):
                        self.assertEqual(call('process',{})[0],200)
                self.assertEqual(call('status',{})[0],401)
                self.assertEqual(call('action',{'action':'stop'})[0],401)
                self.assertEqual(call('setup',{'op':'read','accountUid':'driver'})[0],401)
                owned.poll.return_value=0
                self.assertIsNone(call('process',{})[1]['runningTrack'])
            owned.terminate.assert_not_called()
            server.process_watch['until']=0
            self.assertEqual(call('process',{})[0],401)
        finally:server.shutdown();server.server_close();thread.join(timeout=3)

    def test_windows_manifest_and_fixed_base_are_selected_without_accepting_mac_objects(self):
        item=copy.deepcopy(self.config);item['platform']='windows'
        (self.root/'release-windows.json').write_text(json.dumps(item))
        with patch('serve.sys.platform','win32'),patch.dict(os.environ,{'LOCALAPPDATA':str(self.root/'Local')}):
            server=Connection(self.root,data=self.root/'WindowsData',port=0)
        try:
            self.assertEqual(server.player,self.root.parent/'Base/Drive424.exe')
            self.assertEqual(server.store.status()['platform'],'windows')
        finally:server.server_close()
        from release_store import valid_cloud_object
        name='drive-424/releases/car-424-geometry/'+'a'*64+'/StandaloneWindows64/v1/car.bundle'
        self.assertTrue(valid_cloud_object('v1/car.bundle',name,'windows'))
        self.assertFalse(valid_cloud_object('v1/car.bundle',name,'macos'))
        self.assertFalse(valid_cloud_object('v1/car.bundle',name.replace('StandaloneWindows64','StandaloneOSX'),'windows'))

if __name__=='__main__':unittest.main()

class NativeHelperTests(unittest.TestCase):
    setUp = CircuitTests.setUp
    tearDown = CircuitTests.tearDown

    def test_confirmation_keeps_fixed_nordschleife_prompt_and_rejects_test_app(self):
        from native_consent import command, ORIGINS
        with patch('native_consent.sys.platform', 'darwin'):
            args = command('https://www.perrinn.com', simulation='nordschleife')
            self.assertIn('Drive 424 Nordschleife', ' '.join(args))
            self.assertIn('default button "Cancel"', ' '.join(args))
            with self.assertRaises(ValueError):command('https://www.perrinn.com', simulation='test')
        self.assertEqual(ORIGINS, frozenset(('https://perrinn.com','https://www.perrinn.com','http://localhost:4200','http://127.0.0.1:4200')))

    def test_mac_remembered_consent_is_explicit_and_defaults_to_cancel(self):
        from native_consent import command
        with patch('native_consent.sys.platform', 'darwin'):
            script = ' '.join(command('http://localhost:4200', remember_browser=True))
            self.assertIn('buttons {"Cancel", "Allow once", "Remember 30 days"}', script)
            self.assertIn('default button "Cancel"', script)
            self.assertIn('giving up after 30', script)
            self.assertIn('return "remembered"', script)
            self.assertIn('return "approved"', script)
            self.assertNotIn('Remember 30 days', ' '.join(command('http://localhost:4200')))

    def test_mac_forget_browser_removes_approval_without_starting_connection(self):
        import start_connection
        from browser_approval import BrowserApproval
        approval = BrowserApproval(self.root/'Library/Application Support/PERRINN/Drive424')
        approval.path.parent.mkdir(parents=True)
        approval.remember('a'*64)
        with patch('start_connection.sys.platform', 'darwin'), patch('start_connection.Path.home', return_value=self.root), patch('start_connection.subprocess.run'), patch('start_connection.start') as start:
            self.assertTrue(start_connection.main(['--forget-browser']))
            start.assert_not_called()
        self.assertFalse(approval.path.exists())

    def test_native_confirmation_requires_success_and_exact_approved_output(self):
        from unittest.mock import Mock
        server=Connection(self.root,data=self.root/'Consent',port=0)
        try:
            for code,output,expected in [(0,b'approved\n',True),(0,b'denied\n',False),(1,b'approved\n',False),(0,b'remembered\n','remembered'),(1,b'remembered\n',False),(0,b'approved remembered\n',False)]:
                process=Mock(returncode=code)
                process.poll.return_value=code
                process.communicate.return_value=(output,b'')
                with patch('serve.subprocess.Popen',return_value=process):
                    self.assertEqual(server.native_confirm(Mock(),'http://localhost:4200',True),expected)
                self.assertIsNone(server.pending)
        finally:server.server_close()

class WindowsInstallerTests(unittest.TestCase):
    def test_package_verification_rejects_corrupt_and_escaping_files(self):
        from install_windows import checked_files
        with tempfile.TemporaryDirectory(prefix='drive424-setup-unit-') as folder:
            root=Path(folder);(root/'Base').mkdir();file=root/'Base/Drive424.exe';file.write_bytes(b'fixed-test-base')
            files={'Base/Drive424.exe':{'size':file.stat().st_size,'sha256':hashlib.sha256(file.read_bytes()).hexdigest()}}
            (root/'setup-files.json').write_text(json.dumps(files));self.assertEqual(checked_files(root)[1],file.stat().st_size)
            file.write_bytes(b'bad')
            with self.assertRaises(ValueError):checked_files(root)
            (root/'setup-files.json').write_text(json.dumps({'../outside':next(iter(files.values()))}))
            with self.assertRaises(ValueError):checked_files(root)


class MultiCircuitTests(unittest.TestCase):
    tearDown=CircuitTests.tearDown
    def setUp(self):
        CircuitTests.setUp(self)
        path,self.settings_bytes=SettingsMigrationTests.updated(self)
        self.config=json.loads(path.read_text())
        self.config['files']['v1/circuit.bundle']['object']='drive-424/releases/car-424-geometry/'+'a'*64+'/StandaloneOSX/v1/circuit.bundle'
        (self.root/'release.json').write_text(json.dumps(self.config))
        self.store=ReleaseStore(self.root/'release.json',self.root/'Data')
    def silverstone(self):
        config=copy.deepcopy(self.config)
        config.update(track='silverstone',id='d'*20)
        for path,file in config['files'].items():
            if path=='v1/catalog.json':
                file.update(size=3,sha256=hashlib.sha256(b'{ }').hexdigest())
            file['object']=file['object'].replace('/nordschleife/','/silverstone/')
        (self.root/'release-silverstone.json').write_text(json.dumps(config))
        return config

    def test_independent_receipts_reuse_shared_car_objects_and_preserve_nordschleife(self):
        self.store.receive(0,0,b'{}')
        self.store.receive(1,0,self.bytes[:CHUNK]);self.store.receive(1,CHUNK,self.bytes[CHUNK:])
        self.store.receive(2,0,self.settings_bytes);self.store.install()
        receipt=self.store.receipt.read_bytes()
        self.silverstone()
        silver=ReleaseStore(self.root/'release-silverstone.json',self.store.root)
        self.assertEqual(silver.status()['missingFiles'],[0])
        self.assertEqual(silver.status()['state'],'not-installed')
        silver.receive(0,0,b'{ }');silver.install()
        self.assertEqual(silver.status()['state'],'ready')
        self.assertEqual(self.store.status()['state'],'ready')
        self.assertEqual(self.store.receipt.read_bytes(),receipt)
        self.assertNotEqual(silver.receipt,self.store.receipt)
        self.assertEqual(silver.path(1),self.store.path(1))

    def test_paired_circuit_selection_rejects_foreign_tracks_and_stopping_another_circuit(self):
        from unittest.mock import Mock
        self.silverstone()
        server=Connection(self.root,data=self.root/'Multi',confirm=lambda *_:True,port=0)
        server.base_compatible=lambda *_:True
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        def call(path,body,token=None):
            conn=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=5)
            headers={'Origin':'http://localhost:4200','Content-Type':'application/json'}
            if token:headers['Authorization']='Bearer '+token
            conn.request('POST','/api/'+path,json.dumps(body),headers)
            response=conn.getresponse();result=(response.status,json.loads(response.read()));conn.close();return result
        try:
            self.assertEqual(call('status',{'track':'silverstone'})[0],401)
            code,pair=call('approve',{});self.assertEqual(code,200)
            self.assertEqual(set(pair['releases']),{'nordschleife','silverstone'})
            code,state=call('status',{'track':'silverstone'},pair['token'])
            self.assertEqual(code,200);self.assertEqual(state['track'],'silverstone')
            self.assertEqual(call('status',{'track':'le-mans'},pair['token'])[0],400)
            self.assertEqual(call('status',{'track':['silverstone']},pair['token'])[0],400)
            self.assertEqual(call('action',{'track':'silverstone','action':'launch','path':'evil'},pair['token'])[0],400)
            server.app=Mock();server.app.poll.return_value=None;server.active_track='silverstone'
            self.assertEqual(call('status',{},pair['token'])[1]['runningTrack'],'silverstone')
            self.assertEqual(call('status',{},pair['token'])[1]['state'],'not-installed')
            self.assertEqual(call('action',{'action':'stop'},pair['token'])[0],400)
            server.app.terminate.assert_not_called()
            self.assertEqual(call('action',{'track':'silverstone','action':'stop'},pair['token'])[0],200)
            server.app=None
        finally:server.shutdown();thread.join();server.server_close()

    def test_le_mans_has_its_own_receipt_and_reuses_only_verified_shared_car_files(self):
        self.store.receive(0,0,b'{}')
        self.store.receive(1,0,self.bytes[:CHUNK]);self.store.receive(1,CHUNK,self.bytes[CHUNK:])
        self.store.receive(2,0,self.settings_bytes);self.store.install()
        original_receipt=self.store.receipt.read_bytes()
        silver_config=self.silverstone()
        config=copy.deepcopy(silver_config)
        config.update(track='le-mans',id='e'*20)
        catalog=config['files']['v1/catalog.json']
        catalog.update(size=4,sha256=hashlib.sha256(b'{  }').hexdigest(),
            object='drive-424/releases/session-424-le-mans/'+'e'*64+'/StandaloneOSX/v1/catalog.json')
        (self.root/'release-le-mans.json').write_text(json.dumps(config))
        store=ReleaseStore(config,self.store.root)
        self.assertEqual(store.receipt.name,'installed-le-mans.json')
        self.assertEqual(store.status()['missingFiles'],[0])
        store.receive(0,0,b'{  }');store.install()
        self.assertEqual(store.status()['state'],'ready')
        self.assertEqual(self.store.receipt.read_bytes(),original_receipt)
        self.assertEqual(store.path(1),self.store.path(1))
        self.assertFalse((self.store.root/'installed-silverstone.json').exists())
        server=Connection(self.root,data=self.store.root,confirm=lambda *_:False,port=0)
        try:self.assertEqual(set(server.stores),{'nordschleife','silverstone','le-mans'})
        finally:server.server_close()
        from release_store import valid_cloud_object
        self.assertTrue(valid_cloud_object('v1/catalog.json',catalog['object'],'macos','le-mans'))
        self.assertFalse(valid_cloud_object('v1/catalog.json',catalog['object'],'macos','silverstone'))
        self.assertFalse(valid_cloud_object('v1/catalog.json',catalog['object'],'windows','le-mans'))

    def test_spa_has_its_own_receipt_and_reuses_only_verified_shared_car_files(self):
        self.store.receive(0,0,b'{}')
        self.store.receive(1,0,self.bytes[:CHUNK]);self.store.receive(1,CHUNK,self.bytes[CHUNK:])
        self.store.receive(2,0,self.settings_bytes);self.store.install()
        original_receipt=self.store.receipt.read_bytes()
        silver_config=self.silverstone()
        config=copy.deepcopy(silver_config)
        config.update(track='spa-francorchamps',id='e'*20)
        catalog=config['files']['v1/catalog.json']
        catalog.update(size=4,sha256=hashlib.sha256(b'{  }').hexdigest(),
            object='drive-424/releases/session-424-spa-francorchamps/'+'e'*64+'/StandaloneOSX/v1/catalog.json')
        (self.root/'release-spa-francorchamps.json').write_text(json.dumps(config))
        store=ReleaseStore(config,self.store.root)
        self.assertEqual(store.receipt.name,'installed-spa-francorchamps.json')
        self.assertEqual(store.status()['missingFiles'],[0])
        store.receive(0,0,b'{  }');store.install()
        self.assertEqual(store.status()['state'],'ready')
        self.assertEqual(self.store.receipt.read_bytes(),original_receipt)
        self.assertEqual(store.path(1),self.store.path(1))
        self.assertFalse((self.store.root/'installed-silverstone.json').exists())
        server=Connection(self.root,data=self.store.root,confirm=lambda *_:False,port=0)
        try:self.assertEqual(set(server.stores),{'nordschleife','silverstone','spa-francorchamps'})
        finally:server.server_close()
        from release_store import valid_cloud_object
        self.assertTrue(valid_cloud_object('v1/catalog.json',catalog['object'],'macos','spa-francorchamps'))
        self.assertFalse(valid_cloud_object('v1/catalog.json',catalog['object'],'macos','silverstone'))
        self.assertFalse(valid_cloud_object('v1/catalog.json',catalog['object'],'windows','spa-francorchamps'))

    def test_goodwood_preview_requires_signed_admin_marker_and_approved_local_account(self):
        from content_selection import ContentSelection
        config = copy.deepcopy(self.silverstone())
        config.update(track='goodwood', id='f'*20)
        config['files']['v1/catalog.json']['object'] = (
            'drive-424/releases/session-424-goodwood/'+'f'*64+'/StandaloneOSX/v1/catalog.json')
        with self.assertRaisesRegex(ValueError, 'admin preview'):
            ReleaseStore(config, self.store.root)
        config['previewAdmin'] = True
        store = ReleaseStore(config, self.store.root)
        server = Connection(self.root, data=self.store.root, confirm=lambda *_:True, port=0)
        try:
            server.stores['goodwood'] = store
            server.goodwood_owner = 'admin-account'
            for owner in (None, 'ordinary-account'):
                with self.assertRaisesRegex(ValueError, 'preview account'):
                    server.launch(None, 'goodwood', owner)
            self.assertEqual(server.launch(None, 'goodwood', 'admin-account')['state'], 'not-installed')

            from driver_appearance import CURRENT_SETUP_FIELDS
            from setup_defaults import NUMBERS
            setup = dict(schemaVersion=1, modelRevision=1, **{d['id']:d['value'] for d in NUMBERS if d['id'] in CURRENT_SETUP_FIELDS})
            appearance = {'version': 1, 'accountUid': 'admin-account', 'displayName': 'Driver', 'colourId': 'white', 'carSetup': setup}
            server.car_setup_api = 8
            server.recording_session_api = server.appearance_api = True
            server.player = self.root/'fixture-player'
            server.player.touch()

            def verify_handoff(args, **_):
                context = Path(args[args.index('-drive424Session')+1]).read_bytes()
                presentation = Path(args[args.index('-drive424Appearance')+1]).read_bytes()
                self.assertEqual(args[args.index('-drive424SessionSha256')+1], hashlib.sha256(context).hexdigest())
                self.assertEqual(args[args.index('-drive424AppearanceSha256')+1], hashlib.sha256(presentation).hexdigest())
                session = json.loads(context)
                self.assertEqual(session['accountUid'], json.loads(presentation)['accountUid'])
                self.assertEqual(session['trackId'], 'goodwood')
                self.assertEqual(session['schemaVersion'], 2)
                self.assertIsNone(session['competition'])
                raise OSError('fixture does not start a player')

            with patch.object(server, 'status', return_value={'state': 'ready'}), \
                 patch.object(server, 'base_compatible', return_value=True), \
                 patch.object(store, 'settings', return_value=None), \
                 patch('serve.subprocess.Popen', side_effect=verify_handoff):
                with self.assertRaisesRegex(OSError, 'fixture does not start'):
                    server.launch(None, 'goodwood', 'admin-account', appearance)
            from types import SimpleNamespace
            server.approve(SimpleNamespace(cancelled=lambda: False), 'https://perrinn.com', {})
            self.assertNotIn('goodwood', server.stores)
        finally:
            server.server_close()
        selection = ContentSelection(self.store.root, 'macos', None)
        selection.save({'nordschleife': {'manifest': 'regular'}, 'goodwood': {'manifest': 'private'}})
        self.assertEqual(json.loads(selection.path.read_text()), [{'manifest': 'regular'}])

    def test_silverstone_cannot_accept_nordschleife_catalog_or_cross_platform_files(self):
        from release_store import valid_cloud_object
        name='drive-424/releases/session-424-silverstone/'+'e'*64+'/StandaloneOSX/v1/catalog.json'
        self.assertTrue(valid_cloud_object('v1/catalog.json',name,'macos','silverstone'))
        self.assertFalse(valid_cloud_object('v1/catalog.json',name,'macos','nordschleife'))
        self.assertFalse(valid_cloud_object('v1/catalog.json',name,'windows','silverstone'))
        with patch('native_consent.sys.platform','darwin'):
            from native_consent import command
            self.assertIn('Nordschleife, Silverstone and Le Mans',' '.join(command('http://localhost:4200',simulation='drive424')))


class WindowsRuntimeDataTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='drive424-runtime-test-')
        self.addCleanup(self.temp.cleanup)
        self.player = Path(self.temp.name)/'Player'
        self.data = self.player/'Drive424_Data/StreamingAssets/aa'
        self.data.mkdir(parents=True)
        self.settings = {'m_buildTarget': 'StandaloneWindows64', 'm_DisableCatalogUpdateOnStart': True,
            'm_CatalogLocations': [{'m_Keys': ['AddressablesMainContentCatalog'],
                'm_InternalId': '{UnityEngine.AddressableAssets.Addressables.RuntimePath}/catalog.json'}]}
        self.catalog = {'m_ResourceProviderData': [{'m_Id': 'test-provider'}], 'm_InternalIds': ['test-scene']}
        self.write()

    def write(self):
        (self.data/'settings.json').write_text(json.dumps(self.settings))
        (self.data/'catalog.json').write_text(json.dumps(self.catalog))

    def test_complete_windows_startup_data_is_accepted(self):
        from package_windows import verify_runtime_data
        verify_runtime_data(self.player)

    def test_missing_settings_or_catalog_is_rejected_before_packaging(self):
        from package_windows import verify_runtime_data
        for name in ('settings.json', 'catalog.json'):
            with self.subTest(name=name):
                self.write()
                (self.data/name).unlink()
                with self.assertRaises(ValueError):verify_runtime_data(self.player)

    def test_wrong_platform_remote_catalog_updates_and_incomplete_catalog_are_rejected(self):
        from package_windows import verify_runtime_data
        for key, value in [('m_buildTarget', 'StandaloneOSX'), ('m_DisableCatalogUpdateOnStart', False), ('m_CatalogLocations', [])]:
            original = self.settings[key]
            self.settings[key] = value
            self.write()
            with self.assertRaises(ValueError):verify_runtime_data(self.player)
            self.settings[key] = original
        for key in ('m_ResourceProviderData', 'm_InternalIds'):
            original = self.catalog[key]
            self.catalog[key] = []
            self.write()
            with self.assertRaises(ValueError):verify_runtime_data(self.player)
            self.catalog[key] = original
