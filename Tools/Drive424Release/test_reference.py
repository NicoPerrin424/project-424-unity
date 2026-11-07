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
                self.assertEqual(call(query,data,binary=True),(200,{'reference':True}))
                self.assertEqual(call('',json.dumps({'action':'cache','track':'nordschleife'})),(200,{'reference':True}))
                server.app=Mock();server.app.poll.return_value=None
                self.assertEqual(call(query,data,binary=True)[0],400)
                server.app=None
                self.assertEqual(call('',json.dumps({'action':'clear','track':'nordschleife'})),(200,{'reference':False}))
            finally:server.shutdown();server.server_close();thread.join(timeout=3)
