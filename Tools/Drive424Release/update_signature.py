"""RSA-3072/SHA-256 release verification using the public key pinned in the installed launcher."""
import base64
import hashlib
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile


def public_key(value):
    if (not isinstance(value, dict) or set(value) != {'modulus', 'exponent'}
            or value.get('exponent') != 'AQAB' or not isinstance(value.get('modulus'), str)):
        raise ValueError('Invalid update public key.')
    try:modulus = base64.b64decode(value['modulus'], validate=True)
    except ValueError:raise ValueError('Invalid update public key.') from None
    if len(modulus) != 384 or modulus[0] < 128 or value['modulus'] != base64.b64encode(modulus).decode():
        raise ValueError('Use the pinned RSA-3072 update public key.')
    return value


def message(size, sha256, launcher, sequence, platform='windows'):
    if (type(size) is not int or not 0 < size <= 256 * 1024 ** 2
            or not isinstance(sha256, str) or not re.fullmatch('[a-f0-9]{64}', sha256)
            or not isinstance(launcher, str) or not re.fullmatch('[a-f0-9]{64}', launcher)
            or type(sequence) is not int or not 0 < sequence <= 9007199254740991):
        raise ValueError('Invalid signed update metadata.')
    if platform not in ('windows', 'macos'):raise ValueError('Invalid update platform.')
    return f'Drive424Update/v1\n{platform}\n{size}\n{sha256}\n{launcher}\n{sequence}\n'.encode('ascii')


def signature_bytes(value):
    if not isinstance(value, str) or len(value) != 512:raise ValueError('Invalid update signature.')
    try:signature = base64.b64decode(value, validate=True)
    except ValueError:raise ValueError('Invalid update signature.') from None
    if len(signature) != 384:raise ValueError('Invalid update signature.')
    return signature


def verify(key, payload, signature):
    public_key(key);signature_bytes(signature)
    if sys.platform == 'darwin':
        if not (payload.startswith(b'Drive424Update/v1\nmacos\n') or payload.startswith(b'Drive424Content/v1\nmacos\n')):raise ValueError('Invalid update platform.')
        def der(tag, data):
            size = len(data)
            length = bytes([size]) if size < 128 else bytes([0x82]) + size.to_bytes(2, 'big')
            return bytes([tag]) + length + data
        rsa = der(0x30, der(2, b'\0' + base64.b64decode(key['modulus'])) + der(2, b'\1\0\1'))
        spki = der(0x30, bytes.fromhex('300d06092a864886f70d0101010500') + der(3, b'\0' + rsa))
        with tempfile.TemporaryDirectory(prefix='drive424-public-verification-') as temporary:
            folder = Path(temporary)
            pem = b'-----BEGIN PUBLIC KEY-----\n' + base64.encodebytes(spki) + b'-----END PUBLIC KEY-----\n'
            (folder/'public.pem').write_bytes(pem)
            (folder/'signature.bin').write_bytes(signature_bytes(signature))
            subprocess.run(['/usr/bin/openssl', 'dgst', '-sha256', '-verify', str(folder/'public.pem'),
                            '-signature', str(folder/'signature.bin')], input=payload, check=True, timeout=15,
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        return
    if sys.platform != 'win32':raise ValueError('Native update verification requires Windows.')
    powershell = Path(os.environ['SystemRoot'])/'System32/WindowsPowerShell/v1.0/powershell.exe'
    # Only public data enters the environment. No browser value becomes PowerShell code.
    script = ("$ErrorActionPreference='Stop'; "
              "$csp=New-Object System.Security.Cryptography.CspParameters; $csp.ProviderType=24; "
              "$rsa=New-Object System.Security.Cryptography.RSACryptoServiceProvider -ArgumentList $csp; "
              "$rsa.PersistKeyInCsp=$false; try { "
              "$rsa.FromXmlString($env:DRIVE424_UPDATE_KEY); "
              "$hash=[Convert]::FromBase64String($env:DRIVE424_UPDATE_HASH); "
              "$sig=[Convert]::FromBase64String($env:DRIVE424_UPDATE_SIGNATURE); "
              "if(-not $rsa.VerifyHash($hash,[Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256'),$sig)){exit 1} "
              "} finally {$rsa.Dispose()}")
    xml = '<RSAKeyValue><Modulus>'+key['modulus']+'</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>'
    subprocess.run([str(powershell), '-NoProfile', '-NonInteractive', '-Command', script],
                   env=dict(os.environ, DRIVE424_UPDATE_KEY=xml,
                            DRIVE424_UPDATE_HASH=base64.b64encode(hashlib.sha256(payload).digest()).decode(),
                            DRIVE424_UPDATE_SIGNATURE=signature),
                   check=True, timeout=15, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
