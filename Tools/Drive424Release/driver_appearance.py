"""Bounded local driver presentation. No credentials, remote URLs or cloud operations."""
import hashlib
import json
import unicodedata

COLOURS = ('white', 'silver', 'blue', 'teal', 'sage', 'gold', 'sand', 'coral', 'lilac')
MAX_APPEARANCE = 68 * 1024


def validate_appearance(value, owner):
    if not isinstance(value, dict) or set(value) - {'version', 'accountUid', 'displayName', 'colourId', 'avatarPng'}:
        raise ValueError('Invalid driver appearance.')
    if type(value.get('version')) is not int or value['version'] != 1 or not owner or value.get('accountUid') != owner:
        raise ValueError('Driver appearance does not match this account.')
    name = value.get('displayName')
    if not isinstance(name, str) or not name.strip() or len(name) > 100 or any(unicodedata.category(c) in ('Cc', 'Cs', 'Zl', 'Zp') for c in name):
        raise ValueError('Invalid driver name.')
    if value.get('colourId') not in COLOURS:
        raise ValueError('Invalid car colour.')
    result = {key: value[key] for key in ('version', 'accountUid', 'displayName', 'colourId')}
    # Compatibility with the previously deployed browser: discard its optional photo.
    # Never decode, persist or pass image bytes into the player.
    if 'avatarPng' in value and (not isinstance(value['avatarPng'], str) or len(value['avatarPng']) > 65536):
        raise ValueError('Invalid legacy driver presentation.')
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
