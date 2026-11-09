"""Owner-bound, short-lived echo capability. Firebase credentials are never accepted."""
import base64
import hashlib
import ipaddress
import json
import time

FIELDS = {'version', 'accountUid', 'trackId', 'host', 'port', 'expiresAt', 'ticket', 'key'}


def validate_echo(value, owner, track, now=None):
    now = int(time.time() * 1000) if now is None else now
    if not isinstance(value, dict) or set(value) != FIELDS or type(value.get('version')) is not int or value['version'] != 1:
        raise ValueError('Invalid ghost test admission.')
    if not owner or value['accountUid'] != owner or value['trackId'] != track or track not in ('nordschleife', 'silverstone', 'le-mans'):
        raise ValueError('Ghost test does not match this driver or circuit.')
    if type(value['port']) is not int or value['port'] != 42486 or not isinstance(value['host'], str):
        raise ValueError('Invalid ghost test endpoint.')
    address = ipaddress.ip_address(value['host'])
    if address.version != 4 or not address.is_global:
        raise ValueError('Invalid ghost test endpoint.')
    if type(value['expiresAt']) is not int or not now < value['expiresAt'] <= now + 600000:
        raise ValueError('Ghost test admission expired.')
    try:
        if not isinstance(value['key'], str) or not isinstance(value['ticket'], str):
            raise ValueError('Invalid ghost test ticket.')
        if len(base64.b64decode(value['key'], validate=True)) != 32 or not 40 <= len(base64.b64decode(value['ticket'], validate=True)) <= 768:
            raise ValueError('Invalid ghost test ticket.')
    except (ValueError, TypeError) as error:
        raise ValueError('Invalid ghost test ticket.') from error
    if len(json.dumps(value).encode()) > 4096:
        raise ValueError('Ghost test admission exceeds its limit.')
    return dict(value)


def echo_arguments(root, value, owner, track):
    if value is None:
        return []
    raw = json.dumps(validate_echo(value, owner, track), separators=(',', ':')).encode()
    path = root / 'ghost-test-session.json'
    temporary = path.with_suffix('.tmp')
    temporary.write_bytes(raw)
    temporary.chmod(0o600)
    temporary.replace(path)
    return ['-drive424Echo', str(path), '-drive424EchoSha256', hashlib.sha256(raw).hexdigest()]
