"""Bounded, diagnostic-only upload. No Firebase credentials, raw engine logs or arbitrary URLs."""
import gzip
import hashlib
import json
import math
from pathlib import Path
import re
import threading
import time
import urllib.error
import urllib.request

URL = 'https://us-central1-perrinn-d5fc1.cloudfunctions.net/uploadDrive424Diagnostics'
MAX_RAW = 2 * 1024 * 1024
MAX_PACKED = 256 * 1024


def validate(value, owner, platform, track, build):
    now = value.get('serverTime') if isinstance(value, dict) else None
    if (not isinstance(value, dict) or set(value) != {'version', 'id', 'token', 'accountUid', 'platform', 'track', 'buildNumber', 'expiresAt', 'serverTime'}
            or type(value.get('version')) is not int or value.get('version') != 1 or not isinstance(owner,str) or not owner or value.get('accountUid') != owner or value.get('platform') != platform
            or value.get('track') != track or value.get('buildNumber') != build
            or not isinstance(value.get('id'),str) or not isinstance(value.get('token'),str) or not re.fullmatch('[a-f0-9]{32}', value.get('id', '')) or not re.fullmatch('[a-f0-9]{64}', value.get('token', ''))
            or type(now) not in (int,float) or not math.isfinite(now) or now <= 0 or type(value.get('expiresAt')) is not int or not now < value['expiresAt'] <= now + 14405000):
        raise ValueError('Invalid diagnostics permission.')
    return dict(value)


def clean_fields(value, schema):
    if not isinstance(value, dict):raise ValueError('Invalid diagnostics.')
    result = {}
    for key, rule in schema.items():
        if key not in value:continue
        item = value[key]
        if isinstance(rule, dict):result[key] = clean_fields(item, rule)
        elif rule == 'bool' and type(item) is bool:result[key] = item
        elif rule == 'number' and type(item) in (int, float) and math.isfinite(item) and abs(item) <= 2147483647:result[key] = item
        elif rule == 'label' and isinstance(item, str):
            result[key] = item if (len(item) <= 160 and re.fullmatch(r'[A-Za-z0-9 _.,;:()\[\]/+\-=]*', item)
                and not re.search(r'https?:|Bearer|Firebase |eyJ[A-Za-z0-9_-]{15}', item, re.I)) else 'unavailable'
        elif rule == 'utc' and isinstance(item, str) and len(item) <= 40 and re.fullmatch(r'\d{4}-\d\d-\d\dT[0-9:.]+Z', item):result[key] = item
        elif isinstance(rule, list) and item in rule:result[key] = item
        else:raise ValueError('Invalid diagnostics field.')
    return result


def pack(raw):
    if not raw or len(raw) > MAX_RAW:raise ValueError('Diagnostics exceeds its limit.')
    lines = raw.decode('utf-8').rstrip().split('\n')
    if len(lines) > 512:raise ValueError('Diagnostics exceeds its record limit.')
    schema_file = Path(__file__).with_name('diagnostic_schema.json')
    if schema_file.stat().st_size > 16384:raise ValueError('Invalid diagnostic schema.')
    schema = json.loads(schema_file.read_text())
    output = []
    for line in lines:
        if len(line.encode()) > 4095:raise ValueError('Diagnostics record exceeds its limit.')
        value = json.loads(line)
        if not isinstance(value, dict) or value.get('type') not in schema:raise ValueError('Invalid diagnostic type.')
        output.append(json.dumps(clean_fields(value, schema[value['type']]), separators=(',', ':'), ensure_ascii=False))
    result = gzip.compress(('\n'.join(output) + '\n').encode(), mtime=0)
    if len(result) > MAX_PACKED:raise ValueError('Compressed diagnostics exceeds its limit.')
    return result


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):return None


class DiagnosticUpload:
    def __init__(self, root, permission, owner, platform, track, build):
        self.permission = validate(permission, owner, platform, track, build)
        self.until = time.monotonic() + (self.permission['expiresAt'] - self.permission['serverTime']) / 1000
        self.root = Path(root)
        self.report = self.root / 'diagnostics-transfer.jsonl'
        self.ready = self.root / 'diagnostics-transfer.ready'
        for path in (self.report, self.ready):path.unlink(missing_ok=True)
        self.closed = threading.Event()
        self.revision = 0
        self.attempts = 0
        self.state = 'waiting'
        self.thread = None

    @property
    def arguments(self):
        return ['-drive424DiagnosticsPath', str(self.report), '-drive424DiagnosticsRun', self.permission['id']]

    def start(self, process):
        self.process = process
        self.thread = threading.Thread(target=self._run, daemon=True)
        self.thread.start()

    def close(self):
        self.closed.set()
        if self.thread:self.thread.join(timeout=.1)

    def snapshot(self, final=False):
        if self.ready.is_symlink() or self.report.is_symlink() or not self.ready.is_file() or self.ready.stat().st_size > 512:return None
        marker = json.loads(self.ready.read_text())
        revision = marker.get('revision')
        if (marker.get('id') != self.permission['id'] or type(revision) is not int or revision not in (1, 2)
                or revision <= self.revision or marker.get('complete') is not True and not final):return None
        size = marker.get('size')
        if type(size) is not int or not 0 < size <= MAX_RAW or not self.report.is_file() or self.report.stat().st_size != size:return None
        with self.report.open('rb') as stream:raw = stream.read(MAX_RAW + 1)
        if len(raw) != size or hashlib.sha256(raw).hexdigest() != marker.get('sha256'):return None
        return revision, pack(raw)

    def send(self, revision, data):
        request = urllib.request.Request(URL, data=data, method='POST', headers={
            'Authorization': 'Drive424-Diagnostics ' + self.permission['id'] + '.' + self.permission['token'],
            'Content-Type': 'application/octet-stream', 'X-Drive424-Revision': str(revision)})
        self.attempts += 1
        try:
            with urllib.request.build_opener(NoRedirect()).open(request, timeout=10) as response:
                raw = response.read(4097)
                return response.status == 200 and len(raw) <= 4096 and json.loads(raw).get('status') == 'stored', response.status
        except urllib.error.HTTPError as error:
            error.close()
            return False, error.code
        except (OSError, ValueError):return False, 503

    def _run(self):
        # At most 7,200 local marker checks, two report revisions and four HTTPS
        # attempts over four hours. No directory scans or persistent retry queue.
        for check in range(7200):
            if self.closed.is_set() or time.monotonic() >= self.until:break
            final = self.process.poll() is not None
            try:
                snapshot = self.snapshot(final)
                if snapshot:
                    revision, data = snapshot
                    self.revision = revision
                    ok, status = self.send(revision, data)
                    if not ok and status in (409, 503) and not self.closed.wait(2) and time.monotonic() < self.until:
                        ok, _ = self.send(revision, data)
                    self.state = 'stored' if ok else 'unavailable'
            except (OSError, ValueError, TypeError, KeyError):self.state = 'unavailable'
            if final or self.revision == 2 or self.closed.wait(2):break
        self.permission = None  # Discard the diagnostic-only capability.
