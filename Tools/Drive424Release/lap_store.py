"""Local recording provenance and bounded metadata discovery. No cloud credentials or uploads."""
from datetime import datetime, timezone, timedelta
from lap_setup import eligible_setup
import hashlib
import json
import math
import os
from pathlib import Path
import re
import stat
import struct
import time
import uuid

MAX_LAPS = 500
MAX_ENTRIES = 1500
MAX_METADATA = 32768
MAX_SAMPLES = 180000
TOW_LIMIT = struct.unpack('<f', struct.pack('<f', 0.01))[0]
MAX_TOW = struct.unpack('<f', struct.pack('<f', 0.20))[0]


def collision_summary(data):
    version, observed = data.get('collisionVersion'), data.get('collisionObserved')
    if type(version) is int and version == 1 and type(observed) is bool:
        return {'collisionVersion': 1, 'collisionObserved': observed}
    return None


def tow_summary(data):
    count, peak = data.get('towCount'), data.get('towPeak')
    if data.get('towVersion') != 1 or type(count) is not int or not 1 <= count <= MAX_SAMPLES:
        return None
    if type(peak) not in (int, float) or not 0 <= peak <= 0.200000003:
        return None
    return {'towVersion': 1, 'towCount': count, 'towPeak': struct.unpack('<f', struct.pack('<f', peak))[0]}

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
        self.history_cache = None

    @staticmethod
    def session(config, owner):
        definition = competition_definition(config['competition'], config['track']) if 'competition' in config else None
        return {'schemaVersion': 1 if definition else 2, 'sessionId': uuid.uuid4().hex, 'accountUid': account_uid(owner),
                'trackId': config['track'], 'releaseId': config['id'], 'competition': definition,
                'contentVersions': content_versions(config)}

    def days(self):
        today = self.now().date()
        return tuple((today - timedelta(days=offset)).isoformat() for offset in range(7))

    def today(self, owner, competitions, cancelled=lambda: False):
        return self.discover(owner, competitions, self.days()[:1], cancelled, history=False)

    def history(self, owner, competitions, cancelled=lambda: False, *, drive=None):
        return self.discover(owner, competitions, self.days(), cancelled, history=True, drive=drive)

    def discover(self, owner, competitions, dates, cancelled, *, history, drive=None, diagnostics=False):
        account_uid(owner)
        result = {'date': dates[0], 'available': history or bool(competitions), 'complete': True,
                  'checked': 0, 'rows' if history else 'candidates': []}
        if not result['available']:return result
        if cancelled():return dict(result, complete=False, error='Recording discovery cancelled.')
        try:
            if self.root.is_symlink():raise ValueError('Linked recording root.')
            folders = []
            for date in dates:
                directory = self.root / date
                if directory.is_symlink():raise ValueError('Linked recording directory.')
                if directory.exists():
                    stamp = directory.stat()
                    folders.append((date, directory, stamp.st_mtime_ns, stamp.st_ctime_ns))
        except (OSError, ValueError):
            return dict(result, complete=False, error='Recording directory is unavailable.')
        key = (dates, owner, tuple(sorted(competitions.items())), tuple(folders), drive, diagnostics)
        cached = self.history_cache if history else (self.cache_key, self.cached)
        if cached and cached[0] == key:return cached[1]
        deadline = self.clock() + 10
        rows = {}
        drive_best = None
        drive_latest = None
        completed = []
        def fastest(lap):return lap['lapTime'], lap['lapId']
        visited = 0
        try:
            for date, directory, _, _ in folders:
                with os.scandir(directory) as entries:
                    for entry in entries:
                        if cancelled():raise InterruptedError('Recording discovery cancelled.')
                        if visited >= MAX_ENTRIES or self.clock() >= deadline:
                            raise TimeoutError('Recording discovery reached its limit.')
                        visited += 1
                        if not re.fullmatch(r'[a-f0-9]{32}\.csv\.metadata', entry.name):continue
                        if result['checked'] >= MAX_LAPS:raise TimeoutError('Recording discovery reached its limit.')
                        result['checked'] += 1
                        try:
                            if not entry.is_file(follow_symlinks=False) or entry.stat(follow_symlinks=False).st_size > MAX_METADATA:continue
                            descriptor = os.open(entry.path, os.O_RDONLY | getattr(os, 'O_NOFOLLOW', 0) | getattr(os, 'O_NONBLOCK', 0))
                            with os.fdopen(descriptor, 'rb') as source:
                                if not stat.S_ISREG(os.fstat(source.fileno()).st_mode):continue
                                raw = source.read(MAX_METADATA + 1)
                            if len(raw) > MAX_METADATA:continue
                            data = json.loads(raw)
                            row = (self.summary if history else self.candidate)(data, entry.name, directory, owner, date, competitions)
                            if row:
                                rows.setdefault(row['trackId'], []).append(row)
                                if drive and drive == (data.get('sessionId'), row['trackId'], data.get('releaseId')):
                                    if diagnostics:completed.append(row)
                                    if drive_latest is None or (row['timeStamp'], row['lapId']) > (drive_latest['timeStamp'], drive_latest['lapId']):
                                        drive_latest = row
                                    if not row['reason'] and (drive_best is None or fastest(row) < fastest(drive_best)):
                                        drive_best = row
                        except (OSError, ValueError, TypeError, KeyError):continue
        except InterruptedError:
            return dict(result, complete=False, error='Recording discovery cancelled.')
        except TimeoutError as error:
            result.update(complete=False, error=str(error))
        except OSError:
            result.update(complete=False, error='Could not read local recordings.')
        for track in sorted(rows):
            laps = rows[track]
            if history:
                best = sorted((lap for lap in laps if not lap['reason']), key=fastest)[:3]
                selected = {lap['lapId'] for lap in best}
                latest = sorted((lap for lap in laps if lap['lapId'] not in selected),
                                key=lambda lap: (lap['timeStamp'], lap['lapId']), reverse=True)[:12]
                result['rows'].extend(best + latest)
            else:
                result['candidates'].append(min(laps, key=fastest))
        if diagnostics:
            result['completed'] = sorted(completed, key=lambda row: (row['timeStamp'], row['lapId']))
        if drive and result['complete']:
            result['driveBest'] = drive_best
            result['driveLatest'] = drive_latest
        if history:self.history_cache = (key, result)
        else:self.cache_key, self.cached = key, result
        return result

    @classmethod
    def summary(cls, data, name, directory, owner, date, competitions):
        if not isinstance(data, dict) or data.get('fileFormatVersion') != 2 or data.get('accountUid') != owner:
            return None
        track, lap_id, seconds = data.get('trackId'), data.get('lapId'), data.get('lapTime')
        if track not in ('nordschleife', 'silverstone', 'le-mans', 'spa-francorchamps', 'goodwood') or data.get('completed') is not True or data.get('ideal') is not False:
            return None
        if not HEX(lap_id, 32) or name != lap_id + '.csv.metadata' or data.get('recordedLocalDate') != date:
            return None
        timestamp, offset = data.get('timeStamp'), data.get('utcOffsetMinutes')
        if type(seconds) not in (int, float) or not 0 < seconds <= 1800 or type(timestamp) is not int or timestamp <= 0:
            return None
        if type(offset) is not int or not -840 <= offset <= 840:
            return None
        try:
            if datetime.fromtimestamp(timestamp, timezone(timedelta(minutes=offset))).date().isoformat() != date:return None
        except (ValueError, OSError, OverflowError):return None
        competition = data.get('competitionId')
        sectors = data.get('validSectors')
        bad_sector = next((index for index, valid in enumerate(sectors, 1) if valid is False), None) if isinstance(sectors, list) else None
        collision = collision_summary(data)
        tow = tow_summary(data)
        tow_file = directory / (lap_id + '.csv.tow')
        reason = ''
        if data.get('autopilotUsed') is True:reason = 'Autopilot used'
        elif bad_sector is not None:reason = f'Sector {bad_sector} invalid'
        elif data.get('valid') is not True:reason = 'Lap invalid'
        elif HEX(competition, 64) and not eligible_setup(data):reason = 'Car setup changed or was not permitted'
        elif not HEX(competition, 64):reason = 'Practice recording'
        elif competition != competitions.get(track):reason = 'Different competition version'
        elif collision and collision['collisionObserved']:reason = 'Collision during lap'
        elif not tow or tow_file.is_symlink() or not tow_file.is_file() or tow_file.stat().st_size != tow['towCount'] * 4:
            reason = 'Tow data unavailable'
        elif tow['towPeak'] > TOW_LIMIT:reason = 'Tow above the 1% limit'
        elif not collision:reason = 'Collision data unavailable'
        elif not cls.candidate(data, name, directory, owner, date, competitions):reason = 'Recording incomplete'
        return {'lapId': lap_id, 'trackId': track, 'recordedLocalDate': date, 'lapTime': seconds,
                'timeStamp': timestamp, 'competitionId': competition if HEX(competition, 64) else None, 'reason': reason}

    @staticmethod
    def candidate(data, name, directory, owner, date, competitions):
        if not isinstance(data, dict):return None
        track = data.get('trackId')
        if data.get('fileFormatVersion') != 2 or data.get('accountUid') != owner or data.get('recordedLocalDate') != date:return None
        if track not in competitions or not HEX(competitions[track], 64) or data.get('competitionId') != competitions[track]:return None
        if any(data.get(key) is not True for key in ('completed', 'valid', 'eligible')) or not eligible_setup(data):return None
        if data.get('ideal') is not False or data.get('autopilotUsed') is not False:return None
        collision = collision_summary(data)
        if not collision or collision['collisionObserved']:return None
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
