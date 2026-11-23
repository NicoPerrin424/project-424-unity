"""Explicit one-lap export, with bounded input/output and no cloud credentials."""
from lap_setup import setup_fields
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
from lap_store import MAX_METADATA, MAX_SAMPLES, MAX_TOW, TOW_LIMIT, account_uid, collision_summary, tow_summary

COLUMNS = ('Time', 'Distance', 'Speed', 'PositionX', 'PositionY', 'PositionZ', 'RotationX', 'RotationY',
           'RotationZ', 'Gear', 'SteeringAngle', 'Throttle', 'Brake', 'AeroDrsPosition', 'LiftAndCoast')
FIELDS = ('fileFormatVersion', 'accountUid', 'trackId', 'lapId', 'sessionId', 'competitionId', 'releaseId',
          'setupFingerprint', 'csvSha256', 'csvBytes', 'lapTime', 'count', 'frequency', 'contentVersions',
          'timeStamp', 'recordedLocalDate', 'utcOffsetMinutes', 'completed', 'valid', 'eligible',
          'officialSetupOnly', 'autopilotUsed', 'ideal', 'validSectors', 'sectorsTime')
MAX_INPUT = 128 * 1024 * 1024
MAX_OUTPUT = 16 * 1024 * 1024


class LapValidationError(ValueError):
    """A bounded, user-facing recording validation message."""


def open_regular(path):
    descriptor = os.open(path, os.O_RDONLY | getattr(os, 'O_NOFOLLOW', 0) | getattr(os, 'O_NONBLOCK', 0))
    source = os.fdopen(descriptor, 'rb')
    if not stat.S_ISREG(os.fstat(source.fileno()).st_mode):
        source.close();raise ValueError('A regular lap recording is required.')
    return source


def recording(store, owner, lap_id, competition, competitions, day=None):
    account_uid(owner)
    if not isinstance(lap_id, str) or not re.fullmatch('[a-f0-9]{32}', lap_id):raise ValueError('Invalid lap.')
    if competition not in competitions.values():raise ValueError('Unknown competition.')
    dates = store.days()
    if day is not None and day not in dates:raise LapValidationError('This lap is outside the last seven days.')
    date = day if day is not None else dates[0]
    directory = store.root / date
    if store.root.is_symlink() or directory.is_symlink():raise ValueError('Recording directory unavailable.')
    name = lap_id + '.csv.metadata'
    with open_regular(directory/name) as source:raw = source.read(MAX_METADATA + 1)
    if len(raw) > MAX_METADATA:raise ValueError('Lap metadata exceeds its limit.')
    data = json.loads(raw)
    if day is not None:
        row = store.summary(data, name, directory, owner, date, competitions)
        if row and row['reason']:raise LapValidationError(row['reason'] + '.')
    if not store.candidate(data, name, directory, owner, date, competitions) or data['competitionId'] != competition:
        raise LapValidationError('This lap is no longer available for posting.')
    if data['csvBytes'] > MAX_INPUT:raise ValueError('Lap CSV exceeds 128 MiB.')
    selected = {field: data[field] for field in FIELDS}
    selected.update(setup_fields(data))
    if day is not None:
        selected.update(tow_summary(data))
        selected.update(collision_summary(data))
        sectors = selected['sectorsTime']
        if not isinstance(sectors, list) or len(sectors) != len(selected['validSectors']) or any(
                type(value) not in (int, float) or not math.isfinite(value) or value <= 0 for value in sectors
        ) or abs(sum(sectors) - selected['lapTime']) > .05:raise LapValidationError('Invalid lap sectors.')
    if type(selected['frequency']) is not int or not 1 <= selected['frequency'] <= 1000:
        raise ValueError('Invalid recording frequency.')
    path = directory/(lap_id+'.csv')
    with open_regular(path) as source:
        _, opening = opening_samples(source)
    if stale_opening_sample(opening, selected):selected['count'] -= 1
    if selected['count'] < 2:raise LapValidationError('Lap start samples are missing.')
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


