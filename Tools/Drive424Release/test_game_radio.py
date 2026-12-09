import http.client
import json
import socket
import threading
import time
import unittest
from unittest.mock import patch
from local_clock import milliseconds
from game_radio import GameRadio


class GameRadioTests(unittest.TestCase):
    def setUp(self):
        self.radio=GameRadio('alice');self.sender=socket.socket(socket.AF_INET,socket.SOCK_DGRAM);self.sequence=0
    def tearDown(self):self.radio.close();self.sender.close()
    def send(self,state,key=None,sequence=None,at=None):
        self.sequence+=1
        value=self.sequence if sequence is None else sequence
        self.sender.sendto(GameRadio.PACKET.pack(b'D4R2',key or self.radio.key,value,state,at or milliseconds()),('127.0.0.1',self.radio.port))
        if key is None and sequence is None and at is None:
            until=time.monotonic()+1
            while self.radio.sequence<value and time.monotonic()<until and not self.radio.closed:
                time.sleep(.002)
            self.assertEqual(self.radio.sequence,value)
    def test_explicit_enable_needs_live_player_and_preserves_edges(self):
        with self.assertRaises(ValueError):self.radio.enable()
        self.send(0);session=self.radio.enable()['session'];self.send(1);self.send(0)
        result=self.radio.wait(session,lambda:True)
        self.assertEqual([event['state'] for event in result['events']],[1,0])
        self.assertLess(result['events'][0]['at'],result['events'][1]['at'])
    def test_held_key_cannot_open_at_enable_and_repeat_heartbeats_are_not_presses(self):
        self.send(1);session=self.radio.enable()['session'];self.send(1)
        self.assertEqual(list(self.radio.events),[])
        self.send(0);self.send(0);self.send(1)
        self.assertEqual([e['state'] for e in self.radio.wait(session,lambda:True)['events']],[0,1])
    def test_bad_key_stale_packet_and_replayed_sequence_are_ignored(self):
        self.send(0);self.radio.enable();before=self.radio.sequence
        self.send(1,key=b'x'*32);self.send(1,at=milliseconds()-3000);self.send(1,sequence=before)
        self.send(0)
        self.assertEqual(self.radio.state,0);self.assertEqual(list(self.radio.events),[])
    def test_missing_heartbeat_process_loss_cancel_and_expiry_end_without_reopening(self):
        for reason in ('heartbeat','process','cancel','expiry'):
            self.send(0);self.radio.until=time.monotonic()+1200;session=self.radio.enable()['session']
            if reason=='heartbeat':self.radio.last_seen=time.monotonic()-2
            if reason=='expiry':self.radio.until=0
            self.assertTrue(self.radio.wait(session,lambda:reason!='process',lambda:reason=='cancel')['ended'])
            self.assertFalse(self.radio.armed)
    def test_focus_loss_is_an_explicit_cancel_and_overflow_fails_closed(self):
        self.send(0);session=self.radio.enable()['session'];self.send(1);self.send(2)
        self.assertEqual([e['state'] for e in self.radio.wait(session,lambda:True)['events']],[1,2])
        self.send(0)
        for i in range(18):self.send(1 if i%2==0 else 0)
        self.assertTrue(self.radio.wait(session,lambda:True)['ended']);self.assertFalse(self.radio.armed)
    def test_new_explicit_enable_invalidates_old_wait_without_disabling_new_session(self):
        self.send(0);old=self.radio.enable()['session'];new=self.radio.enable()['session']
        self.assertNotEqual(old,new);self.assertTrue(self.radio.wait(old,lambda:True)['ended']);self.assertTrue(self.radio.armed)

    def test_computer_calendar_changes_do_not_reject_current_packets(self):
        self.send(0)
        sample=self.radio.enable()
        self.assertEqual(sample['version'],2)
        self.assertLessEqual(abs(sample['monotonicMs']-milliseconds()),100)
        with patch('time.time',return_value=-86400000):self.send(1)
        with patch('time.time',return_value=864000000000):self.send(0)
        self.assertEqual([e['state'] for e in self.radio.wait(sample['session'],lambda:True)['events']],[1,0])


if __name__=='__main__':unittest.main()
