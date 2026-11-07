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
    if type(selected['frequency']) is not int or not 1 <= selected['frequency'] <= 1000:
        raise ValueError('Invalid recording frequency.')
    path = directory/(lap_id+'.csv')
    with open_regular(path) as source:
        _, opening = opening_samples(source)
    if stale_opening_sample(opening, selected):selected['count'] -= 1
    if selected['count'] < 2:raise ValueError('Lap start samples are missing.')
    if len(json.dumps(selected).encode()) > 12000:raise ValueError('Lap metadata exceeds its limit.')
    return selected, path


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


def opening_samples(source, read_line=None):
    def bounded_line(source):
        raw = source.readline(4097)
        if len(raw) > 4096:raise ValueError('Lap CSV line exceeds its limit.')
        return raw.decode('utf-8-sig')
    read_line = read_line or bounded_line
    names = next(csv.reader([read_line(source)]));units = next(csv.reader([read_line(source)]))
    if len(names) > 128 or len(set(names)) != len(names) or len(names) != len(units):raise ValueError('Invalid CSV columns.')
    indexes = [names.index(name) for name in COLUMNS]
    scales = [multiplier(name, units[index]) for name, index in zip(COLUMNS, indexes)]
    if any(scale is None for scale in scales):raise ValueError('Unsupported CSV units.')
    def sample():
        row = next(csv.reader([read_line(source)]))
        if len(row) != len(names):raise ValueError('Incomplete CSV row.')
        values = [float(row[index])*scale for index, scale in zip(indexes, scales)]
        if not all(math.isfinite(value) for value in values):raise ValueError('Missing reference telemetry.')
        return values
    return sample, [sample(), sample()]


def stale_opening_sample(rows, metadata):
    first, second = rows
    tolerance = min(.1, 3 / metadata['frequency'])
    # A cached previous-lap row must be adjacent in space to a genuine fresh start.
    # Never repair later resets, gaps, missing starts or a discontinuous position.
    for row in rows:
        _, distance, speed, x, y, z, rx, ry, rz, gear, steering, throttle, brake, drs, lift = row
        if not (0 <= distance <= 100000 and 0 <= speed <= 200
                and max(abs(x), abs(y), abs(z)) <= 1000000
                and max(abs(rx), abs(ry), abs(rz)) <= 360.01
                and gear.is_integer() and -1 <= gear <= 20 and abs(steering) <= 2000
                and all(-.001 <= value <= 1.001 for value in (throttle, brake, drs)) and lift in (0, 1)):
            return False
    return (tolerance < first[0] <= 1800
            and 0 <= second[0] <= tolerance and first[1] > second[1] and second[1] <= 200*tolerance
            and math.dist(first[3:6], second[3:6]) <= 250/metadata['frequency'] + 5)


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
        sample, opening = opening_samples(source, line)
        if stale_opening_sample(opening, metadata):opening = opening[1:]
        first_time = first_distance = None
        for index in range(metadata['count']):
            values = opening[index] if index < len(opening) else sample()
            if first_time is None:first_time, first_distance = values[:2]
            values[0] -= first_time;values[1] -= first_distance
            result.extend(struct.pack('<15f', *values))
            if len(result) > MAX_OUTPUT:raise ValueError('Lap package exceeds 16 MiB.')
        if line(source):raise ValueError('CSV sample count changed.')
    if total != metadata['csvBytes'] or digest.hexdigest() != metadata['csvSha256']:raise ValueError('Lap CSV verification failed.')
    return result
