"""Memory-only, one-player P-key relay. No audio, cloud access or keyboard hooks."""
import collections
import hmac
import secrets
import socket
import struct
import threading
import time
from local_clock import milliseconds


class GameRadio:
    PACKET = struct.Struct('<4s32sIBd')
    MAX_PACKETS = 144000  # 20-minute connection: <=120 accepted packets/second.

    def __init__(self, owner):
        self.owner = owner
        self.key = secrets.token_bytes(32)
        self.session = secrets.token_hex(16)
        self.socket = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.socket.bind(('127.0.0.1', 0))
        self.socket.settimeout(.1)
        self.port = self.socket.getsockname()[1]
        self.lock = threading.Condition()
        self.closed = False
        self.armed = False
        self.events = collections.deque()
        self.sequence = -1
        self.state = 2
        self.last_seen = 0
        self.neutral = False
        self.packets = 0
        self.until = time.monotonic() + 1200
        self.thread = threading.Thread(target=self._receive, daemon=True)
        self.thread.start()

    def environment(self):
        return {'DRIVE424_RADIO_PORT': str(self.port), 'DRIVE424_RADIO_KEY': self.key.hex()}

    def _receive(self):
        while not self.closed and time.monotonic() < self.until:
            try:
                packet, address = self.socket.recvfrom(self.PACKET.size + 1)
            except socket.timeout:
                continue
            except OSError:
                break
            self.packets += 1
            if self.packets > self.MAX_PACKETS:
                break
            if address[0] != '127.0.0.1' or len(packet) != self.PACKET.size:
                continue
            magic, key, sequence, state, at = self.PACKET.unpack(packet)
            if magic != b'D4R2' or not hmac.compare_digest(key, self.key) or state > 2:
                continue
            if not abs(milliseconds() - at) < 1500:
                continue
            with self.lock:
                if sequence <= self.sequence:
                    continue
                previous = self.state
                self.sequence, self.state, self.last_seen = sequence, state, time.monotonic()
                if state == 0:
                    self.neutral = True
                if self.armed and state != previous:
                    if state == 2:
                        self.neutral = False
                    if state != 1 or self.neutral:
                        if len(self.events) >= 16:
                            self.armed = False
                            self.events.clear()
                        else:
                            self.events.append({'sequence': sequence, 'state': state, 'at': at})
                    self.lock.notify_all()
        with self.lock:
            self.closed = True
            self.armed = False
            self.lock.notify_all()

    def enable(self):
        with self.lock:
            if self.sequence < 0 or self.closed or time.monotonic() >= self.until or time.monotonic() - self.last_seen > 1.5:
                raise ValueError('Game radio unavailable.')
            self.session = secrets.token_hex(16)
            self.armed = True
            self.events.clear()
            self.neutral = self.state == 0
            return {'version': 2, 'session': self.session, 'monotonicMs': milliseconds()}

    def disable(self):
        with self.lock:
            self.armed = False
            self.neutral = False
            self.events.clear()
            self.lock.notify_all()

    def wait(self, session, alive, cancelled=lambda: False):
        deadline = time.monotonic() + 20
        with self.lock:
            while True:
                if session != self.session:
                    return {'version': 2, 'session': session, 'ended': True, 'events': []}
                if (self.closed or not self.armed or not alive() or cancelled()
                        or time.monotonic() >= self.until or time.monotonic() - self.last_seen > 1.5):
                    self.armed = False
                    self.events.clear()
                    return {'version': 2, 'session': self.session, 'ended': True, 'events': []}
                if self.events:
                    events = list(self.events)
                    self.events.clear()
                    return {'version': 2, 'session': self.session, 'events': events}
                if time.monotonic() >= deadline:
                    return {'version': 2, 'session': self.session, 'events': []}
                self.lock.wait(.1)

    def close(self):
        self.closed = True
        self.disable()
        self.socket.close()
        if threading.current_thread() is not self.thread:
            self.thread.join(timeout=.3)
