"""Full runtime baseline validation; no network, credentials or executable configuration."""
import json
import math
import struct
from pathlib import Path
import re

CATALOGUE = json.loads(Path(__file__).with_name('setup_defaults_catalogue.json').read_text())['parameters']
NUMBERS = [d for d in CATALOGUE if d['id'] != 'carColour']
COLOURS = next(d['options'] for d in CATALOGUE if d['id'] == 'carColour')


def validate_defaults(value):
    if isinstance(value, dict) and isinstance(value.get('values'), list) and len(value['values']) in (len(NUMBERS)-9,len(NUMBERS)-3):
        value = dict(value, values=value['values'] + [d['value'] for d in NUMBERS[len(value['values']):]])
    if (not isinstance(value, dict) or set(value) != {'schemaVersion', 'modelRevision', 'revision', 'colourId', 'values', 'overrideIds'}
            or any(type(value[k]) is not int or value[k] != 1 for k in ('schemaVersion', 'modelRevision'))
            or not isinstance(value['revision'], str) or not re.fullmatch('[a-f0-9]{64}', value['revision'])
            or value['colourId'] not in COLOURS or not isinstance(value['values'], list) or len(value['values']) != len(NUMBERS)
            or not isinstance(value['overrideIds'], list) or len(value['overrideIds']) > 32
            or any(not isinstance(k, str) for k in value['overrideIds']) or len(set(value['overrideIds'])) != len(value['overrideIds'])):
        raise ValueError('Invalid PERRINN defaults.')
    index=next(i for i,d in enumerate(NUMBERS) if d['id']=='flapStiffness')
    if value['values'][index] == struct.unpack('<f',struct.pack('<f',.05))[0]:
        numbers=list(value['values']);numbers[index]=.05;value=dict(value,values=numbers)
    allowed = {'carColour'} | {d['id'] for d in NUMBERS if d['live']}
    if set(value['overrideIds']) - allowed:raise ValueError('Invalid personal setup fields.')
    resolved = {}
    for d, v in zip(NUMBERS, value['values']):
        if (type(v) not in (int, float) or not math.isfinite(v) or not d['min'] <= v <= d['max']
                or d['boolean'] and v not in (0, 1)
                or d['id'] in ('tcSlipTarget', 'brakingSlipTarget', 'pushrodFront', 'pushrodRear', 'travelFront', 'travelRear', 'bumpStopFront', 'bumpStopRear', 'numberOfModules') and v % 1
                or d['id'] in ('tcStrength', 'brakingStrength') and v % 25):
            raise ValueError('Invalid PERRINN default value.')
        resolved[d['id']] = v
    sprung = resolved['totalMass'] - 2 * resolved['unsprungFront'] - 2 * resolved['unsprungRear']
    front = resolved['totalMass'] * resolved['weightDistribution'] / 100 - 2 * resolved['unsprungFront']
    if (sprung <= 0 or not 0 <= front <= sprung or resolved['powerRampEnd'] < resolved['powerRampStart']
            or any(resolved[k] <= 0 for k in ('batteryCapacity', 'moduleHeatCapacity', 'motorFrontSpeed', 'motorRearSpeed', 'tyreFrontnominalLoad', 'tyreRearnominalLoad'))):
        raise ValueError('Invalid PERRINN defaults.')
    return value
