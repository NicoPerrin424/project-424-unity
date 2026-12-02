import json
from pathlib import Path
import tempfile
import unittest
from setup_mailbox import SetupMailbox

class SetupMailboxTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.mailbox=SetupMailbox(Path(self.temp.name),'driver')
        self.data=dict(version=1,accountUid='driver',sessionId=self.mailbox.session,id='a'*32,colourId='sage',carSetup=dict(
            schemaVersion=1,modelRevision=1,flap=2.5,brake=63,drive=50,regen=67,throttle=1.9,pedal=1,
            overrunTorque=-350,overrunBalance=12,hydraulicGain=100))
    def tearDown(self):self.temp.cleanup()
    def write(self):
        (self.mailbox.directory/'request.json').write_text(json.dumps(self.data))
    def test_explicit_valid_save_is_bound_cached_and_acknowledged_once(self):
        self.assertIsNone(self.mailbox.read());self.write();request=self.mailbox.read()
        self.assertEqual(request,self.data);self.assertIs(self.mailbox.read(),request)
        body=dict(op='ack',accountUid='driver',id=self.data['id'],state='saved')
        self.mailbox.acknowledge(body);self.assertIsNone(self.mailbox.read());self.mailbox.acknowledge(body)
        result=json.loads((self.mailbox.directory/'result.json').read_text());self.assertEqual(result['state'],'saved')
        with self.assertRaises(ValueError):self.mailbox.acknowledge(dict(body,accountUid='other'))
        with self.assertRaises(ValueError):self.mailbox.acknowledge(dict(body,id=[]))
    def test_wrong_account_session_unknown_fields_ranges_and_symlinks_fail(self):
        from copy import deepcopy
        original=deepcopy(self.data)
        for patch in [dict(accountUid='other'),dict(sessionId='b'*32),dict(extra=1),dict(colourId='unknown')]:
            self.data=dict(original,**patch);self.write()
            with self.assertRaises(ValueError):self.mailbox.read()
        self.data=deepcopy(original);self.data['carSetup']['throttle']=2.1;self.write()
        with self.assertRaises(ValueError):self.mailbox.read()
        path=self.mailbox.directory/'request.json';path.unlink();path.symlink_to(self.mailbox.directory/'context.json')
        with self.assertRaises((ValueError,OSError)):self.mailbox.read()
    def test_only_32_explicit_requests_per_process_are_accepted(self):
        for n in range(32):
            self.data['id']=format(n,'032x');self.write();self.assertIsNotNone(self.mailbox.read())
            self.mailbox.acknowledge(dict(op='ack',accountUid='driver',id=self.data['id'],state='failed'))
        self.data['id']='f'*32;self.write()
        with self.assertRaises(ValueError):self.mailbox.read()

    def test_background_wait_is_bounded_cancellable_and_returns_the_explicit_request(self):
        now=[0.0];sleeps=[]
        def sleep(seconds):sleeps.append(seconds);now[0]+=seconds
        result=self.mailbox.wait(lambda:False,lambda:True,lambda:True,timeout=99,clock=lambda:now[0],sleep=sleep)
        self.assertEqual(result,dict(request=None));self.assertEqual(sum(sleeps),25);self.assertLessEqual(len(sleeps),50)
        self.assertEqual(self.mailbox.wait(lambda:True,lambda:True,lambda:True),dict(request=None,ended=True))
        self.assertEqual(self.mailbox.wait(lambda:False,lambda:False,lambda:True),dict(request=None,ended=True))
        self.assertEqual(self.mailbox.wait(lambda:False,lambda:True,lambda:False),dict(request=None,ended=True))
        self.write();self.assertEqual(self.mailbox.wait(lambda:False,lambda:True,lambda:True)['request'],self.data)

    def test_default_updates_are_validated_atomic_idempotent_and_bounded(self):
        from setup_defaults import NUMBERS, validate_defaults
        value=dict(schemaVersion=1,modelRevision=1,revision='a'*64,colourId='white',values=[d['value'] for d in NUMBERS],overrideIds=[])
        self.mailbox.defaults(value)
        path=self.mailbox.directory/'defaults.json'
        self.assertEqual(json.loads(path.read_text()),value)
        self.mailbox.defaults(value);self.assertEqual(self.mailbox.default_updates,1)
        for patch in ({'overrideIds':['packPower']},{'overrideIds':['brake','brake']},{'revision':'wrong'},{'values':[1]},{'colourId':'neon'}):
            with self.assertRaises(ValueError):validate_defaults(dict(value,**patch))
        for index in range(2,65):self.mailbox.defaults(dict(value,revision=format(index,'064x')))
        with self.assertRaises(ValueError):self.mailbox.defaults(dict(value,revision='f'*64))