def check_sample(values, previous, lap_time, tolerance):
    time, distance, speed, x, y, z, rx, ry, rz, gear, steering, throttle, brake, drs, lift = values
    if not (0 <= time <= lap_time + tolerance and 0 <= distance <= 100000 and 0 <= speed <= 200
            and max(abs(x), abs(y), abs(z)) <= 1000000 and max(abs(rx), abs(ry), abs(rz)) <= 360.01
            and gear.is_integer() and -1 <= gear <= 20 and abs(steering) <= 2000
            and all(-.001 <= value <= 1.001 for value in (throttle, brake, drs)) and lift in (0, 1)):
        raise LapValidationError('Invalid lap sample values.')
    if previous is None:
        if time > tolerance or distance > 100:raise LapValidationError('Lap start samples are missing.')
        return
    elapsed = time - previous[0]
    if elapsed <= 0 or distance < previous[1] - .05:raise LapValidationError('Invalid lap sample values.')
    if elapsed > tolerance or math.dist(values[3:6], previous[3:6]) > 250 * elapsed + 5:
        raise LapValidationError('Lap telemetry contains a gap or position jump.')


def package(store, owner, lap_id, competition, competitions, *, day=None, cancelled=lambda: False, clock=time.monotonic):
    metadata, path = recording(store, owner, lap_id, competition, competitions, day)
    reference_recording = {field: metadata[field] for field in FIELDS}
    reference_recording.update(setup_fields(metadata))
    header = json.dumps({'schemaVersion': 1, 'stride': len(COLUMNS), 'recording': reference_recording},
                        separators=(',', ':'), allow_nan=False).encode()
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
        first_time = first_distance = previous = None
        tolerance = max(.1, 3 / metadata['frequency'])
        for index in range(metadata['count']):
            values = opening[index] if index < len(opening) else sample()
            if first_time is None:first_time, first_distance = values[:2]
            values[0] -= first_time;values[1] -= first_distance
            row = struct.pack('<15f', *values)
            if day is not None:
                values = struct.unpack('<15f', row)
                check_sample(values, previous, metadata['lapTime'], tolerance)
                previous = values
            result.extend(row)
            if len(result) > MAX_OUTPUT:raise ValueError('Lap package exceeds 16 MiB.')
        if line(source):raise ValueError('CSV sample count changed.')
    if total != metadata['csvBytes'] or digest.hexdigest() != metadata['csvSha256']:raise LapValidationError('Lap CSV verification failed.')
    if day is not None:
        if abs(previous[0] - metadata['lapTime']) > tolerance:raise LapValidationError('Lap duration does not match its samples.')
        if cancelled():raise InterruptedError('Lap export cancelled.')
        if clock() >= deadline:raise TimeoutError('Lap export timed out.')
        with open_regular(path.with_suffix('.csv.tow')) as source:
            evidence = source.read(MAX_SAMPLES * 4 + 1)
        if len(evidence) != metadata['towCount'] * 4:raise LapValidationError('Tow data does not match the recording.')
        peak = 0
        for index, (value,) in enumerate(struct.iter_unpack('<f', evidence)):
            if index % 1024 == 0:
                if cancelled():raise InterruptedError('Lap export cancelled.')
                if clock() >= deadline:raise TimeoutError('Lap export timed out.')
            if not 0 <= value <= MAX_TOW:raise LapValidationError('Invalid tow data.')
            peak = max(peak, value)
        if peak > TOW_LIMIT:raise LapValidationError('Tow above the 1% limit.')
        if peak != metadata['towPeak']:raise LapValidationError('Tow data does not match the recording.')
        result.extend(b'D424TOW2' + struct.pack('<fB', peak, metadata['collisionObserved']) + evidence)
        if len(result) > MAX_OUTPUT:raise ValueError('Lap package exceeds 16 MiB.')
    return result
