import gzip
import hashlib
import json
from pathlib import Path
import tempfile
import time
import unittest
from unittest.mock import patch, Mock
from diagnostic_upload import DiagnosticUpload, MAX_RAW, URL, pack, validate


class DiagnosticsTests(unittest.TestCase):
    def grant(self):
        return dict(version=1,id='a'*32,token='b'*64,accountUid='alice',platform='windows',track='spa-francorchamps',buildNumber=24,serverTime=int(time.time()*1000),expiresAt=int(time.time()*1000)+100000)

    def raw(self):
        return (json.dumps(dict(type='metadata',format='drive424-vr-input-v1',capture='startup',message='private',graphicsVersion='Direct3D 11.0 [level 11.1]'))+'\n'+
            json.dumps(dict(type='sample',seconds=1,keyboard=dict(acceptedEvents=2,typed='private-key')))+'\n').encode()

    def test_permission_is_account_platform_build_bound_without_arbitrary_destinations(self):
        grant=self.grant()
        validate(grant,'alice','windows','spa-francorchamps',24)
        for owner,platform,build in [('bob','windows',24),('alice','macos',24),('alice','windows',25)]:
            with self.assertRaises(ValueError):validate(grant,owner,platform,'spa-francorchamps',build)
        with self.assertRaises(ValueError):validate(dict(grant,url='https://example.com'),'alice','windows','spa-francorchamps',24)

    def test_pack_strips_free_text_and_bounds_data(self):
        decoded=gzip.decompress(pack(self.raw())).decode()
        self.assertNotIn('private',decoded)
        self.assertIn('acceptedEvents',decoded)
        self.assertIn('[level 11.1]',decoded)
        with self.assertRaises(ValueError):pack(b'x'*(MAX_RAW+1))

    def test_snapshot_rejects_another_drive_and_waits_for_completion_or_exit(self):
        with tempfile.TemporaryDirectory() as directory:
            grant=self.grant();uploader=DiagnosticUpload(directory,grant,'alice','windows','spa-francorchamps',24)
            raw=self.raw();uploader.report.write_bytes(raw)
            marker=dict(id=grant['id'],revision=1,size=len(raw),sha256=hashlib.sha256(raw).hexdigest(),complete=False)
            uploader.ready.write_text(json.dumps(marker));self.assertIsNone(uploader.snapshot())
            self.assertEqual(uploader.snapshot(final=True)[0],1)
            marker['id']='c'*32;uploader.ready.write_text(json.dumps(marker));self.assertIsNone(uploader.snapshot(final=True))
            marker['id']=grant['id'];marker['complete']=True;uploader.ready.write_text(json.dumps(marker))
            self.assertEqual(uploader.snapshot()[0],1)
            uploader.report.write_bytes(b'changed');self.assertIsNone(uploader.snapshot())

    def test_fixed_https_upload_has_only_the_diagnostic_capability(self):
        with tempfile.TemporaryDirectory() as directory:
            grant=self.grant();uploader=DiagnosticUpload(directory,grant,'alice','windows','spa-francorchamps',24)
            class Response:
                status=200
                def __enter__(self):return self
                def __exit__(self,*args):pass
                def read(self,count):return b'{"status":"stored"}'
            class Opener:
                def open(inner,request,timeout):
                    self.assertEqual(request.full_url,URL);self.assertEqual(timeout,10)
                    self.assertEqual(request.get_header('Authorization'),'Drive424-Diagnostics '+grant['id']+'.'+grant['token'])
                    self.assertNotIn('Firebase',repr(request.headers));return Response()
            with patch('urllib.request.build_opener',return_value=Opener()):self.assertEqual(uploader.send(1,pack(self.raw())),(True,200))
            self.assertEqual(uploader.attempts,1)

    def test_local_calendar_skew_cannot_reject_permission_or_extend_upload_lifetime(self):
        grant=self.grant();grant['serverTime']+=.5
        with tempfile.TemporaryDirectory() as directory, patch('time.time',return_value=-86400000):
            uploader=DiagnosticUpload(directory,grant,'alice','windows','spa-francorchamps',24)
            self.assertLessEqual(uploader.until-time.monotonic(),100.001)
            uploader.process=type('Player',(),{'poll':lambda _:None})()
            with patch('time.monotonic',return_value=uploader.until+1), patch.object(uploader,'snapshot') as snapshot:
                uploader._run()
                snapshot.assert_not_called()
            self.assertIsNone(uploader.permission)


    def uploader(self, directory):
        return DiagnosticUpload(directory,self.grant(),'alice','windows','spa-francorchamps',24)

    def run_upload(self, uploader, codes, responses=None):
        sent=[];uploader.process=Mock();uploader.process.poll.side_effect=codes
        responses=iter(responses or [(True,200)]*6)
        def send(revision,data):
            uploader.attempts+=1;sent.append((revision,[json.loads(line) for line in gzip.decompress(data).decode().splitlines()]))
            return next(responses)
        with patch.object(uploader,'send',side_effect=send),patch.object(uploader.closed,'wait',return_value=False):uploader._run()
        return sent

    def test_early_crash_uploads_safe_summary_without_unity_recorder(self):
        with tempfile.TemporaryDirectory() as directory:
            uploader=self.uploader(directory)
            Path(directory,'player.log').write_text('email=alice@example.com Bearer secret\nCrash!!!\n0x123 UnityPlayer.dll UnityPlayer::Crash() [C:/Users/Alice/private]')
            sent=self.run_upload(uploader,[-1073741819])
            self.assertEqual([item[0] for item in sent],[3]);self.assertEqual(sent[0][1][0]['exitCode'],'0xc0000005')
            self.assertNotIn('Alice',json.dumps(sent));self.assertNotIn('secret',json.dumps(sent));self.assertIsNone(uploader.permission)

    def test_watches_after_second_revision_without_more_normal_requests(self):
        with tempfile.TemporaryDirectory() as directory:
            uploader=self.uploader(directory);uploader.revision=2;uploader.attempts=4
            sent=self.run_upload(uploader,[None,None,-1],[(False,503),(True,200)])
            self.assertEqual([item[0] for item in sent],[3,3]);self.assertEqual(uploader.attempts,6);self.assertEqual(uploader.state,'stored')

    def test_intentional_stop_clean_exit_and_closed_context_do_not_report_crashes(self):
        for code,intentional,closed in [(0,False,False),(-15,True,False),(-1,False,True)]:
            with tempfile.TemporaryDirectory() as directory:
                uploader=self.uploader(directory)
                if intentional:uploader.mark_stopping()
                if closed:uploader.close()
                self.assertEqual(self.run_upload(uploader,[code]),[])

    def test_crash_attempt_ceiling_and_nonretryable_failure(self):
        for attempts,status,count in [(4,503,2),(5,503,1),(6,503,0),(4,403,1)]:
            with tempfile.TemporaryDirectory() as directory:
                uploader=self.uploader(directory);uploader.attempts=attempts
                self.assertEqual(len(self.run_upload(uploader,[-1],[(False,status)]*2)),count)

    def test_launch_failure_does_not_read_previous_player_logs(self):
        with tempfile.TemporaryDirectory() as directory:
            uploader=self.uploader(directory);Path(directory,'player.log').write_text('Crash!!!\n0x123 UnityPlayer.dll')
            uploader.launch_category='process-start';uploader.process_was_running=False;uploader.launch_failure=True
            with patch.object(uploader.closed,'wait',return_value=False),patch.object(uploader,'send',return_value=(True,200)) as send:uploader._run()
            revision,data=send.call_args.args;rows=[json.loads(line) for line in gzip.decompress(data).decode().splitlines()]
            self.assertEqual(revision,3);self.assertEqual(len(rows),1);self.assertEqual(rows[0]['reason'],'launch-failed');self.assertEqual(rows[0]['bytesRead'],0)
            self.assertEqual(rows[0]['launchFailure'],'process-start');self.assertFalse(rows[0]['processWasRunning']);self.assertNotIn('exitCode',rows[0])

    def test_crash_preserves_valid_existing_telemetry_and_crops_to_record_limit(self):
        with tempfile.TemporaryDirectory() as directory:
            uploader=self.uploader(directory);uploader.process=Mock();rows=[]
            for capture in ('startup','car-setup'):
                rows.append(dict(type='metadata',format='drive424-vr-input-v1',capture=capture));rows.extend(dict(type='sample',seconds=1) for _ in range(255))
            raw=('\n'.join(json.dumps(row) for row in rows)+'\n').encode();uploader.report.write_bytes(raw)
            uploader.ready.write_text(json.dumps(dict(id=uploader.permission['id'],revision=2,size=len(raw),sha256=hashlib.sha256(raw).hexdigest(),complete=True)));uploader.revision=2
            rows=[json.loads(line) for line in gzip.decompress(uploader.crash_snapshot(-1)).decode().splitlines()]
            self.assertLessEqual(len(rows),512);self.assertEqual([r['capture'] for r in rows if r['type']=='metadata'],['startup','car-setup']);self.assertTrue(rows[-1]['telemetryTruncated'])


    def test_startup_exit_code_survives_failure_classification(self):
        with tempfile.TemporaryDirectory() as directory:
            uploader=self.uploader(directory);uploader.process=Mock();uploader.process.poll.return_value=-1073741819
            uploader.thread=Mock();uploader.launch_failed('result-missing')
            sent=self.run_upload(uploader,[-1073741819])
            summary=sent[0][1][0]
            self.assertEqual(summary['exitCode'],'0xc0000005');self.assertEqual(summary['launchFailure'],'result-missing')
            self.assertIs(summary['processWasRunning'],False)

    def test_process_state_is_captured_before_launcher_cleanup(self):
        with tempfile.TemporaryDirectory() as directory:
            uploader=self.uploader(directory);uploader.process=Mock();uploader.process.poll.return_value=None
            uploader.thread=Mock();uploader.launch_failed('settings-mismatch')
            sent=self.run_upload(uploader,[-15])
            self.assertIs(sent[0][1][0]['processWasRunning'],True)
            self.assertEqual(sent[0][1][0]['launchFailure'],'settings-mismatch')

    def test_startup_exit_waits_for_launch_handler_before_single_upload(self):
        with tempfile.TemporaryDirectory() as directory:
            uploader=self.uploader(directory);uploader.process=Mock();uploader.process.poll.return_value=-1;uploader.launch_outcome.clear()
            calls=[]
            def wait(_):
                self.assertFalse(calls);uploader.thread=Mock();uploader.launch_failed('result-missing');return False
            def send(revision,data):
                calls.append((revision,json.loads(gzip.decompress(data).decode().splitlines()[0])));return True,200
            with patch.object(uploader.closed,'wait',side_effect=wait),patch.object(uploader,'send',side_effect=send):uploader._run()
            self.assertEqual(len(calls),1);self.assertEqual(calls[0][1]['launchFailure'],'result-missing')

    def test_successful_startup_releases_gate_without_additional_requests(self):
        with tempfile.TemporaryDirectory() as directory:
            uploader=self.uploader(directory);uploader.launch_outcome.clear();uploader.launch_succeeded()
            self.assertTrue(uploader.launch_outcome.is_set())
            self.assertEqual(self.run_upload(uploader,[None,None,0]),[])
            self.assertEqual(uploader.attempts,0)

if __name__=='__main__':unittest.main()
