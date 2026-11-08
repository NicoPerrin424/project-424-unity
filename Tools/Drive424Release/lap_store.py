"""Local recording provenance and bounded metadata discovery. No cloud credentials or uploads."""
from datetime import datetime, timezone, timedelta
import hashlib
import json
import math
import os
from pathlib import Path
import re
import stat
import time
import uuid

MAX_LAPS = 500
MAX_ENTRIES = 1500
MAX_METADATA = 32768
HEX = lambda value, count: isinstance(value, str) and bool(re.fullmatch('[a-f0-9]{'+str(count)+'}', value))


def account_uid(value):
    if not isinstance(value, str) or not re.fullmatch('[A-Za-z0-9_-]{1,128}', value) or value.startswith('perrinn-key-v1-'):
        raise ValueError('An original account identity is required.')
    return value


def competition_definition(value, track):
    fields = ('trackId', 'physicsRevision', 'setupRevision', 'geometryRevision', 'timingRevision', 'setupFingerprint')
    if not isinstance(value, dict) or value.get('schemaVersion') != 1 or value.get('trackId') != track:
        raise ValueError('Invalid competition definition.')
    if any(not isinstance(value.get(key), str) or not re.fullmatch('[A-Za-z0-9_-]{1,64}', value[key]) for key in fields[1:5]):
        raise ValueError('Invalid competition revision.')
    setup = value.get('setupJson')
    if not isinstance(setup, str) or len(setup.encode()) > 4096 or not HEX(value.get('setupFingerprint'), 64):
        raise ValueError('Invalid official setup.')
    if hashlib.sha256(setup.encode()).hexdigest() != value['setupFingerprint']:
        raise ValueError('Official setup fingerprint mismatch.')
    json.loads(setup, parse_constant=lambda _: (_ for _ in ()).throw(ValueError('Non-finite setup.')))
    identity = '\n'.join(['drive424-competition-v1'] + [value[key] for key in fields])
    if value.get('id') != hashlib.sha256(identity.encode()).hexdigest():
        raise ValueError('Competition identity mismatch.')
    return value


def documents_directory():
    if os.name == 'nt':
        import ctypes
        buffer = ctypes.create_unicode_buffer(32768)
        if ctypes.windll.shell32.SHGetFolderPathW(None, 5, None, 0, buffer) != 0:
            raise OSError('Cannot locate the Documents folder.')
        return Path(buffer.value)
    return Path.home() / 'Documents'


def content_versions(config):
    groups = {'circuit': [], 'carModel': [], 'carSettings': []}
    for path, file in config.get('files', {}).items():
        parts = file.get('object', '').split('/')
        owner = parts[2] if len(parts) > 2 else ''
        group = 'carSettings' if path == 'car/car-settings.json' else 'carModel' if owner in ('car-424-geometry', 'car-424-textures') else 'circuit' if owner in (config['track']+'-geometry', config['track']+'-textures') else None
        if group:groups[group].append(file['sha256'])
    versions = {}
    for group, hashes in groups.items():
        if not hashes:continue
        identity = hashlib.sha256(json.dumps(sorted(hashes), separators=(',', ':')).encode()).hexdigest()
        previous = config.get('contentVersions', {}).get(group, {})
        versions[group] = dict(previous, id=identity) if previous.get('id') == identity else {'id': identity}
    return versions


