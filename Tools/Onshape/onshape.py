#!/usr/bin/env python3
"""Fetch the 424 assembly using credentials stored outside all Git repositories."""

import argparse
import base64
import getpass
import hashlib
import hmac
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import stat
import sys
import tempfile
import time
from datetime import datetime, timezone
from email.utils import formatdate
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode, urlsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener


REPO = Path(__file__).resolve().parents[2]
CREDENTIALS = Path.home() / '.config/perrinn424/onshape-credentials.json'
SOURCE = ('https://cad.onshape.com/documents/c8905acd70323eec613f31b0'
          '/w/c09f0d62bd4be415f42f5f59/e/003f7beb75631d4547f9e8fa')
ORIGIN = 'https://cad.onshape.com'
API = '/api/v12'


class OnshapeError(Exception):
    """An error safe to display without exposing request or credential data."""


def credential_path(path=CREDENTIALS):
    path = path.expanduser().resolve()
    # Also reject a user's dotfiles Git repository, not just this project.
    if path == REPO or REPO in path.parents:
        raise OnshapeError('Credentials must be stored outside the project.')
    if any((parent / '.git').exists() for parent in path.parents):
        raise OnshapeError('Credential location is inside a Git repository.')
    return path


def configure(replace=False):
    path = credential_path()
    if path.exists() and not replace:
        raise OnshapeError('Credentials already exist. Use configure --replace to replace them.')
    if not sys.stdin.isatty():
        raise OnshapeError('Run configure in your own interactive terminal; do not send keys in chat.')
    access = getpass.getpass('Onshape access key (hidden): ').strip()
    secret = getpass.getpass('Onshape secret key (hidden): ').strip()
    if not access or not secret:
        raise OnshapeError('Both keys are required; nothing was saved.')
    path.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    path.parent.chmod(0o700)
    fd, temporary = tempfile.mkstemp(dir=path.parent)
    try:
        with os.fdopen(fd, 'w') as handle:
            json.dump({'access_key': access, 'secret_key': secret}, handle)
        os.replace(temporary, path)
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)
    print('Credentials saved outside Git with owner-only file access (0600).')


def load_credentials(path=CREDENTIALS):
    path = credential_path(path)
    try:
        info = path.stat()
        if not stat.S_ISREG(info.st_mode) or info.st_uid != os.getuid():
            raise OnshapeError('Credential file must be a regular file owned by your account.')
        if stat.S_IMODE(info.st_mode) & 0o077:
            raise OnshapeError('Credential file is accessible to other users. Set its permissions to 0600.')
        data = json.loads(path.read_text())
        access, secret = data['access_key'], data['secret_key']
        if not all(isinstance(value, str) and value.strip() for value in (access, secret)):
            raise ValueError()
        return access, secret
    except FileNotFoundError:
        raise OnshapeError('No local credentials. Run: python3 Tools/Onshape/onshape.py configure') from None
    except (ValueError, KeyError, TypeError):
        raise OnshapeError('Credential file is invalid; rerun configure --replace.') from None


def assembly_path(source):
    url = urlsplit(source)
    if url.scheme != 'https' or url.netloc != 'cad.onshape.com' or url.query or url.fragment:
        raise OnshapeError('Use a cad.onshape.com assembly URL without query parameters or fragments.')
    match = re.fullmatch(r'/documents/([a-f0-9]{24})/([wv])/([a-f0-9]{24})/e/([a-f0-9]{24})', url.path)
    if not match:
        raise OnshapeError('Expected an Onshape workspace or version assembly link.')
    did, kind, context, eid = match.groups()
    return did, f'{API}/assemblies/d/{did}/{kind}/{context}/e/{eid}'


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        # Never let urllib forward an Authorization header to another origin.
        return None


class Client:
    def __init__(self, access, secret):
        self.access = access
        self.secret = secret
        self.opener = build_opener(NoRedirect())

    def request(self, path, payload=None, binary=False):
        url = urlsplit(ORIGIN + path)
        if url.scheme != 'https' or url.netloc != 'cad.onshape.com' or not path.startswith(API + '/'):
            raise OnshapeError('Refusing to send credentials outside the Onshape API.')
        method = 'GET' if payload is None else 'POST'
        content_type = 'application/json'
        date, nonce = formatdate(usegmt=True), secrets.token_hex(16)
        message = '\n'.join((method, nonce, date, content_type, url.path, url.query, '')).lower()
        signature = base64.b64encode(hmac.new(self.secret.encode(), message.encode(), hashlib.sha256).digest()).decode()
        headers = {
            'Accept': 'application/octet-stream' if binary else 'application/json',
            'Content-Type': content_type,
            'Date': date,
            'On-Nonce': nonce,
            'Authorization': f'On {self.access}:HmacSHA256:{signature}',
            'User-Agent': 'PERRINN424-Onshape/0.1',
        }
        body = None if payload is None else json.dumps(payload).encode()
        try:
            response = self.opener.open(Request(ORIGIN + path, data=body, headers=headers, method=method), timeout=90)
            if binary:
                return response
            with response:
                return json.load(response)
        except HTTPError as error:
            code = error.code
            error.close()
            hints = {401: 'Check the local API keys and computer clock.',
                     403: 'Check document access and API key permissions.',
                     429: 'Onshape rate limit reached; retry later.'}
            if 300 <= code < 400:
                raise OnshapeError('Onshape returned a redirect; stopped without forwarding credentials.') from None
            raise OnshapeError(f'Onshape returned HTTP {code}. ' + hints.get(code, 'Request failed.')) from None
        except (URLError, TimeoutError, OSError):
            raise OnshapeError('Could not reach Onshape. Check your connection and retry.') from None
        except ValueError:
            raise OnshapeError('Onshape returned an unexpected response.') from None


