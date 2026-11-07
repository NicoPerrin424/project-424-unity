import hashlib
import json
import struct
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from reference_store import ReferenceStore

class ReferenceTests(unittest.TestCase):
    def package(self,competition='a'*64):
        lap={'competitionId':competition,'trackId':'nordschleife','setupFingerprint':'b'*64,'count':2,'frequency':1,'lapTime':1,
             'completed':True,'valid':True,'eligible':True,'officialSetupOnly':True,'autopilotUsed':False,'ideal':False}
        header=json.dumps({'schemaVersion':1,'stride':15,'recording':lap}).encode()
        return b'D424LAP1'+struct.pack('<I',len(header))+header+struct.pack('<30f',*([0]*15+[1]+[0]*14))
    def test_cache_identity_integrity_clear_and_selection(self):
        with tempfile.TemporaryDirectory() as directory:
            store=SimpleNamespace(root=Path(directory),config={'track':'nordschleife','competition':{'id':'a'*64,'setupFingerprint':'b'*64}})
            ref=ReferenceStore(store);self.assertFalse(ref.select_cache());self.assertEqual(ref.launch_arguments(),['-drive424Reference','none'])
            data=self.package();ref.save(data,hashlib.sha256(data).hexdigest());self.assertTrue(ref.selected)
            self.assertTrue(ref.select_cache());self.assertEqual(ref.launch_arguments()[1],str(ref.path))
            ref.path.write_bytes(data[:-1]);self.assertFalse(ref.select_cache())
            with self.assertRaises(ValueError):ref.save(self.package('c'*64),'d'*64)
            ref.clear();self.assertFalse(ref.path.exists());self.assertFalse(ref.selected)

if __name__=='__main__':unittest.main()

class ReferenceApiTests(unittest.TestCase):
    def test_authenticated_transfer_selects_cache_and_rejects_changes_while_running(self):
        import http.client
        import threading
        from unittest.mock import Mock
        from serve import Connection
        with tempfile.TemporaryDirectory() as directory:
            root=Path(directory)
            config={'bucket':'fixture','prefix':'drive-424/releases/nordschleife/'+'a'*20+'/StandaloneOSX',
                'id':'a'*20,'track':'nordschleife','platform':'macos','version':1,
                'files':{'v1/catalog.json':{'size':2,'sha256':hashlib.sha256(b'{}').hexdigest()}}}
            (root/'release.json').write_text(json.dumps(config))
            server=Connection(root,data=root/'Data',confirm=lambda *_:True,port=0)
            server.store.config['competition']={'id':'a'*64,'setupFingerprint':'b'*64}
            server.token='synthetic';server.origin='http://localhost:4200';server.expires=10**20
            thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
            def call(path,data,token='synthetic',binary=False):
                connection=http.client.HTTPConnection('127.0.0.1',server.server_address[1],timeout=5)
                try:
                    connection.request('POST','/api/reference'+path,data,{'Origin':server.origin,'Authorization':'Bearer '+token,'Content-Type':'application/octet-stream' if binary else 'application/json'})
                    response=connection.getresponse();return response.status,json.loads(response.read())
                finally:connection.close()
            try:
                data=ReferenceTests().package();query='?track=nordschleife&sha256='+hashlib.sha256(data).hexdigest()
                self.assertEqual(call(query,data,token='bad',binary=True)[0],401)
                self.assertEqual(call(query,data,binary=True),(200,{'reference':True,'referenceHash':hashlib.sha256(data).hexdigest()}))
                self.assertTrue(call('',json.dumps({'action':'cache','track':'nordschleife'}))[1]['reference'])
                server.app=Mock();server.app.poll.return_value=None
                self.assertEqual(call(query,data,binary=True)[0],400)
                server.app=None
                self.assertFalse(call('',json.dumps({'action':'clear','track':'nordschleife'}))[1]['reference'])
            finally:server.shutdown();server.server_close();thread.join(timeout=3)

class FallbackReferenceTests(unittest.TestCase):
    def source(self, payload, format='telemetry-v1', duration=1):
        header={'targetCompetitionId':'a'*64,'trackId':'nordschleife','competitionId':'c'*64,'assetId':'d'*64,
                'packageSha256':hashlib.sha256(payload).hexdigest(),'size':len(payload),'lapTime':duration,'compatible':False,'format':format}
        text=json.dumps(header).encode()
        return b'D424SRC1'+struct.pack('<I',len(text))+text+payload

    def test_old_telemetry_is_reference_only_and_cache_is_bound_to_target(self):
        from reference_fallback import unpack
        with tempfile.TemporaryDirectory() as directory:
            store=SimpleNamespace(root=Path(directory),config={'track':'nordschleife','competition':{'id':'a'*64,'setupFingerprint':'b'*64}})
            ref=ReferenceStore(store);source=ReferenceTests().package('c'*64);data=self.source(source)
            digest=ref.save(data,hashlib.sha256(data).hexdigest())
            self.assertEqual(digest,hashlib.sha256(ref.path.read_bytes()).hexdigest())
            header,rows=unpack(ref.path.read_bytes(),b'D424REF1')
            self.assertEqual(header['source']['competitionId'],'c'*64);self.assertEqual(header['targetCompetitionId'],'a'*64)
            self.assertTrue(ref.select_cache());store.config['competition']['id']='f'*64;self.assertFalse(ref.select_cache())
            self.assertEqual(ref.launch_arguments(),['-drive424Reference','none'])

    def test_legacy_quaternion_and_percentage_controls_are_preserved_without_claiming_human_eligibility(self):
        from reference_fallback import convert,unpack
        sample='''  - speed: 10
    position: {x: 1, y: 2, z: 3}
    rotation: {x: 0, y: 0, z: 0, w: 1}
    gear: 1
    steeringAngle: 2
    throttle: 50
    brake: 25
    drsPosition: 75
    liftAndCoast: 0'''
        source=('  lapTime: 1\n  frequency: 1\n  samples:\n'+sample+'\n'+sample+'\n').encode()
        data=self.source(source,'unity-recorded-lap-yaml');config={'track':'nordschleife','competition':{'id':'a'*64}}
        converted=convert(data,config);header,rows=unpack(converted,b'D424REF1');first=struct.unpack_from('<16f',rows)
        self.assertEqual(first[6:10],(0,0,0,1));self.assertEqual(first[12:15],(50,25,75))
        self.assertNotIn('eligible',header);self.assertEqual(header['source']['format'],'unity-recorded-lap-yaml')
        with self.assertRaises(ValueError):convert(data,{'track':'silverstone','competition':{'id':'a'*64}})
        invalid=source.replace(b'throttle: 50',b'throttle: 150')
        with self.assertRaises(ValueError):convert(self.source(invalid,'unity-recorded-lap-yaml'),config)
