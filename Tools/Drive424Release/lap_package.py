"""Explicit one-lap export, with bounded input/output and no cloud credentials."""
import csv
import hashlib
import json
import math
import os
import re
import stat
import struct
import time
from pathlib import Path
from lap_store import MAX_METADATA, account_uid

COLUMNS = ('Time', 'Distance', 'Speed', 'PositionX', 'PositionY', 'PositionZ', 'RotationX', 'RotationY',
           'RotationZ', 'Gear', 'SteeringAngle', 'Throttle', 'Brake', 'AeroDrsPosition', 'LiftAndCoast')
FIELDS = ('fileFormatVersion', 'accountUid', 'trackId', 'lapId', 'sessionId', 'competitionId', 'releaseId',
          'setupFingerprint', 'csvSha256', 'csvBytes', 'lapTime', 'count', 'frequency', 'contentVersions',
          'timeStamp', 'recordedLocalDate', 'utcOffsetMinutes', 'completed', 'valid', 'eligible',
          'officialSetupOnly', 'autopilotUsed', 'ideal', 'validSectors', 'sectorsTime')
MAX_INPUT = 128 * 1024 * 1024
MAX_OUTPUT = 16 * 1024 * 1024


def open_regular(path):
    descriptor = os.open(path, os.O_RDONLY | getattr(os, 'O_NOFOLLOW', 0) | getattr(os, 'O_NONBLOCK', 0))
    source = os.fdopen(descriptor, 'rb')
    if not stat.S_ISREG(os.fstat(source.fileno()).st_mode):
        source.close();raise ValueError('A regular lap recording is required.')
    return source


def recording(store, owner, lap_id, competition, competitions):
    account_uid(owner)
    if not isinstance(lap_id, str) or not re.fullmatch('[a-f0-9]{32}', lap_id):raise ValueError('Invalid lap.')
    if competition not in competitions.values():raise ValueError('Unknown competition.')
    date = store.now().strftime('%Y-%m-%d')
    directory = store.root / date
    if store.root.is_symlink() or directory.is_symlink():raise ValueError('Recording directory unavailable.')
    name = lap_id + '.csv.metadata'
    with open_regular(directory/name) as source:raw = source.read(MAX_METADATA + 1)
    if len(raw) > MAX_METADATA:raise ValueError('Lap metadata exceeds its limit.')
    data = json.loads(raw)
    if not store.candidate(data, name, directory, owner, date, competitions) or data['competitionId'] != competition:
        raise ValueError('This lap is no longer available for posting.')
    if data['csvBytes'] > MAX_INPUT:raise ValueError('Lap CSV exceeds 128 MiB.')
    selected = {field: data[field] for field in FIELDS}
    if len(json.dumps(selected).encode()) > 12000:raise ValueError('Lap metadata exceeds its limit.')
    return selected, directory/(lap_id+'.csv')


def multiplier(name, unit):
    unit = unit.strip().lower()
    if name in ('Time',):return 1 if unit == 's' else None
    if name in ('Distance', 'PositionX', 'PositionY', 'PositionZ'):return 1 if unit == 'm' else None
    if name == 'Speed':return 1/3.6 if unit == 'km/h' else 1 if unit == 'm/s' else None
    if name in ('RotationX', 'RotationY', 'RotationZ', 'SteeringAngle'):
        return 1 if unit in ('deg', '°') else 180/math.pi if unit == 'rad' else None
    # Unity's ratio display multiplier writes DRS as percent, with a blank unit in existing CSVs.
    if name == 'AeroDrsPosition' and unit == '':return .01
    if name in ('Throttle', 'Brake', 'AeroDrsPosition'):
        return .01 if unit == '%' else 1 if unit in ('', 'ratio', '0-1') else None
    return 1 if unit in ('', 'n/a', 'bool', '-') else None


def package(store, owner, lap_id, competition, competitions, *, cancelled=lambda: False, clock=time.monotonic):
    metadata, path = recording(store, owner, lap_id, competition, competitions)
    header = json.dumps({'schemaVersion': 1, 'stride': len(COLUMNS), 'recording': metadata}, separators=(',', ':'), allow_nan=False).encode()
    if len(header) > 32768 or not 2 <= metadata['count'] <= 180000:raise ValueError('Lap exceeds its sample limit.')
    result = bytearray(b'D424LAP1' + struct.pack('<I', len(header)) + header)
    digest = hashlib.sha256();total = 0;deadline = clock()+30
    def line(source):
        nonlocal total
        if cancelled():raise InterruptedError('Lap export cancelled.')
        if clock() >= deadline:raise TimeoutError('Lap export timed out.')
        raw = source.readline(4097);total += len(raw)
        if len(raw) > 4096 or total > MAX_INPUT:raise ValueError('Lap CSV exceeds its input limit.')
        digest.update(raw)
        return raw.decode('utf-8-sig')
    with open_regular(path) as source:
        if os.fstat(source.fileno()).st_size != metadata['csvBytes']:raise ValueError('Lap CSV changed.')
        names = next(csv.reader([line(source)]));units = next(csv.reader([line(source)]))
        if len(names) > 128 or len(set(names)) != len(names) or len(names) != len(units):raise ValueError('Invalid CSV columns.')
        indexes = [names.index(name) for name in COLUMNS]
        scales = [multiplier(name, units[index]) for name, index in zip(COLUMNS, indexes)]
        if any(scale is None for scale in scales):raise ValueError('Unsupported CSV units.')
        first_time = first_distance = None
        for _ in range(metadata['count']):
            row = next(csv.reader([line(source)]))
            if len(row) != len(names):raise ValueError('Incomplete CSV row.')
            values = [float(row[index])*scale for index, scale in zip(indexes, scales)]
            if not all(math.isfinite(value) for value in values):raise ValueError('Missing reference telemetry.')
            if first_time is None:first_time, first_distance = values[:2]
            values[0] -= first_time;values[1] -= first_distance
            result.extend(struct.pack('<15f', *values))
            if len(result) > MAX_OUTPUT:raise ValueError('Lap package exceeds 16 MiB.')
        if line(source):raise ValueError('CSV sample count changed.')
    if total != metadata['csvBytes'] or digest.hexdigest() != metadata['csvSha256']:raise ValueError('Lap CSV verification failed.')
    return result
