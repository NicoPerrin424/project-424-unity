import base64
import json
import socket
import struct
import time
import unittest
from pair_session import PairHandoff, validate_pair

class PairSessionTests(unittest.TestCase):
    def value(self):
        return dict(serverTime=int(time.time()*1000), version=1, protocol='D4P1', accountUid='driver', sessionId='a'*32, slot=1,
            trackId='le-mans', host='34.153.161.55', port=42486, expiresAt=int(time.time()*1000)+60000,
            ticket=base64.b64encode(b't'*128).decode(), key=base64.b64encode(b'k'*32).decode())

    def test_spa_admission_keeps_owner_circuit_and_endpoint_checks(self):
        value = dict(self.value(), trackId='spa-francorchamps')
        self.assertEqual(validate_pair(value, 'driver', 'spa-francorchamps'), value)
        for owner, track in [('other', 'spa-francorchamps'), ('driver', 'le-mans')]:
            with self.subTest(owner=owner, track=track), self.assertRaises(ValueError):
                validate_pair(value, owner, track)
        with self.assertRaises(ValueError):
            validate_pair(dict(value, host='127.0.0.1'), 'driver', 'spa-francorchamps')

    def test_autopilot_grant_handoff_is_optional_and_bounded(self):
        now = time.time() * 1000
        admission = dict(serverTime=int(time.time()*1000), version=1, protocol='D4P1', accountUid='driver', sessionId='a'*32,
                         slot=0, trackId='le-mans', host='34.153.161.55', port=42486,
                         expiresAt=int(now)+60000, key=base64.b64encode(bytes(32)).decode(),
                         ticket=base64.b64encode(bytes(64)).decode())
        grant = 'A'*342+'=='
        self.assertEqual(validate_pair(dict(admission, autopilotGrant=grant), 'driver', 'le-mans', now)['autopilotGrant'], grant)
        for invalid in [True, '', 'A'*345, {'admin': True}]:
            with self.assertRaises(ValueError):
                validate_pair(dict(admission, autopilotGrant=invalid), 'driver', 'le-mans', now)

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
                self.assertLessEqual(length,4096);decoded=json.loads(reader.read(length));self.assertGreaterEqual(decoded.pop('serverTime'),value['serverTime']);self.assertEqual(decoded,{k:v for k,v in value.items() if k!='serverTime'})
            handoff.thread.join(timeout=1)
            self.assertTrue(handoff.delivered);self.assertEqual(handoff.payload,b'')
            with self.assertRaises(OSError):socket.create_connection(('127.0.0.1',handoff.port),timeout=.2)
        finally:handoff.close()
        self.assertFalse(handoff.thread.is_alive());self.assertEqual(handoff.nonce,'')

    def test_live_session_accepts_all_ten_slots_and_rejects_an_eleventh(self):
        now = int(time.time()*1000)
        live = dict(self.value(), protocol='D4S1', leaseId='b'*32, issuedAt=now, expiresAt=now+120000)
        for slot in range(10):
            self.assertEqual(validate_pair(dict(live, slot=slot), 'driver', 'le-mans', now)['slot'], slot)
        for slot in (-1, 10, True, 9.5):
            with self.subTest(slot=slot), self.assertRaises(ValueError):
                validate_pair(dict(live, slot=slot), 'driver', 'le-mans', now)

    def test_retired_timing_grant_is_rejected_for_both_admissions(self):
        now = int(time.time()*1000)
        pair = self.value()
        live = dict(pair, protocol='D4S1', slot=4, leaseId='b'*32, issuedAt=now, expiresAt=now+120000)
        grant = str(now+60000) + '.' + base64.b64encode(bytes(256)).decode()
        for admission in (pair,live):
            self.assertEqual(validate_pair(admission, 'driver', 'le-mans', now), admission)
            with self.assertRaises(ValueError):
                validate_pair(dict(admission, timingCaptureGrant=grant), 'driver', 'le-mans', now)

    def test_recovery_is_live_only_and_cannot_extend_the_original_permission(self):
        now = int(time.time()*1000)
        live = dict(self.value(), protocol='D4S1', leaseId='b'*32, issuedAt=now, expiresAt=now+120000)
        permission = dict(version=1, id='c'*32, token='A'*100, expiresAt=live['expiresAt'])
        value = dict(live, recovery=permission)
        self.assertEqual(validate_pair(value, 'driver', 'le-mans', now), value)
        for patch in [dict(version=True), dict(id='x'), dict(token='short'),
                      dict(expiresAt=live['expiresAt']+1), dict(extra=True)]:
            with self.subTest(patch=patch), self.assertRaises(ValueError):
                validate_pair(dict(live, recovery=dict(permission, **patch)), 'driver', 'le-mans', now)
        with self.assertRaises(ValueError):
            validate_pair(dict(self.value(), recovery=permission), 'driver', 'le-mans', now)

    def test_cancel_closes_idle_handoff_and_erases_capabilities(self):
        handoff=PairHandoff(self.value(),'driver','le-mans');handoff.close()
        self.assertFalse(handoff.thread.is_alive());self.assertEqual(handoff.payload,b'');self.assertFalse(handoff.delivered)

if __name__=='__main__':unittest.main()


class RecordingPermissionTests(unittest.TestCase):
    def test_replay_permission_is_circuit_owner_and_endpoint_scoped(self):
        from pair_session import validate_replay
        import time
        value={'serverTime':int(time.time()*1000),'version':1,'accountUid':'driver','trackId':'silverstone','token':'signed.permission',
               'expiresAt':int(time.time()*1000)+60000,
               'indexUrl':'https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex',
               'chunkUrl':'https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk'}
        self.assertEqual(validate_replay(value,'driver','silverstone'),value)
        for field,replacement in [('accountUid','other'),('trackId','le-mans'),('chunkUrl','https://example.com'),('expiresAt',0)]:
            changed=dict(value);changed[field]=replacement
            with self.assertRaises(ValueError):validate_replay(changed,'driver','silverstone')

class ServerTimeTests(unittest.TestCase):
    def test_launch_and_replay_never_read_the_computer_calendar(self):
        from unittest.mock import patch
        from pair_session import validate_replay
        now=1800000000000
        pair=dict(PairSessionTests().value(),serverTime=now,issuedAt=now,expiresAt=now+28800000)
        replay=dict(version=1,accountUid='driver',trackId='silverstone',token='signed.permission',
                    serverTime=now,expiresAt=now+28800000,
                    indexUrl='https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex',
                    chunkUrl='https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk')
        with patch('pair_session.time.time',side_effect=AssertionError('Device calendar used')):
            self.assertEqual(validate_pair(pair,'driver','le-mans'),pair)
            self.assertEqual(validate_replay(replay,'driver','silverstone'),replay)
            for invalid in [0,-1,True,None]:
                with self.assertRaises(ValueError):validate_pair(dict(pair,serverTime=invalid),'driver','le-mans')
                with self.assertRaises(ValueError):validate_replay(dict(replay,serverTime=invalid),'driver','silverstone')
