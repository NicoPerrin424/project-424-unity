import gzip
import hashlib
import json
from pathlib import Path
import tempfile
import time
import unittest
from unittest.mock import patch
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

if __name__=='__main__':unittest.main()
