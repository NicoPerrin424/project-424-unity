"""Applied-setup evidence shared by local posting and reference readers. No network or profile access."""
import hashlib
import json
import math
import struct

COLOURS = ('white', 'silver', 'blue', 'teal', 'sage', 'gold', 'sand', 'coral', 'lilac')
FIELDS = ('comZLocation', 'packTorqueOverrun', 'powerBalanceDrive', 'powerBalanceOverrun', 'powerBalanceRegen',
          'throttlePedalShape', 'brakePedalShape', 'hydraulicBrakeGain', 'hydraulicBrakeBalance', 'frontFlapAngleStatic',
          'frontFlapAngleDRS', 'frontFlapSczAtZeroDeg', 'frontFlapSczPerDeg', 'frontFlapDeflectionPreload',
          'frontFlapDeflectionStiffness', 'frontFlapDeflectionMax')
BOUNDS = {'frontFlapAngleStatic': (-10, 10), 'hydraulicBrakeBalance': (0, 1), 'powerBalanceDrive': (0, 1),
          'powerBalanceRegen': (0, 1), 'powerBalanceOverrun': (0, 1), 'throttlePedalShape': (1, 2),
          'brakePedalShape': (1, 2), 'packTorqueOverrun': (-1000, 0), 'hydraulicBrakeGain': (0, 200)}
KEYS = ('setupSnapshot', 'appliedSetupFingerprint', 'permittedSetupOnly')


def f32(value):
    if type(value) not in (int, float) or not math.isfinite(value):raise ValueError('Invalid applied setup value.')
    try:normal = struct.unpack('<f', struct.pack('<f', value))[0]
    except (OverflowError, struct.error):raise ValueError('Invalid applied setup value.')
    if not math.isfinite(normal):raise ValueError('Invalid applied setup value.')
    return 0.0 if normal == 0 else normal


def snapshot(value):
    if (not isinstance(value, dict) or set(value) != {'schemaVersion', 'modelRevision', 'colourId', 'runtimeSetup', 'reverseGearLimiter'}
            or type(value['schemaVersion']) is not int or value['schemaVersion'] != 1
            or type(value['modelRevision']) is not int or value['modelRevision'] != 1 or value['colourId'] not in COLOURS
            or not isinstance(value['runtimeSetup'], dict) or set(value['runtimeSetup']) != set(FIELDS)):
        raise ValueError('Unsupported applied car setup.')
    runtime = {key: f32(value['runtimeSetup'][key]) for key in FIELDS}
    for key, (low, high) in BOUNDS.items():
        if not low <= runtime[key] <= high:raise ValueError('Car setup is outside its permitted range.')
    reverse = f32(value['reverseGearLimiter'])
    if not 0 <= reverse <= 1 or len(json.dumps(value).encode()) > 4096:raise ValueError('Invalid applied car setup.')
    return dict(schemaVersion=1, modelRevision=1, colourId=value['colourId'], runtimeSetup=runtime, reverseGearLimiter=reverse)


def fingerprint(value):
    data = snapshot(value)
    values = [data['runtimeSetup'][key] for key in FIELDS] + [data['reverseGearLimiter']]
    raw = b'Drive424AppliedSetup/v1\n' + struct.pack('<iB17f', data['modelRevision'], COLOURS.index(data['colourId']), *values)
    return hashlib.sha256(raw).hexdigest()


def setup_fields(data):
    if all(key not in data for key in KEYS):return {}
    if data.get('permittedSetupOnly') is not True:raise ValueError('Car setup changed or was not permitted during the lap.')
    value = snapshot(data.get('setupSnapshot'))
    digest = fingerprint(value)
    if digest != data.get('appliedSetupFingerprint'):raise ValueError('Applied car setup fingerprint mismatch.')
    return dict(setupSnapshot=value, appliedSetupFingerprint=digest, permittedSetupOnly=True)


def eligible_setup(data):
    try:
        values = setup_fields(data)
        return bool(values) or data.get('officialSetupOnly') is True
    except (ValueError, TypeError, KeyError):return False


def frozen_matches(data, competition):
    values = setup_fields(data)
    if not values:return True
    baseline = json.loads(competition['setupJson'])
    actual = values['setupSnapshot']
    return (set(baseline['runtimeSetup']) == set(FIELDS)
            and all(actual['runtimeSetup'][key] == f32(baseline['runtimeSetup'][key]) for key in FIELDS if key not in BOUNDS)
            and actual['reverseGearLimiter'] == f32(baseline['reverseGearLimiter']))