def output_folder():
    root = REPO / 'Private/Onshape'
    if REPO / 'Private' not in root.resolve().parents:
        raise OnshapeError('Private/Onshape must not point outside the ignored Private folder.')
    stamp = datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%SZ')
    folder = root / f'{stamp}-{secrets.token_hex(3)}'
    folder.mkdir(parents=True)
    return folder


def inspect(client, path, folder):
    query = urlencode({'includeMateFeatures': 'false', 'includeNonSolids': 'false',
                       'includeMateConnectors': 'false', 'excludeSuppressed': 'true'})
    assembly = client.request(path + '?' + query)
    (folder / 'assembly.json').write_text(json.dumps(assembly, indent=2))
    root = assembly.get('rootAssembly', {})
    print(f"Assembly retrieved: {len(root.get('instances', []))} top-level instances; "
          f"{len(assembly.get('parts', []))} part definitions.")


def download(client, path, document, folder, resolution, timeout):
    translation = client.request(path + '/export/gltf', {
        'meshParams': {'resolution': resolution, 'unit': 'METER'},
        'storeInDocument': False,
    })
    translation_id = translation.get('id')
    if not isinstance(translation_id, str) or not re.fullmatch('[a-f0-9]{24}', translation_id):
        raise OnshapeError('Onshape did not return a valid translation ID.')
    print('Geometry export requested; waiting for Onshape.')
    deadline = time.monotonic() + timeout
    interval = 2
    while translation.get('requestState') not in ('DONE', 'FAILED'):
        if time.monotonic() >= deadline:
            raise OnshapeError('Export timed out; no CAD document changes were made.')
        time.sleep(min(interval, max(0, deadline - time.monotonic())))
        translation = client.request(f'{API}/translations/{translation_id}')
        interval = min(interval * 1.5, 15)
    if translation.get('requestState') != 'DONE':
        raise OnshapeError('Onshape could not translate the assembly. Check the assembly in Onshape.')
    ids = translation.get('resultExternalDataIds') or []
    if not ids:
        raise OnshapeError('Export completed without downloadable external data.')
    for index, foreign_id in enumerate(ids, 1):
        if not isinstance(foreign_id, str) or not re.fullmatch('[a-fA-F0-9-]+', foreign_id):
            raise OnshapeError('Onshape returned an unexpected external data ID.')
        temporary = folder / f'geometry-{index}.part'
        try:
            with client.request(f'{API}/documents/d/{document}/externaldata/{foreign_id}', binary=True) as response:
                prefix = response.read(4)
                suffix = '.zip' if prefix.startswith(b'PK') else '.glb' if prefix == b'glTF' else '.gltf' if prefix.lstrip().startswith(b'{') else '.bin'
                with temporary.open('xb') as handle:
                    handle.write(prefix)
                    shutil.copyfileobj(response, handle)
            destination = temporary.with_suffix(suffix)
            temporary.rename(destination)
            print(f'Downloaded {destination.name} ({destination.stat().st_size:,} bytes).')
        finally:
            temporary.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='command', required=True)
    setup = commands.add_parser('configure', help='Enter keys privately in your own terminal')
    setup.add_argument('--replace', action='store_true')
    for command in ('inspect', 'download'):
        action = commands.add_parser(command)
        action.add_argument('--source', default=SOURCE)
        if command == 'download':
            action.add_argument('--resolution', choices=('COARSE', 'MEDIUM', 'FINE'), default='MEDIUM')
            action.add_argument('--timeout', type=int, default=900, help='Export wait limit in seconds')
    args = parser.parse_args()
    try:
        if args.command == 'configure':
            configure(args.replace)
            return 0
        document, path = assembly_path(args.source)
        if args.command == 'download' and args.timeout <= 0:
            raise OnshapeError('--timeout must be positive.')
        client = Client(*load_credentials())
        folder = output_folder()
        inspect(client, path, folder)
        if args.command == 'download':
            download(client, path, document, folder, args.resolution, args.timeout)
        print(f'Local output: {folder.relative_to(REPO)} (ignored by Git).')
        return 0
    except OnshapeError as error:
        print(f'Error: {error}', file=sys.stderr)
    except (OSError, ValueError, TypeError, KeyError):
        # Do not print raw server bodies, request headers, or credential file contents.
        print('Error: Local file or response processing failed; no credential details were logged.', file=sys.stderr)
    except KeyboardInterrupt:
        print('\nCancelled.', file=sys.stderr)
    return 1


if __name__ == '__main__':
    sys.exit(main())
