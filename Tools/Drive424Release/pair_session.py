"""One-use, memory-only handoff to the owned player. Never logs capabilities."""
import base64
import hmac
import json
import math
import os
import re
import secrets
import socket
import struct
import threading
import time


def validate_pair(value, owner, track, now=None):
    now = value.get('serverTime') if now is None and isinstance(value, dict) else now
    if isinstance(now, bool) or not isinstance(now, (int, float)) or not math.isfinite(now) or now <= 0:raise ValueError('Driving server time unavailable.')
    fields = {'version', 'protocol', 'accountUid', 'sessionId', 'slot', 'trackId', 'host', 'port', 'expiresAt', 'ticket', 'key'}
    live = isinstance(value, dict) and value.get('protocol') == 'D4S1'
    optional = {'serverTime', 'autopilotGrant'} | (set() if live else {'remoteDriver', 'issuedAt'})
    if live:
        fields |= {'leaseId', 'issuedAt'}
        optional.add('recovery')
    if not isinstance(value, dict) or set(value) - optional != fields:
        raise ValueError('Invalid driving session.')
    if type(value['version']) is not int or value['version'] != 1 or value['protocol'] not in ('D4P1', 'D4S1') or value['accountUid'] != owner or not owner:
        raise ValueError('Driving session account mismatch.')
    if value['trackId'] != track or track not in ('nordschleife', 'silverstone', 'le-mans', 'spa-francorchamps') or not isinstance(value['sessionId'],str) or not re.fullmatch('[a-f0-9]{32}', value['sessionId']):
        raise ValueError('Driving session circuit mismatch.')
    if type(value['slot']) is not int or value['slot'] not in range(10 if live else 2) or value['host'] != '34.153.161.55' or type(value['port']) is not int or value['port'] != 42486:
        raise ValueError('Invalid driving session endpoint.')
    expiry = value['expiresAt']
    if type(expiry) is not int or not math.isfinite(expiry) or not now < expiry <= now + 28800000:
        raise ValueError('Driving session expired.')
    issued = value.get('issuedAt')
    if live and (not isinstance(value['leaseId'], str) or not re.fullmatch('[a-f0-9]{32}', value['leaseId'])
                 or type(issued) is not int or issued > now + 5000 or not 0 < expiry - issued <= 28800000):
        raise ValueError('Invalid driving session lease.')
    if not live and (('issuedAt' not in value and expiry > now + 600000) or ('issuedAt' in value and (
            type(issued) is not int or issued > now + 5000 or expiry - issued not in (3600000, 28800000)))):
        raise ValueError('Invalid driving session issue time.')
    for name, maximum in [('key', 32), ('ticket', 512 if live else 896)]:
        text = value[name]
        if not isinstance(text, str) or len(text) > 1200:
            raise ValueError('Invalid driving session capability.')
        try:
            raw = base64.b64decode(text, validate=True)
        except (ValueError, TypeError):
            raise ValueError('Invalid driving session capability.') from None
        if base64.b64encode(raw).decode() != text or (len(raw) != 32 if name == 'key' else not 40 <= len(raw) <= maximum):
            raise ValueError('Invalid driving session capability.')
    if 'recovery' in value:
        recovery = value['recovery']
        if (not live or not isinstance(recovery, dict) or set(recovery) != {'version','id','token','expiresAt'}
                or type(recovery['version']) is not int or recovery['version'] != 1
                or not isinstance(recovery['id'], str) or not re.fullmatch('[a-f0-9]{32}', recovery['id'])
                or not isinstance(recovery['token'], str) or not re.fullmatch('[A-Za-z0-9_-]{80,1024}', recovery['token'])
                or type(recovery['expiresAt']) is not int or recovery['expiresAt'] != expiry):
            raise ValueError('Invalid automatic session recovery permission.')
    if 'autopilotGrant' in value and (not isinstance(value['autopilotGrant'], str)
            or not re.fullmatch(r'[A-Za-z0-9+/]{342}==', value['autopilotGrant'])):
        raise ValueError('Invalid autopilot permission.')
    if 'remoteDriver' in value:
        driver = value['remoteDriver']
        if not isinstance(driver, dict) or set(driver) - {'colourId'} != {'accountUid', 'displayName', 'avatarUrl'}:
            raise ValueError('Invalid driver presentation.')
        if 'colourId' in driver and driver['colourId'] not in ('white', 'silver', 'blue', 'teal', 'sage', 'gold', 'sand', 'coral', 'lilac', 'graphite', 'midnight-blue', 'racing-green', 'deep-teal', 'burnt-copper', 'petrol-blue'):
            raise ValueError('Invalid driver colour.')
        uid, name, avatar = driver['accountUid'], driver['displayName'], driver['avatarUrl']
        from urllib.parse import urlsplit
        if not isinstance(uid, str) or not re.fullmatch('[A-Za-z0-9_-]{1,128}', uid) or uid == owner:
            raise ValueError('Invalid driver presentation.')
        if not isinstance(name, str) or not 1 <= len(name) <= 100 or any(ord(c) < 32 or 127 <= ord(c) <= 159 or c in '\u2028\u2029' for c in name):
            raise ValueError('Invalid driver presentation.')
        if not isinstance(avatar, str) or len(avatar) > 2048:
            raise ValueError('Invalid driver avatar.')
        if avatar:
            url = urlsplit(avatar)
            if url.scheme != 'https' or url.hostname not in ('firebasestorage.googleapis.com', 'storage.googleapis.com') or url.port or url.username or url.password:
                raise ValueError('Invalid driver avatar.')
    return dict(value)


