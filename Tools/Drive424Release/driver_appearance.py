"""Bounded local driver presentation. No credentials, remote URLs or cloud operations."""
import hashlib
import json
import math
import struct
import unicodedata

COLOURS = ('white', 'silver', 'blue', 'teal', 'sage', 'gold', 'sand', 'coral', 'lilac', 'graphite', 'midnight-blue', 'racing-green', 'deep-teal', 'burnt-copper', 'petrol-blue')
MAX_APPEARANCE = 68 * 1024


def validate_appearance(value, owner):
    if not isinstance(value, dict) or set(value) != {'version', 'accountUid', 'displayName', 'colourId', 'carSetup'}:
        raise ValueError('Invalid driver appearance.')
    if type(value.get('version')) is not int or value['version'] != 1 or not owner or value.get('accountUid') != owner:
        raise ValueError('Driver appearance does not match this account.')
    name = value.get('displayName')
    if not isinstance(name, str) or not name.strip() or len(name) > 100 or any(unicodedata.category(c) in ('Cc', 'Cs', 'Zl', 'Zp') for c in name):
        raise ValueError('Invalid driver name.')
    if value.get('colourId') not in COLOURS:
        raise ValueError('Invalid car colour.')
    result = {key: value[key] for key in ('version', 'accountUid', 'displayName', 'colourId')}
    result['carSetup'] = validate_car_setup(value['carSetup'])
    if len(json.dumps(result, ensure_ascii=False).encode('utf-8')) > MAX_APPEARANCE:
        raise ValueError('Driver appearance exceeds its limit.')
    return result


def appearance_arguments(root, value, owner):
    if value is None:
        return []
    checked = validate_appearance(value, owner)
    raw = json.dumps(checked, ensure_ascii=False, separators=(',', ':')).encode('utf-8')
    path = root / 'driver-appearance.json'
    temporary = path.with_suffix('.tmp')
    temporary.write_bytes(raw)
    temporary.chmod(0o600)
    temporary.replace(path)
    return ['-drive424Appearance', str(path), '-drive424AppearanceSha256', hashlib.sha256(raw).hexdigest()]


CURRENT_SETUP_FIELDS = {
    'schemaVersion', 'modelRevision', 'flap', 'brake', 'drive', 'regen', 'throttle', 'pedal',
    'overrunTorque', 'overrunBalance', 'hydraulicGain', 'tcSlipTarget', 'tcStrength',
    'brakingSlipTarget', 'brakingStrength', 'simulationVolume', 'pushrodFront', 'pushrodRear',
    'travelFront', 'travelRear', 'springFront', 'springRear', 'bumpStopFront', 'bumpStopRear',
    'bumpRateFront', 'bumpRateRear', 'flapPreload', 'flapStiffness', 'flapDeflectionLimit'
}

def validate_car_setup(value):
    # New handoffs use the complete current desktop contract. Defaults are absent
    # on setup-save messages and present on launch handoffs.
    if not isinstance(value, dict) or set(value) - {'defaults'} != CURRENT_SETUP_FIELDS:
        raise ValueError('Unsupported car setup fields.')
    return read_queued_car_setup(value)


def read_queued_car_setup(value):
    defaults = value.get('defaults') if isinstance(value, dict) else None
    if isinstance(value, dict) and 'defaults' in value:
        value = {k: v for k, v in value.items() if k != 'defaults'}
        if defaults is not None:
            from setup_defaults import validate_defaults
            defaults = validate_defaults(defaults)
    bounds = {'flap': (-10, 10), 'brake': (0, 100), 'drive': (0, 100), 'regen': (0, 100),
              'throttle': (1, 2), 'pedal': (1, 2), 'overrunTorque': (-1000, 0),
              'overrunBalance': (0, 100), 'hydraulicGain': (0, 200)}
    tc_bounds = {'tcSlipTarget': (5, 20), 'tcStrength': (0, 100)}
    braking_bounds = {'brakingSlipTarget': (5, 20), 'brakingStrength': (0, 100)}
    from setup_defaults import NUMBERS
    flap = {d['id']: (d['min'], d['max']) for d in NUMBERS if d['id'] in ('flapPreload','flapStiffness','flapDeflectionLimit')}
    suspension = {d['id']: (d['min'], d['max']) for d in NUMBERS if d['id'] in
                  ('travelFront','travelRear','springFront','springRear','bumpStopFront','bumpStopRear','bumpRateFront','bumpRateRear')}
    if isinstance(value, dict) and set(value) & set(flap):bounds.update(flap);bounds.update(suspension)
    if isinstance(value, dict) and set(value) & (set(suspension) | set(flap)):
        bounds.update(suspension)
        bounds.update(pushrodFront=(25, 55), pushrodRear=(40, 70), simulationVolume=(0, 100))
        bounds.update(braking_bounds)
        bounds.update(tc_bounds)
    if isinstance(value, dict) and set(value) & {'pushrodFront', 'pushrodRear', 'travelFront', 'travelRear', 'bumpStopFront', 'bumpStopRear'}:
        bounds.update(pushrodFront=(25, 55), pushrodRear=(40, 70), simulationVolume=(0, 100))
        bounds.update(braking_bounds)
        bounds.update(tc_bounds)
    if isinstance(value, dict) and 'simulationVolume' in value:
        bounds.update(simulationVolume=(0, 100))
        bounds.update(braking_bounds)
        bounds.update(tc_bounds)
    if isinstance(value, dict) and set(value) & set(braking_bounds):
        bounds.update(braking_bounds)
        bounds.update(tc_bounds)
    if isinstance(value, dict) and set(value) & set(tc_bounds):
        bounds.update(tc_bounds)
    if isinstance(value,dict) and value.get('flapStiffness') == struct.unpack('<f',struct.pack('<f',.05))[0]:
        value=dict(value,flapStiffness=.05)
    if not isinstance(value, dict) or set(value) != set(bounds) | {'schemaVersion', 'modelRevision'}:
        raise ValueError('Unsupported car setup fields.')
    if any(type(value[k]) is not int or value[k] != 1 for k in ('schemaVersion', 'modelRevision')):
        raise ValueError('Unsupported car setup version.')
    for key, (low, high) in bounds.items():
        n = value[key]
        if type(n) not in (int, float) or not math.isfinite(n) or not low <= n <= high:
            raise ValueError('Car setup is outside its permitted range.')
    for key in ('tcSlipTarget', 'brakingSlipTarget', 'pushrodFront', 'pushrodRear', 'travelFront', 'travelRear', 'bumpStopFront', 'bumpStopRear'):
        if key in value and value[key] % 1:raise ValueError('Invalid slip target increment.')
    for key in ('tcStrength', 'brakingStrength'):
        if key in value and value[key] % 25:raise ValueError('Invalid slip authority increment.')
    return dict(value, **({'defaults': defaults} if defaults is not None else {}))
