from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
import http.client
import threading

from lap_store import LapStore, competition_definition
from serve import Connection


class LapDiscoveryTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.instant = datetime(2026, 11, 7, 16, tzinfo=timezone.utc)
        self.store = LapStore(self.root, now=lambda: self.instant)
        self.competitions = {'nordschleife': 'a' * 64, 'silverstone': 'b' * 64}

    def tearDown(self):self.temporary.cleanup()

    def lap(self, number, **patch):
        lap_id = format(number, '032x')
        date = patch.get('recordedLocalDate', '2026-11-07')
        folder = self.root / date
        folder.mkdir(exist_ok=True)
        csv = b'PositionX,PositionY\nm,m\n1,2\n3,4\n'
        data = dict(fileFormatVersion=2, accountUid='driver', trackId='nordschleife', recordedLocalDate=date,
                    competitionId='a'*64, sessionId='c'*32, lapId=lap_id, releaseId='d'*20,
                    setupFingerprint='e'*64, csvSha256=hashlib.sha256(csv).hexdigest(), csvBytes=len(csv),
                    completed=True, valid=True, officialSetupOnly=True, eligible=True, ideal=False,
                    autopilotUsed=False, lapTime=400.123, count=10000, validSectors=[True]*3,
                    timeStamp=1794038400, utcOffsetMinutes=0, collisionVersion=1, collisionObserved=False, csvFile='Drive424/'+date+'/'+lap_id+'.csv',
                    contentVersions={part: {'id': 'a'*64} for part in ('circuit', 'carModel', 'carSettings')})
        data.update(patch)
        (folder / (lap_id + '.csv')).write_bytes(csv)
        metadata = folder / (lap_id + '.csv.metadata')
        metadata.write_text(json.dumps(data))
        return metadata

    def test_diagnostic_scan_captures_exact_drive_before_history_limit(self):
        from diagnostic_upload import DiagnosticUpload
        from unittest.mock import Mock, patch
        import time
        for number in range(20):self.lap(number, validSectors=[True, False, True])
        self.lap(21, sessionId='f'*32)
        self.lap(22, accountUid='another')
        self.lap(23, releaseId='b'*20)
        self.lap(24, completed=False)
        self.lap(25, autopilotUsed=True)
        context = dict(sessionId='c'*32, accountUid='driver', trackId='nordschleife',
                       releaseId='d'*20, competition={'id':'a'*64})
        worker = DiagnosticUpload.__new__(DiagnosticUpload)
        worker.closed = threading.Event()
        worker.until = time.monotonic()+60
        worker.process = Mock()
        worker.process.poll.return_value = 0
        worker._send_laps = Mock(return_value=True)
        with patch('lap_store.LapStore', return_value=self.store):
            worker._watch_laps(context, self.root, dict(accountUid='driver', track='nordschleife'))
        payload = worker._send_laps.call_args.args[1]
        self.assertEqual(len(payload['rows']),21)
        self.assertEqual(payload['rows'][0]['reason'],'Sector 2 invalid')
        self.assertEqual(payload['rows'][-1]['reason'],'Autopilot used')
        self.assertEqual(set(payload['rows'][0]),{'lapId','timeStamp','lapTime','reason'})
        self.assertTrue(payload['complete'])

    def test_diagnostic_batches_skip_idle_scans_and_send_only_changes(self):
        from diagnostic_upload import DiagnosticUpload
        from unittest.mock import Mock, patch
        import time
        worker = DiagnosticUpload.__new__(DiagnosticUpload)
        worker.closed = Mock()
        worker.closed.is_set.return_value = worker.closed.wait.return_value = False
        worker.until = time.monotonic()+60
        worker.process = Mock()
        worker._send_laps = Mock(return_value=True)
        context = dict(sessionId='c'*32, accountUid='driver', trackId='nordschleife',
                       releaseId='d'*20, competition={'id':'a'*64})
        row = dict(lapId='1'*32, reason='', timeStamp=1794038400, lapTime=310)
        store = Mock()
        scans = [[], [row], [row], [row, dict(row,lapId='2'*32)], [row, dict(row,lapId='2'*32)]]
        store.discover.side_effect = [dict(complete=True,completed=rows) for rows in scans]
        worker.process.poll.side_effect = lambda:0 if store.discover.call_count >= 4 else None
        with patch('lap_store.LapStore', return_value=store):
            worker._watch_laps(context, self.root, dict(accountUid='driver', track='nordschleife'))
        payloads = [call.args[1] for call in worker._send_laps.call_args_list]
        self.assertEqual([len(p['rows']) for p in payloads], [1,1,0])
        self.assertEqual(payloads[1]['rows'][0]['lapId'], '2'*32)
        self.assertTrue(payloads[-1]['final'])

    def test_afternoon_reopen_finds_morning_best_without_reading_csv(self):
        self.lap(1, lapTime=405)
        self.lap(2, lapTime=400)
        self.lap(3, trackId='silverstone', competitionId='b'*64, lapTime=110)
        result = self.store.today('driver', self.competitions)
        self.assertTrue(result['complete'])
        self.assertEqual([lap['lapTime'] for lap in result['candidates']], [400, 110])
        self.assertEqual(result['checked'], 3)
        self.assertIs(result, self.store.today('driver', self.competitions))
        self.lap(4, lapTime=399)
        self.assertEqual(self.store.today('driver', self.competitions)['candidates'][0]['lapTime'], 399)

    def test_old_other_account_versions_assistance_invalid_and_synthetic_are_excluded(self):
        variants = [dict(accountUid='other'), dict(competitionId='f'*64), dict(autopilotUsed=True),
                    dict(officialSetupOnly=False), dict(valid=False), dict(completed=False), dict(ideal=True),
                    dict(fileFormatVersion=1), dict(validSectors=[True, False]), dict(lapTime=float('nan')),
                    dict(recordedLocalDate='2026-11-06'), dict(contentVersions={}), dict(utcOffsetMinutes=900), dict(csvSha256='unknown'), dict(eligible=False)]
        for number, patch in enumerate(variants):self.lap(number, **patch)
        self.assertEqual(self.store.today('driver', self.competitions)['candidates'], [])

    def test_account_and_competition_changes_do_not_reuse_candidates(self):
        self.lap(1)
        self.assertEqual(len(self.store.today('driver', self.competitions)['candidates']), 1)
        self.assertEqual(self.store.today('other', self.competitions)['candidates'], [])
        self.assertEqual(self.store.today('driver', {'nordschleife': 'f'*64})['candidates'], [])

    def test_finished_drive_ranks_only_eligible_laps_from_its_exact_session_and_release(self):
        for number in range(1, 20):
            self.lap(number, sessionId='9'*32, lapTime=300+number,
                     towVersion=1, towPeak=0, towCount=1).with_suffix('.tow').write_bytes(b'\0'*4)
        for number, seconds, patch in (
            (20, 420, {}), (21, 405, {}), (22, 379, {'collisionObserved': True}),
            (23, 390, {'releaseId': 'f'*20}), (24, 380, {'accountUid': 'other'}),
            (25, 370, {'towPeak': .02}), (26, 365, {'towCount': 2}),
        ):
            metadata = dict(lapTime=seconds, towVersion=1, towPeak=0, towCount=1)
            metadata.update(patch)
            self.lap(number, **metadata).with_suffix('.tow').write_bytes(b'\0'*4)
        drive = ('c'*32, 'nordschleife', 'd'*20)
        result = self.store.history('driver', self.competitions, drive=drive)
        self.assertTrue(result['complete'])
        self.assertEqual(result['driveBest']['lapId'], format(21, '032x'))
        self.assertIsNone(self.store.history('driver', self.competitions, drive=('0'*32, *drive[1:]))['driveBest'])
        self.assertNotIn('driveBest', self.store.history('driver', self.competitions, lambda: True, drive=drive))
        self.assertNotIn('driveBest', self.store.history('driver', self.competitions))

    def test_latest_completed_lap_is_checked_even_when_slower_or_invalid(self):
        drive = ('c'*32, 'nordschleife', 'd'*20)
        for number, seconds, patch in [(1, 400, {}), (2, 405, {}), (3, 390, {'collisionObserved': True})]:
            self.lap(number, lapTime=seconds, timeStamp=1794038400+number,
                     towVersion=1, towPeak=0, towCount=1, **patch).with_suffix('.tow').write_bytes(b'\0'*4)
            result = self.store.history('driver', self.competitions, drive=drive)
            self.assertTrue(result['complete'])
            self.assertEqual(result['driveLatest']['lapId'], format(number, '032x'))
            self.assertEqual(result['driveBest']['lapId'], format(1, '032x'))
        self.assertEqual(result['driveLatest']['reason'], 'Collision during lap')
        self.lap(4, sessionId='0'*32, timeStamp=1794038500)
        self.lap(5, releaseId='f'*20, timeStamp=1794038501)
        self.lap(6, accountUid='other', timeStamp=1794038502)
        result = self.store.history('driver', self.competitions, drive=drive)
        self.assertEqual(result['driveLatest']['lapId'], format(3, '032x'))
        for number in range(7, 505):self.lap(number)
        result = self.store.history('driver', self.competitions, drive=drive)
        self.assertFalse(result['complete'])
        self.assertNotIn('driveLatest', result, 'partial scans cannot select a completed lap')

    def test_live_practice_recording_is_visible_without_a_competition_or_multiplayer_session(self):
        from unittest.mock import Mock
        for number, track in enumerate(('nordschleife', 'silverstone', 'le-mans', 'spa-francorchamps', 'goodwood'), 1):
            self.lap(number, trackId=track, competitionId=None, eligible=False)
            server = Mock()
            server.laps = self.store
            server.running.return_value = True
            server.recording_drive = {'competition': None}
            server.lap_watch = dict(accountUid='driver', sessionId='c'*32, trackId=track,
                                    releaseId='d'*20, checked=0, result=None)
            request = {'accountUid': 'driver', 'sessionId': 'c'*32}
            live = Connection.live_laps(server, request, lambda: False)
            self.assertTrue(live['complete'])
            self.assertEqual(live['drive']['lap']['reason'], 'Practice recording')
            self.assertEqual(live['drive']['lap']['trackId'], track)
            self.assertIsNone(live['drive']['lap']['competitionId'])
            self.assertIsNone(live['bestDrive'])

    def test_week_history_reports_reasons_and_respects_the_account_and_calendar(self):
        oldest = datetime(2026, 11, 1, 1, tzinfo=timezone.utc)
        best = self.lap(1, recordedLocalDate='2026-11-01', timeStamp=int(oldest.timestamp()), lapTime=390,
                        towVersion=1, towPeak=0, towCount=1)
        best.with_suffix('.tow').write_bytes(b'\0' * 4)
        self.lap(2, autopilotUsed=True)
        self.lap(3, valid=False, validSectors=[True, False])
        self.lap(4)
        self.lap(5, accountUid='other')
        self.lap(6, recordedLocalDate='2026-10-31', timeStamp=int(oldest.timestamp()) - 86400)
        self.lap(7, completed=False)
        result = self.store.history('driver', self.competitions)
        self.assertTrue(result['complete'])
        self.assertEqual([row['reason'] for row in result['rows']],
                         ['', 'Tow data unavailable', 'Sector 2 invalid', 'Autopilot used'])
        self.assertEqual(result['rows'][0]['recordedLocalDate'], '2026-11-01')
        self.assertIs(result, self.store.history('driver', self.competitions))

    def test_goodwood_history_keeps_an_eligible_run_for_posting(self):
        competition = 'f' * 64
        metadata = self.lap(1, trackId='goodwood', competitionId=competition, lapTime=47,
                            towVersion=1, towPeak=0, towCount=1)
        metadata.with_suffix('.tow').write_bytes(b'\0' * 4)
        rows = self.store.history('driver', {'goodwood': competition})['rows']
        self.assertEqual([(row['trackId'], row['reason']) for row in rows], [('goodwood', '')])
        self.assertEqual(self.store.history('other', {'goodwood': competition})['rows'], [])

    def test_day_rollover_and_empty_directory(self):
        self.lap(1)
        self.assertEqual(len(self.store.today('driver', self.competitions)['candidates']), 1)
        self.instant = datetime(2026, 11, 8, 0, 1, tzinfo=timezone.utc)
        self.assertEqual(self.store.today('driver', self.competitions)['candidates'], [])
        self.assertEqual(self.store.today('driver', self.competitions)['date'], '2026-11-08')

    def test_metadata_and_csv_symlinks_and_incomplete_files_are_ignored(self):
        first = self.lap(1)
        target = self.root / 'private'
        first.rename(target);first.symlink_to(target)
        second = self.lap(2)
        csv = second.with_suffix('')
        csv.unlink();csv.symlink_to(target)
        self.lap(3).write_text('{')
        self.lap(4).write_bytes(b'x'*32769)
        self.assertEqual(self.store.today('driver', self.competitions)['candidates'], [])

    def test_scan_ceiling_is_explicit_and_cached(self):
        for number in range(501):self.lap(number)
        result = self.store.today('driver', self.competitions)
        self.assertFalse(result['complete'])
        self.assertLessEqual(result['checked'], 500)
        self.assertIn('limit', result['error'])
        self.assertIs(result, self.store.today('driver', self.competitions))

    def test_ten_second_deadline_stops_discovery(self):
        self.lap(1)
        ticks = iter([0, 11])
        self.store.clock = lambda: next(ticks)
        self.assertFalse(self.store.today('driver', self.competitions)['complete'])

    def test_cancelled_discovery_does_not_poison_the_next_attempt(self):
        self.lap(1)
        calls = iter([False, True])
        result = self.store.today('driver', self.competitions, lambda: next(calls))
        self.assertFalse(result['complete'])
        self.assertEqual(result['checked'], 0)
        self.assertEqual(len(self.store.today('driver', self.competitions)['candidates']), 1)

    def test_competition_identity_excludes_visual_releases_and_sessions_use_parent_account(self):
        definition = dict(schemaVersion=1, trackId='nordschleife', physicsRevision='1', setupRevision='1',
                          geometryRevision='1', timingRevision='1', setupJson='{"runtimeSetup":{},"reverseGearLimiter":0.06}')
        definition['setupFingerprint'] = hashlib.sha256(definition['setupJson'].encode()).hexdigest()
        identity = '\n'.join(['drive424-competition-v1'] + [definition[key] for key in
            ('trackId', 'physicsRevision', 'setupRevision', 'geometryRevision', 'timingRevision', 'setupFingerprint')])
        definition['id'] = hashlib.sha256(identity.encode()).hexdigest()
        self.assertEqual(competition_definition(definition, 'nordschleife'), definition)
        config = {'track': 'nordschleife', 'id': 'a'*20, 'competition': definition}
        session = LapStore.session(config, 'driver')
        other = LapStore.session(dict(config, id='b'*20), 'driver')
        self.assertEqual(session['competition'], other['competition'])
        self.assertNotEqual(session['sessionId'], other['sessionId'])
        with self.assertRaises(ValueError):LapStore.session(config, 'perrinn-key-v1-'+'a'*64)
        with self.assertRaises(ValueError):competition_definition(dict(definition, timingRevision='2'), 'nordschleife')

    def test_local_only_sessions_and_candidates_remain_separate_for_every_track(self):
        tracks = ('nordschleife', 'silverstone', 'le-mans', 'goodwood', 'spa-francorchamps')
        competitions = {}
        for index, track in enumerate(tracks, 1):
            session = LapStore.session({'track': track, 'id': 'a'*20}, 'driver')
            self.assertEqual(session['schemaVersion'], 2)
            self.assertEqual(session['trackId'], track)
            self.assertEqual(session['accountUid'], 'driver')
            self.assertIsNone(session['competition'])
            competitions[track] = str(index)*64
            self.lap(index, trackId=track, competitionId=competitions[track], lapTime=100+index)
            self.lap(index+10, trackId=track, competitionId=None, eligible=False, lapTime=10)
        result = self.store.today('driver', competitions)
        self.assertEqual({lap['trackId']: lap['lapTime'] for lap in result['candidates']},
                         {track: 101+index for index, track in enumerate(tracks)})
        self.assertEqual(self.store.today('other', competitions)['candidates'], [])

    def test_launch_passes_a_local_only_session_and_requires_a_matching_player(self):
        from unittest.mock import Mock, patch
        config = dict(bucket='synthetic.appspot.com', prefix='drive-424/releases/nordschleife/'+'a'*20+'/StandaloneOSX',
                      id='a'*20, track='nordschleife', platform='macos', version=1,
                      files={'v1/catalog.json': {'size': 2, 'sha256': hashlib.sha256(b'{}').hexdigest()}})
        (self.root/'release.json').write_text(json.dumps(config))
        server = Connection(self.root, data=self.root/'native-data', port=0)
        try:
            server.player = self.root/'fake-player';server.player.write_bytes(b'test')
            server.status = lambda *_: {'state': 'ready'}
            server.base_compatible = lambda *_: True
            server.store.settings = lambda: None
            process = Mock();process.poll.return_value = None
            def opened(*_, **kwargs):kwargs['until'].write_text('{"success":true}')
            server.wait = opened
            with patch('serve.subprocess.Popen', return_value=process) as start, patch('serve.foreground'):
                server.recording_session_api = False
                with self.assertRaisesRegex(ValueError, 'record this circuit'):server.launch(Mock(), owner='driver')
                start.assert_not_called()
                server.recording_session_api = True
                server.launch(Mock(), owner='driver')
                arguments = start.call_args.args[0]
                path = Path(arguments[arguments.index('-drive424Session')+1])
                raw = path.read_bytes();session = json.loads(raw)
                self.assertEqual(session['trackId'], config['track'])
                self.assertEqual(session['schemaVersion'], 2)
                self.assertIsNone(session['competition'])
                self.assertEqual(arguments[arguments.index('-drive424SessionSha256')+1], hashlib.sha256(raw).hexdigest())
        finally:server.server_close()

    def test_discovery_requires_native_approval_and_rejects_technical_account_ids(self):
        config = dict(bucket='synthetic.appspot.com', prefix='drive-424/releases/nordschleife/'+'a'*20+'/StandaloneOSX',
                      id='a'*20, track='nordschleife', platform='macos', version=1,
                      files={'v1/catalog.json': {'size': 2, 'sha256': hashlib.sha256(b'{}').hexdigest()}})
        (self.root/'release.json').write_text(json.dumps(config))
        server = Connection(self.root, data=self.root/'native-data', port=0)
        server.laps = self.store
        thread = threading.Thread(target=server.serve_forever, daemon=True);thread.start()
        def call(path, body, token=None, origin='http://localhost:4200'):
            client = http.client.HTTPConnection('127.0.0.1', server.server_address[1], timeout=5)
            try:
                headers = {'Origin': origin, 'Content-Type': 'application/json'}
                if token:headers['Authorization'] = 'Bearer ' + token
                client.request('POST', '/api/'+path, json.dumps(body), headers)
                response = client.getresponse()
                return response.status, json.loads(response.read())
            finally:client.close()
        try:
            self.assertEqual(call('status', {'accountUid': 'driver'})[0], 401)
            code, pair = call('approve', {})
            self.assertEqual(code, 200);self.assertEqual(pair['lapProtocol'], 1)
            token = pair['token']
            code, status = call('status', {'accountUid': 'driver'}, token)
            self.assertEqual(code, 200);self.assertFalse(status['lapDiscovery']['available'])
            self.assertEqual(call('status', {'accountUid': 'perrinn-key-v1-'+'a'*64}, token)[0], 400)
            self.assertEqual(call('status', {'accountUid': 'driver', 'path': '../private'}, token)[0], 400)
            self.assertEqual(call('status', {'accountUid': 'driver', 'finishedDriveId': 'c'*32}, token)[0], 400)
            from unittest.mock import Mock, patch
            definition = {'id': self.competitions['nordschleife']}
            server.store.config['competition'] = definition
            server.recording_drive = dict(accountUid='driver', trackId='nordschleife', sessionId='c'*32,
                                          releaseId=config['id'], competition=definition)
            self.lap(1, releaseId=config['id'], towVersion=1, towPeak=0, towCount=1).with_suffix('.tow').write_bytes(b'\0'*4)
            request = {'accountUid': 'driver', 'lapHistory': True, 'finishedDriveId': 'c'*32}
            server.active_track = 'nordschleife'
            server.app = Mock()
            with patch('serve.competition_definition', return_value=definition):
                server.app.poll.return_value = None
                self.assertNotIn('finishedDrive', call('status', request, token)[1])
                server.app.poll.return_value = 0
                self.assertIsNone(call('status', dict(request, accountUid='other'), token)[1]['finishedDrive'])
                self.assertIsNone(call('status', dict(request, finishedDriveId='d'*32), token)[1]['finishedDrive'])
                finished = call('status', request, token)[1]['finishedDrive']
                self.assertEqual(finished['sessionId'], 'c'*32)
                self.assertEqual(finished['lap']['lapId'], format(1, '032x'))
            with patch('serve.competition_definition', return_value=definition):
                server.app.poll.return_value = None
                self.assertNotIn('lapWatch', call('status', {'accountUid':'other'}, token)[1])
                grant = call('status', {'accountUid':'driver'}, token)[1]['lapWatch']
                scoped = grant['token']
                live = {'accountUid':'driver','sessionId':'c'*32}
                self.assertEqual(call('drive-laps', live, scoped, origin='https://www.perrinn.com')[0], 401)
                self.assertEqual(call('drive-laps', live, token)[0], 403, 'general permission is not a live-drive permission')
                self.assertEqual(call('drive-laps', dict(live,accountUid='other'), scoped)[0], 400)
                self.assertEqual(call('drive-laps', dict(live,sessionId='d'*32), scoped)[0], 400)
                self.assertEqual(call('action', {'action':'stop'}, scoped)[0], 401, 'read permission never stops a player')
                server.expires = 0
                code, current = call('drive-laps', live, scoped)
                self.assertEqual(code, 200)
                self.assertEqual(current['runningTrack'], 'nordschleife')
                self.assertEqual(current['drive']['lap']['lapId'], format(1,'032x'))
                # Solo driving needs no multiplayer session; each newly completed lap is checked.
                self.lap(2, releaseId=config['id'], lapTime=405, timeStamp=1794038401,
                         towVersion=1, towPeak=0, towCount=1).with_suffix('.tow').write_bytes(b'\0'*4)
                server.lap_watch['checked'] -= 5
                next_lap = call('drive-laps', live, scoped)[1]
                self.assertEqual(next_lap['drive']['lap']['lapId'], format(2, '032x'))
                self.assertEqual(next_lap['drive']['lap']['lapTime'], 405)
                self.assertEqual(next_lap['bestDrive']['lap']['lapId'], format(1, '032x'))
                self.lap(3, releaseId=config['id'], collisionObserved=True, timeStamp=1794038402)
                server.lap_watch['checked'] -= 5
                self.assertEqual(call('drive-laps', live, scoped)[1]['drive']['lap']['reason'], 'Collision during lap')
                # A running owned process outlives both legacy time ceilings.
                server.lap_watch['lastRunning'] -= 9*3600
                self.assertEqual(call('drive-laps', live, scoped)[0], 200)
                with patch('serve.lap_recording', return_value=({'accountUid':'other'},None)):
                    self.assertEqual(call('laps', {'accountUid':'driver','lapId':'1'*32,
                        'competitionId':definition['id']}, scoped)[0], 403)
                owned = server.app
                owned.poll.return_value = 0
                server.app = None
                self.assertIsNone(call('drive-laps', live, scoped)[1]['runningTrack'], 'explicit Stop retains the final read')
                server.lap_watch['lastRunning'] -= 1201
                self.assertEqual(call('drive-laps', live, scoped)[0], 401, 'exit grace cannot renew itself')
                server.app = Mock()
                server.app.poll.return_value = None
                self.assertEqual(call('drive-laps', live, scoped)[0], 401, 'a replacement process cannot inherit permission')
            server.expires = 0
            self.assertEqual(call('status', {'accountUid': 'driver'}, token)[0], 401)
        finally:
            server.shutdown();server.server_close();thread.join(timeout=3)


if __name__ == '__main__':unittest.main()
