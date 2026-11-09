import base64
import hashlib
import json
from pathlib import Path
import tempfile
import time
import unittest
from echo_session import validate_echo, echo_arguments

class EchoTests(unittest.TestCase):
    def sample(self):
        return dict(version=1, accountUid='admin', trackId='le-mans', host='34.89.1.2', port=42486,
                    expiresAt=int(time.time()*1000)+60000, ticket=base64.b64encode(bytes(100)).decode(), key=base64.b64encode(bytes(32)).decode())
    def test_owner_track_and_capability_bounds(self):
        value=self.sample()
        self.assertEqual(validate_echo(value,'admin','le-mans'),value)
        for key, replacement in [('accountUid','other'),('trackId','silverstone'),('port',80),('host','127.0.0.1'),('expiresAt',1),('key','bad'),('ticket','bad'),('version',True)]:
            with self.subTest(key=key), self.assertRaises(ValueError):validate_echo(dict(value,**{key:replacement}),'admin','le-mans')
        with self.assertRaises(ValueError):validate_echo(dict(value, perrinnAdmin=True),'admin','le-mans')
    def test_private_snapshot_and_hash_are_exact(self):
        with tempfile.TemporaryDirectory() as directory:
            root=Path(directory); value=self.sample(); args=echo_arguments(root,value,'admin','le-mans')
            path=Path(args[1]); self.assertEqual(path.stat().st_mode & 0o777,0o600)
            self.assertEqual(json.loads(path.read_bytes()),value)
            self.assertEqual(hashlib.sha256(path.read_bytes()).hexdigest(),args[-1])
            self.assertEqual(echo_arguments(root,None,'admin','le-mans'),[])

if __name__=='__main__':unittest.main()
