import base64
import json
import socket
import struct
import time
import unittest
from pair_session import PairHandoff, validate_pair

class PairSessionTests(unittest.TestCase):
    def value(self):
        return dict(version=1, protocol='D4P1', accountUid='driver', sessionId='a'*32, slot=1,
            trackId='le-mans', host='34.153.161.55', port=42486, expiresAt=int(time.time()*1000)+60000,
            ticket=base64.b64encode(b't'*128).decode(), key=base64.b64encode(b'k'*32).decode())

    def test_only_bound_account_circuit_endpoint_and_fresh_bounded_capabilities(self):
        self.assertEqual(validate_pair(self.value(),'driver','le-mans')['slot'],1)
        for patch in [{'accountUid':'other'}, {'trackId':'silverstone'}, {'host':'127.0.0.1'}, {'port':1},
                      {'expiresAt':0}, {'expiresAt':int(time.time()*1000)+700000}, {'key':'bad'},
                      {'ticket':'A'*2000}, {'version':True}, {'slot':True}, {'sessionId':12}, {'extra':'field'}]:
            value=self.value();value.update(patch)
            with self.subTest(patch=patch),self.assertRaises(ValueError):validate_pair(value,'driver','le-mans')

    def test_eight_hour_issue_time_survives_handoff_validation_and_legacy_remains_bounded(self):
        now = 1800000000000
        value = dict(self.value(), issuedAt=now, expiresAt=now+28800000)
        self.assertEqual(validate_pair(value, 'driver', 'le-mans', now), value)
        self.assertEqual(validate_pair(value, 'driver', 'le-mans', now+28799999), value)
        one_hour = dict(value, expiresAt=now+3600000)
        self.assertEqual(validate_pair(one_hour, 'driver', 'le-mans', now), one_hour)
        for patch in [dict(issuedAt=None), dict(issuedAt=True), dict(issuedAt=now+1),
                      dict(expiresAt=now+28800001)]:
            with self.subTest(patch=patch), self.assertRaises(ValueError):
                validate_pair(dict(value, **patch), 'driver', 'le-mans', now)
        with self.assertRaises(ValueError): validate_pair(value, 'driver', 'le-mans', now+28800000)
        del value['issuedAt']
        with self.assertRaises(ValueError): validate_pair(value, 'driver', 'le-mans', now)
        value['expiresAt'] = now+600000
        self.assertEqual(validate_pair(value, 'driver', 'le-mans', now), value)

    def test_optional_driver_presentation_is_bounded_and_never_an_admission_field(self):
        value = self.value()
        value['remoteDriver'] = dict(accountUid='other', displayName='Alex Driver', avatarUrl='https://storage.googleapis.com/project/photo.png')
        self.assertEqual(validate_pair(value, 'driver', 'le-mans')['remoteDriver']['displayName'], 'Alex Driver')
        value['remoteDriver']['colourId'] = 'sage'
        self.assertEqual(validate_pair(value, 'driver', 'le-mans')['remoteDriver']['colourId'], 'sage')
        for patch in [dict(colourId='neon'), dict(colourId=None), dict(colourId=True), dict(accountUid='driver'), dict(displayName='x'*101), dict(displayName='bad\nname'),
                      dict(avatarUrl='https://localhost/photo'), dict(avatarUrl='http://storage.googleapis.com/a'), dict(extra='field')]:
            bad = dict(value, remoteDriver=dict(value['remoteDriver'], **patch))
            with self.subTest(patch=patch), self.assertRaises(ValueError): validate_pair(bad, 'driver', 'le-mans')

    def test_handoff_requires_exact_nonce_and_delivers_once_without_files_or_arguments(self):
        issued=int(time.time()*1000)
        value=dict(self.value(), issuedAt=issued, expiresAt=issued+28800000, remoteDriver=dict(accountUid='other', displayName='Alex', avatarUrl='', colourId='blue'));handoff=PairHandoff(value,'driver','le-mans')
        try:
            environment=handoff.environment()
            self.assertNotIn(value['ticket'],str(environment));self.assertNotIn(value['key'],str(environment))
            with socket.create_connection(('127.0.0.1',handoff.port),timeout=1) as client:
                client.sendall(b'x'*64+b'\n');self.assertEqual(client.recv(1),b'')
            with socket.create_connection(('127.0.0.1',handoff.port),timeout=1) as client:
                client.sendall((environment['DRIVE424_PAIR_NONCE']+'\n').encode())
                reader=client.makefile('rb');length=struct.unpack('!I',reader.read(4))[0]
                self.assertLessEqual(length,4096);self.assertEqual(json.loads(reader.read(length)),value)
            handoff.thread.join(timeout=1)
            self.assertTrue(handoff.delivered);self.assertEqual(handoff.payload,b'')
            with self.assertRaises(OSError):socket.create_connection(('127.0.0.1',handoff.port),timeout=.2)
        finally:handoff.close()
        self.assertFalse(handoff.thread.is_alive());self.assertEqual(handoff.nonce,'')

    def test_optional_timing_permission_preserves_handoff_bounds(self):
        grant = '1800000000000.' + base64.b64encode(bytes(256)).decode()
        value = dict(self.value(), timingCaptureGrant=grant)
        handoff = PairHandoff(value, 'driver', 'le-mans')
        try:
            self.assertLessEqual(len(handoff.payload), 4096)
            self.assertEqual(json.loads(handoff.payload)['timingCaptureGrant'], grant)
            self.assertNotIn(grant, str(handoff.environment()))
        finally:
            handoff.close()
        for bad in (True, grant + 'A', 'bad'):
            with self.assertRaises(ValueError):
                validate_pair(dict(value, timingCaptureGrant=bad), 'driver', 'le-mans')

    def test_live_timing_permission_is_optional_and_preserved_in_memory(self):
        now = int(time.time()*1000)
        grant = str(now+60000) + '.' + base64.b64encode(bytes(256)).decode()
        live = dict(self.value(), protocol='D4S1', slot=4, leaseId='b'*32, issuedAt=now, expiresAt=now+120000)
        self.assertNotIn('timingCaptureGrant', validate_pair(live, 'driver', 'le-mans', now))
        handoff = PairHandoff(dict(live, timingCaptureGrant=grant), 'driver', 'le-mans')
        try:
            self.assertLessEqual(len(handoff.payload), 4096)
            self.assertEqual(json.loads(handoff.payload)['timingCaptureGrant'], grant)
            self.assertNotIn(grant, str(handoff.environment()))
        finally:
            handoff.close()
        with self.assertRaises(ValueError):
            validate_pair(dict(live, timingCaptureGrant='bad'), 'driver', 'le-mans', now)

    def test_cancel_closes_idle_handoff_and_erases_capabilities(self):
        handoff=PairHandoff(self.value(),'driver','le-mans');handoff.close()
        self.assertFalse(handoff.thread.is_alive());self.assertEqual(handoff.payload,b'');self.assertFalse(handoff.delivered)

if __name__=='__main__':unittest.main()