class LapStore:
    def __init__(self, root=None, *, now=None, clock=time.monotonic):
        self.root = Path(root) if root is not None else documents_directory() / 'PERRINN 424/Lap Data/Drive424'
        self.now = now or (lambda: datetime.now().astimezone())
        self.clock = clock
        self.cache_key = None
        self.cached = None

    @staticmethod
    def session(config, owner):
        definition = competition_definition(config['competition'], config['track']) if 'competition' in config else None
        return {'schemaVersion': 1 if definition else 2, 'sessionId': uuid.uuid4().hex, 'accountUid': account_uid(owner),
                'trackId': config['track'], 'releaseId': config['id'], 'competition': definition,
                'contentVersions': content_versions(config)}

    def today(self, owner, competitions, cancelled=lambda: False):
        account_uid(owner)
        date = self.now().strftime('%Y-%m-%d')
        result = {'date': date, 'available': bool(competitions), 'complete': True, 'checked': 0, 'candidates': []}
        if cancelled():return dict(result, complete=False, error='Recording discovery cancelled.')
        if not competitions:return result
        # Do not traverse symlinks/reparse-point replacements of the recording root or day.
        directory = self.root / date
        try:
            if self.root.is_symlink() or directory.is_symlink():
                return dict(result, complete=False, error='Recording directory is unavailable.')
            if not directory.exists():return result
            stamp = directory.stat()
        except OSError:return dict(result, complete=False, error='Recording directory is unavailable.')
        key = (date, owner, tuple(sorted(competitions.items())), stamp.st_mtime_ns, stamp.st_ctime_ns)
        if key == self.cache_key:return self.cached
        deadline = self.clock() + 10
        best = {}
        try:
            with os.scandir(directory) as entries:
                for index, entry in enumerate(entries):
                    if cancelled():raise InterruptedError('Recording discovery cancelled.')
                    if index >= MAX_ENTRIES or self.clock() >= deadline:
                        result.update(complete=False, error='Today’s recording discovery reached its limit.');break
                    if not re.fullmatch('[a-f0-9]{32}\\.csv\\.metadata', entry.name):continue
                    if result['checked'] >= MAX_LAPS:
                        result.update(complete=False, error='Today’s recording discovery reached its limit.');break
                    result['checked'] += 1
                    if not entry.is_file(follow_symlinks=False) or entry.stat(follow_symlinks=False).st_size > MAX_METADATA:continue
                    try:
                        descriptor = os.open(entry.path, os.O_RDONLY | getattr(os, 'O_NOFOLLOW', 0) | getattr(os, 'O_NONBLOCK', 0))
                        with os.fdopen(descriptor, 'rb') as source:
                            if not stat.S_ISREG(os.fstat(source.fileno()).st_mode):continue
                            raw = source.read(MAX_METADATA + 1)
                        if len(raw) > MAX_METADATA:continue
                        data = json.loads(raw)
                        candidate = self.candidate(data, entry.name, directory, owner, date, competitions)
                        if candidate and (candidate['trackId'] not in best or
                                (candidate['lapTime'], candidate['lapId']) < (best[candidate['trackId']]['lapTime'], best[candidate['trackId']]['lapId'])):
                            best[candidate['trackId']] = candidate
                    except (OSError, ValueError, TypeError, KeyError):continue
        except InterruptedError:
            return dict(result, complete=False, error='Recording discovery cancelled.')
        except OSError:
            result.update(complete=False, error='Could not read today’s recordings.')
        result['candidates'] = sorted(best.values(), key=lambda lap: lap['trackId'])
        # Incomplete scans are explicit and may be retried only by reconnecting, not every status tick.
        self.cache_key, self.cached = key, result
        return result

    @staticmethod
    def candidate(data, name, directory, owner, date, competitions):
        if not isinstance(data, dict):return None
        track = data.get('trackId')
        if data.get('fileFormatVersion') != 2 or data.get('accountUid') != owner or data.get('recordedLocalDate') != date:return None
        if track not in competitions or not HEX(competitions[track], 64) or data.get('competitionId') != competitions[track]:return None
        if any(data.get(key) is not True for key in ('completed', 'valid', 'officialSetupOnly', 'eligible')):return None
        if data.get('ideal') is not False or data.get('autopilotUsed') is not False:return None
        lap_id = data.get('lapId')
        if not HEX(lap_id, 32) or name != lap_id + '.csv.metadata' or not HEX(data.get('sessionId'), 32):return None
        if not HEX(data.get('releaseId'), 20) or not HEX(data.get('setupFingerprint'), 64) or not HEX(data.get('csvSha256'), 64):return None
        versions = data.get('contentVersions')
        if not isinstance(versions, dict) or any(not isinstance(versions.get(part), dict) or not HEX(versions[part].get('id'), 64) for part in ('circuit', 'carModel', 'carSettings')):return None
        if data.get('csvFile') != 'Drive424/'+date+'/'+lap_id+'.csv':return None
        seconds, count = data.get('lapTime'), data.get('count')
        if type(seconds) not in (int, float) or not math.isfinite(seconds) or not 0 < seconds <= 1800:return None
        if type(count) is not int or not 2 <= count <= 180000:return None
        sectors = data.get('validSectors')
        if not isinstance(sectors, list) or not 1 <= len(sectors) <= 20 or any(value is not True for value in sectors):return None
        csv = directory / (lap_id + '.csv')
        if csv.is_symlink() or not csv.is_file() or type(data.get('csvBytes')) is not int or not 0 < data['csvBytes'] == csv.stat().st_size:return None
        timestamp = data.get('timeStamp')
        if type(timestamp) is not int or timestamp <= 0:return None
        offset = data.get('utcOffsetMinutes')
        if type(offset) is not int or not -840 <= offset <= 840:return None
        try:
            if datetime.fromtimestamp(timestamp, timezone(timedelta(minutes=offset))).strftime('%Y-%m-%d') != date:return None
        except (ValueError, OSError, OverflowError):return None
        return {key: data[key] for key in ('lapId', 'sessionId', 'trackId', 'competitionId', 'lapTime', 'timeStamp', 'csvSha256')}