class PairHandoff:
    def __init__(self, value, owner, track, validator=validate_pair):
        validated = validator(value, owner, track)
        self.server_time = validated['serverTime']
        self.received_at = time.monotonic()
        self.payload = json.dumps(validated, separators=(',', ':')).encode()
        if len(self.payload) > 4096:
            raise ValueError('Driving session exceeds its limit.')
        self.nonce = secrets.token_hex(32)
        self.socket = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        self.socket.bind(('127.0.0.1', 0))
        self.socket.listen(1)
        self.socket.settimeout(.25)
        self.port = self.socket.getsockname()[1]
        self.stopped = threading.Event()
        self.delivered = False
        self.thread = threading.Thread(target=self._serve, daemon=True)
        self.thread.start()

    def environment(self):
        return dict(os.environ, DRIVE424_PAIR_PORT=str(self.port), DRIVE424_PAIR_NONCE=self.nonce)

    def _serve(self):
        deadline = time.monotonic() + 180
        try:
            for _ in range(16):
                while not self.stopped.is_set() and time.monotonic() < deadline:
                    try:
                        connection, _ = self.socket.accept()
                        break
                    except socket.timeout:
                        continue
                else:
                    return
                with connection:
                    connection.settimeout(1)
                    try:
                        request = bytearray()
                        header_deadline = min(deadline, time.monotonic() + 1)
                        while len(request) < 65:
                            remaining = header_deadline - time.monotonic()
                            if self.stopped.is_set() or remaining <= 0:return
                            connection.settimeout(remaining)
                            chunk = connection.recv(65 - len(request))
                            if not chunk:
                                break
                            request.extend(chunk)
                        if self.stopped.is_set():return
                        if not hmac.compare_digest(bytes(request), (self.nonce + '\n').encode()):
                            continue
                        value = json.loads(self.payload)
                        value['serverTime'] = self.server_time + math.ceil((time.monotonic() - self.received_at) * 1000)
                        if value['expiresAt'] <= value['serverTime']:return
                        payload = json.dumps(value, separators=(',', ':')).encode()
                        connection.sendall(struct.pack('!I', len(payload)) + payload)
                        self.delivered = True
                        return
                    except OSError:
                        continue
        except OSError:
            pass
        finally:
            self.payload = b''
            self.socket.close()

    def close(self):
        self.stopped.set()
        self.socket.close()
        if self.thread is not threading.current_thread():
            self.thread.join(timeout=1.5)
        self.payload = b''
        self.nonce = ''


def validate_replay(value, owner, track):
    origin = 'https://us-central1-perrinn-d5fc1.cloudfunctions.net/'
    fields = {'version','accountUid','trackId','token','expiresAt','indexUrl','chunkUrl','serverTime'}
    now = value.get('serverTime') if isinstance(value, dict) else None
    if (type(now) is not int or now <= 0 or not isinstance(value,dict) or set(value) != fields or value['version'] != 1
            or value['accountUid'] != owner or value['trackId'] != track
            or track not in ('nordschleife','silverstone','le-mans','spa-francorchamps')
            or type(value['expiresAt']) is not int or not now < value['expiresAt'] <= now + 28805000
            or not isinstance(value['token'],str) or not re.fullmatch('[A-Za-z0-9_.-]{1,1024}',value['token'])
            or value['indexUrl'] != origin + 'getDrive424RecordingIndex'
            or value['chunkUrl'] != origin + 'getDrive424RecordingChunk'):
        raise ValueError('Invalid replay permission.')
    return dict(value)


class ReplayHandoff(PairHandoff):
    def __init__(self,value,owner,track):
        super().__init__(value,owner,track,validate_replay)

    def environment(self):
        return dict(os.environ, DRIVE424_REPLAY_PORT=str(self.port), DRIVE424_REPLAY_NONCE=self.nonce)
