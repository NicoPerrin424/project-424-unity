"""Bounded conversion of approved older references, without changing recording eligibility."""
from lap_setup import eligible_setup
import hashlib
import json
import math
import re
import struct

MAX_REFERENCE = 16 * 1024 * 1024 + 8192
HEX = re.compile('[a-f0-9]{64}')


def unpack(data, magic, maximum=4096):
    if not 12 <= len(data) <= MAX_REFERENCE or data[:8] != magic:raise ValueError('Invalid reference envelope.')
    size = struct.unpack_from('<I', data, 8)[0]
    if not 2 <= size <= maximum or 12 + size > len(data):raise ValueError('Invalid reference envelope header.')
    header = json.loads(data[12:12+size])
    if not isinstance(header, dict):raise ValueError('Invalid reference envelope identity.')
    return header, data[12+size:]


def pack(header, rows):
    text = json.dumps(header, separators=(',', ':')).encode()
    if len(text) > 4096:raise ValueError('Reference identity exceeds its limit.')
    data = b'D424REF1' + struct.pack('<I', len(text)) + text + rows
    if len(data) > MAX_REFERENCE:raise ValueError('Reference exceeds its limit.')
    return data


def validate(data, config):
    header, rows = unpack(data, b'D424REF1')
    source = header.get('source', {})
    if header.get('targetCompetitionId') != config.get('competition', {}).get('id') or header.get('trackId') != config['track']:
        raise ValueError('Reference targets another simulation.')
    if any(not isinstance(source.get(key), str) or not HEX.fullmatch(source[key]) for key in ('competitionId', 'assetId', 'packageSha256')):
        raise ValueError('Missing original reference identity.')
    count, stride, duration, frequency = (header.get(key) for key in ('count', 'stride', 'lapTime', 'frequency'))
    if type(count) is not int or not 2 <= count <= 180000 or stride not in (15, 16) or len(rows) != count * stride * 4:
        raise ValueError('Invalid fallback samples.')
    if type(frequency) is not int or not 1 <= frequency <= 1000 or not isinstance(duration, (float, int)) or not math.isfinite(duration) or not 0 < duration <= 1800:
        raise ValueError('Invalid fallback timing.')
    previous = -1
    for row in struct.iter_unpack('<' + str(stride) + 'f', rows):
        if not all(math.isfinite(x) for x in row) or not previous < row[0] <= duration + .1:raise ValueError('Invalid fallback sample.')
        previous = row[0]
    if abs(previous-duration) > max(.1, 3/frequency):raise ValueError('Incomplete fallback recording.')
    return header


def convert(data, config):
    source, payload = unpack(data, b'D424SRC1')
    if source.get('compatible') is not False or source.get('targetCompetitionId') != config.get('competition', {}).get('id') or source.get('trackId') != config['track']:
        raise ValueError('Invalid fallback target.')
    if source.get('packageSha256') != hashlib.sha256(payload).hexdigest() or source.get('size') != len(payload):raise ValueError('Original reference hash mismatch.')
    header = {'targetCompetitionId':source['targetCompetitionId'], 'trackId':config['track'], 'source':source}
    if source.get('format') == 'telemetry-v1':
        original, rows = unpack(payload, b'D424LAP1', 32768)
        lap = original.get('recording', {})
        if original.get('schemaVersion') != 1 or original.get('stride') != 15 or lap.get('competitionId') != source.get('competitionId') or lap.get('trackId') != config['track']:
            raise ValueError('Older recording identity mismatch.')
        if any(lap.get(key) is not True for key in ('completed','valid','eligible')) or not eligible_setup(lap) or lap.get('autopilotUsed') is not False or lap.get('ideal') is not False:
            raise ValueError('Older recording is not eligible.')
        header.update({key:lap.get(key) for key in ('count','frequency','lapTime')});header['stride']=15
    elif source.get('format') == 'unity-recorded-lap-yaml':
        text = payload.decode('utf-8')
        # Only the known RecordedLap scalar/vector layout; no YAML tags, aliases or objects are evaluated.
        def scalar(key):
            match = re.search(r'^  '+key+r': ([0-9.eE+-]+)$', text, re.M)
            if not match:raise ValueError('Missing legacy '+key)
            return float(match.group(1))
        duration, frequency = scalar('lapTime'), scalar('frequency')
        if frequency != int(frequency) or not 1 <= frequency <= 1000:raise ValueError('Invalid legacy frequency.')
        parts = text.split('\n  - speed: ')
        if not 2 <= len(parts)-1 <= 180000:raise ValueError('Invalid legacy sample count.')
        rows = bytearray(); distance = 0; previous = None
        for index, part in enumerate(parts[1:]):
            lines = part.strip().splitlines()
            if len(lines) != 9:raise ValueError('Unsupported legacy sample layout.')
            speed = float(lines[0])
            def vector(line, key, names):
                prefix = '    '+key+': {'
                if not line.startswith(prefix) or not line.endswith('}'):raise ValueError('Invalid legacy vector.')
                values = dict(item.strip().split(': ') for item in line[len(prefix):-1].split(','))
                if set(values) != set(names):raise ValueError('Invalid legacy vector fields.')
                return [float(values[name]) for name in names]
            position = vector(lines[1], 'position', ('x','y','z')); rotation = vector(lines[2], 'rotation', ('x','y','z','w'))
            controls = []
            for line, key in zip(lines[3:], ('gear','steeringAngle','throttle','brake','drsPosition','liftAndCoast')):
                prefix = '    '+key+': '
                if not line.startswith(prefix):raise ValueError('Invalid legacy control.')
                controls.append(float(line[len(prefix):]))
            if previous is not None:distance += math.sqrt(sum((a-b)**2 for a,b in zip(position,previous)))
            previous = position
            row = [index/frequency, distance, speed, *position, *rotation, *controls]
            if len(row) != 16 or not all(math.isfinite(x) for x in row) or not 0 <= speed <= 200 or any(abs(x)>1e6 for x in position) or not .9 < sum(x*x for x in rotation) < 1.1:
                raise ValueError('Invalid legacy sample values.')
            if any(not 0 <= value <= 100 for value in controls[2:5]):raise ValueError('Invalid legacy controls.')
            rows.extend(struct.pack('<16f', *row))
        header.update(count=len(parts)-1, stride=16, lapTime=duration, frequency=int(frequency))
    else:raise ValueError('Unsupported reference format.')
    if abs(header['lapTime']-source.get('lapTime',-1)) > .001:raise ValueError('Reference duration mismatch.')
    result = pack(header, rows);validate(result, config);return result
