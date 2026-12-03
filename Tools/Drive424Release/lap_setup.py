"""Applied-setup evidence shared by local posting and reference readers. No network or profile access."""
import hashlib
import json
import math
import struct

COLOURS = ('white', 'silver', 'blue', 'teal', 'sage', 'gold', 'sand', 'coral', 'lilac', 'graphite', 'midnight-blue', 'racing-green', 'deep-teal', 'burnt-copper', 'petrol-blue')
FIELDS = ('comZLocation', 'packTorqueOverrun', 'powerBalanceDrive', 'powerBalanceOverrun', 'powerBalanceRegen',
          'throttlePedalShape', 'brakePedalShape', 'hydraulicBrakeGain', 'hydraulicBrakeBalance', 'frontFlapAngleStatic',
          'frontFlapAngleDRS', 'frontFlapSczAtZeroDeg', 'frontFlapSczPerDeg', 'frontFlapDeflectionPreload',
          'frontFlapDeflectionStiffness', 'frontFlapDeflectionMax')
BOUNDS = {'frontFlapAngleStatic': (-10, 10), 'hydraulicBrakeBalance': (0, 1), 'powerBalanceDrive': (0, 1),
          'powerBalanceRegen': (0, 1), 'powerBalanceOverrun': (0, 1), 'throttlePedalShape': (1, 2),
          'brakePedalShape': (1, 2), 'packTorqueOverrun': (-1000, 0), 'hydraulicBrakeGain': (0, 200)}
FLEX_BOUNDS = {'frontFlapDeflectionPreload': (0,3000), 'frontFlapDeflectionStiffness': (-.05,0), 'frontFlapDeflectionMax': (-15,0)}
KEYS = ('setupSnapshot', 'appliedSetupFingerprint', 'permittedSetupOnly')


def f32(value):
    if type(value) not in (int, float) or not math.isfinite(value):raise ValueError('Invalid applied setup value.')
    try:normal = struct.unpack('<f', struct.pack('<f', value))[0]
    except (OverflowError, struct.error):raise ValueError('Invalid applied setup value.')
    if not math.isfinite(normal):raise ValueError('Invalid applied setup value.')
    return 0.0 if normal == 0 else normal


SUSPENSION = {'travelFront': (55,150,True), 'travelRear': (70,150,True), 'springFront': (100,400,False), 'springRear': (100,400,False), 'bumpStopFront': (0,55,True), 'bumpStopRear': (0,70,True), 'bumpRateFront': (0,10,False), 'bumpRateRear': (0,10,False)}

def snapshot(value):
    tc = isinstance(value,dict) and value.get('schemaVersion') in (2,3,4,5)
    keys = {'schemaVersion', 'modelRevision', 'colourId', 'runtimeSetup', 'reverseGearLimiter'} | ({'tcSlipTarget','tcStrength'} if tc else set()) | ({'brakingSlipTarget','brakingStrength'} if isinstance(value,dict) and value.get('schemaVersion') in (3,4,5) else set()) | ({'pushrodFront','pushrodRear'} if isinstance(value,dict) and value.get('schemaVersion') in (4,5) else set()) | (set(SUSPENSION) if isinstance(value,dict) and value.get('schemaVersion')==5 else set())
    if (not isinstance(value, dict) or set(value) != keys
            or type(value['schemaVersion']) is not int or value['schemaVersion'] not in (1,2,3,4,5)
            or type(value['modelRevision']) is not int or value['modelRevision'] != 1 or value['colourId'] not in COLOURS
            or not isinstance(value['runtimeSetup'], dict) or set(value['runtimeSetup']) != set(FIELDS)):
        raise ValueError('Unsupported applied car setup.')
    runtime = {key: f32(value['runtimeSetup'][key]) for key in FIELDS}
    for key, (low, high) in BOUNDS.items():
        if not low <= runtime[key] <= high:raise ValueError('Car setup is outside its permitted range.')
    if value['schemaVersion']>=5:
        for key,(low,high) in FLEX_BOUNDS.items():
            if not f32(low)<=runtime[key]<=f32(high):raise ValueError('Invalid flap setup.')
    reverse = f32(value['reverseGearLimiter'])
    if not 0 <= reverse <= 1 or len(json.dumps(value).encode()) > 4096:raise ValueError('Invalid applied car setup.')
    controls = {key:f32(value[key]) for key in ('tcSlipTarget','tcStrength')} if tc else {}
    if tc and (not 1 <= controls['tcSlipTarget'] <= 30 or not 0 <= controls['tcStrength'] <= 200):raise ValueError('Invalid traction control setup.')
    if value['schemaVersion']>=3:
        controls.update({key:f32(value[key]) for key in ('brakingSlipTarget','brakingStrength')})
        for target,authority in ((controls['tcSlipTarget'],controls['tcStrength']),(controls['brakingSlipTarget'],controls['brakingStrength'])):
            if not 5 <= target <= 20 or target%1 or not 0 <= authority <= 100 or authority%25:raise ValueError('Invalid slip control setup.')
    if value['schemaVersion']>=4:
        for key,low,high in [('pushrodFront',25,55),('pushrodRear',40,70)]:
            n=value[key]
            if type(n) not in (int,float) or not math.isfinite(n) or not low<=n<=high or n%1:raise ValueError('Invalid pushrod shims.')
            controls[key]=f32(n)
    if value['schemaVersion']==5:
        for key,(low,high,integer) in SUSPENSION.items():
            n=value[key]
            if type(n) not in (int,float) or not math.isfinite(n) or not low<=n<=high or integer and n%1:raise ValueError('Invalid suspension setup.')
            controls[key]=f32(n)
    return dict(schemaVersion=value['schemaVersion'], modelRevision=1, colourId=value['colourId'], runtimeSetup=runtime, reverseGearLimiter=reverse, **controls)


def fingerprint(value):
    data = snapshot(value)
    values = [data['runtimeSetup'][key] for key in FIELDS] + [data['reverseGearLimiter']]
    if data['schemaVersion']>=2:values += [data['tcSlipTarget'],data['tcStrength']]
    if data['schemaVersion']>=3:values += [data['brakingSlipTarget'],data['brakingStrength']]
    if data['schemaVersion']>=4:values += [data['pushrodFront'],data['pushrodRear']]
    if data['schemaVersion']==5:values += [data[key] for key in SUSPENSION]
    raw = ('Drive424AppliedSetup/v%d\n' % data['schemaVersion']).encode('ascii') + struct.pack('<iB%df' % len(values), data['modelRevision'], COLOURS.index(data['colourId']), *values)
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
            and all(actual['runtimeSetup'][key] == f32(baseline['runtimeSetup'][key]) for key in FIELDS if key not in BOUNDS and not (actual['schemaVersion']>=5 and key in FLEX_BOUNDS))
            and actual['reverseGearLimiter'] == f32(baseline['reverseGearLimiter']))
