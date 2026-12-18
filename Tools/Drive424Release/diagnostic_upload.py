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
from crash_report import collect as collect_crash, valid_symbol, LAUNCH_FAILURES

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
        elif rule == 'hex' and isinstance(item, str) and re.fullmatch(r'0x[0-9a-fA-F]{1,16}', item):result[key] = item
        elif rule == 'symbol' and valid_symbol(item):result[key] = item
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
    headers = samples = frames = 0
    previous = ''
    crash = False
    for line in lines:
        if len(line.encode()) > 4095:raise ValueError('Diagnostics record exceeds its limit.')
        value = json.loads(line)
        if not isinstance(value, dict) or value.get('type') not in schema:raise ValueError('Invalid diagnostic type.')
        kind = value['type']
        if kind == 'metadata':
            headers += 1
            if crash or headers > 2 or value.get('capture') == previous or value.get('capture') not in ('startup', 'car-setup'):raise ValueError('Invalid diagnostics header.')
            previous = value['capture'];samples = 0
        elif kind == 'sample':
            samples += 1
            if crash or not headers or samples > 255 or not 0 <= value.get('seconds', -1) <= 61:raise ValueError('Invalid diagnostics sample.')
        elif kind == 'crash':
            if crash or value.get('format') != 'drive424-crash-v1' or value.get('reason') not in ('unexpected-exit', 'launch-failed') or not 0 <= value.get('elapsedSeconds', -1) <= 14400 or type(value.get('bytesRead')) is not int or not 0 <= value['bytesRead'] <= 262144 or type(value.get('logTruncated')) is not bool or type(value.get('technicalTruncated')) is not bool:raise ValueError('Invalid crash summary.')
            if ('launchFailure' in value or 'processWasRunning' in value) and value['reason'] != 'launch-failed':raise ValueError('Invalid launch failure.')
            crash = True
        elif kind == 'crash-frame':
            frames += 1
            if not crash or frames > 64 or value.get('source') not in ('player', 'output') or not value.get('kind'):raise ValueError('Invalid crash frame.')
            if value['kind'] == 'stack-frame' and not any(value.get(key) for key in ('module', 'symbol', 'address')):raise ValueError('Invalid crash frame.')
        output.append(json.dumps(clean_fields(value, schema[kind]), separators=(',', ':'), ensure_ascii=False))
    if not headers and not crash:raise ValueError('Empty diagnostics.')
    result = gzip.compress(('\n'.join(output) + '\n').encode(), mtime=0)
    if len(result) > MAX_PACKED:raise ValueError('Compressed diagnostics exceeds its limit.')
    return result


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):return None


class DiagnosticUpload:
    def __init__(self, root, permission, owner, platform, track, build):
        self.permission = validate(permission, owner, platform, track, build)
        self.started = time.monotonic()
        self.until = self.started + (self.permission['expiresAt'] - self.permission['serverTime']) / 1000
        self.root = Path(root)
        self.report = self.root / 'diagnostics-transfer.jsonl'
        self.ready = self.root / 'diagnostics-transfer.ready'
        for path in (self.report, self.ready):path.unlink(missing_ok=True)
        self.closed = threading.Event()
        self.revision = 0
        self.attempts = 0
        self.state = 'waiting'
        self.thread = None
        self.process = None
        self.intentional = threading.Event()
        self.launch_failure = False
        self.launch_category = None
        self.process_was_running = None
        self.launch_outcome = threading.Event()
        self.launch_outcome.set()

    @property
    def arguments(self):
        return ['-drive424DiagnosticsPath', str(self.report), '-drive424DiagnosticsRun', self.permission['id']]

    def start(self, process, launching=False):
        self.process = process
        if launching:self.launch_outcome.clear()
        self.thread = threading.Thread(target=self._run, daemon=True)
        self.thread.start()

    def watch_laps(self, context, root):
        # Separate worker and cache so slow or offline support cannot block driving or crash capture.
        if context and self.permission and not self.closed.is_set():
            threading.Thread(target=self._watch_laps, args=(context, root, self.permission), daemon=True).start()

    def _watch_laps(self, context, root, grant):
        from lap_store import LapStore
        store = LapStore(root)
        track = grant['track']
        if context['accountUid'] != grant['accountUid'] or context['trackId'] != track:return
        scope = (context['sessionId'], track, context['releaseId'])
        competitions = {track:context['competition']['id']} if context.get('competition') else {}
        delivered = {}
        previous, sequence, failures = None, 0, 0
        def cancelled():return self.closed.is_set() or time.monotonic() >= self.until
        for _ in range(121):
            if cancelled() or sequence >= 128:return
            final = self.process.poll() is not None
            try:
                history = store.discover(grant['accountUid'], competitions, store.days(), cancelled,
                                         history=True, drive=scope, diagnostics=True)
                completed = history.get('completed', [])
                rows = [{key:lap[key] for key in ('lapId', 'timeStamp', 'lapTime', 'reason')} for lap in completed[:100]]
                state = dict(source='launcher', rows=rows, complete=history['complete'],
                             truncated=len(completed)>100, final=final)
                if not cancelled() and state != previous and (final or rows or not history['complete']):
                    # One batch per changed scan. Keep unacknowledged rows for the next change or exit.
                    changed = [row for row in rows if delivered.get(row['lapId']) != row]
                    sequence += 1
                    if self._send_laps(grant, dict(state, rows=changed, sequence=sequence)):
                        delivered.update((row['lapId'], row) for row in changed)
                        previous, failures = state, 0
                    else:
                        failures += 1
                        if failures >= 2:
                            previous, failures = state, 0
            except (OSError, ValueError, TypeError, KeyError):pass
            if final:return
            for _ in range(60):
                if self.closed.wait(2):return
                if self.process.poll() is not None:break

    def _send_laps(self, grant, body):
        request = urllib.request.Request('https://us-central1-perrinn-d5fc1.cloudfunctions.net/uploadDrive424LapDiagnostics',
            data=json.dumps(body, separators=(',', ':')).encode(), method='POST', headers={
                'Authorization': 'Drive424-Diagnostics ' + grant['id'] + '.' + grant['token'],
                'Content-Type': 'application/json'})
        try:
            with urllib.request.build_opener(NoRedirect()).open(request, timeout=10) as response:
                return response.status == 200
        except urllib.error.HTTPError as error:
            error.close()
            return False
        except OSError:return False

    def mark_stopping(self):
        self.intentional.set()

    def launch_succeeded(self):
        self.launch_outcome.set()

    def launch_failed(self, category='other'):
        self.launch_category = category if category in LAUNCH_FAILURES else 'other'
        self.process_was_running = self.process is not None and self.process.poll() is None
        self.launch_failure = True
        self.launch_outcome.set()
        if not self.thread and not self.closed.is_set():self.start(None)

    def close(self):
        self.closed.set()
        if self.thread:self.thread.join(timeout=.1)

    def snapshot(self, final=False, include_sent=False):
        if self.ready.is_symlink() or self.report.is_symlink() or not self.ready.is_file() or self.ready.stat().st_size > 512:return None
        marker = json.loads(self.ready.read_text())
        revision = marker.get('revision')
        if (marker.get('id') != self.permission['id'] or type(revision) is not int or revision not in (1, 2)
                or (revision <= self.revision and not include_sent) or marker.get('complete') is not True and not final):return None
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

    def crash_snapshot(self, code):
        records = collect_crash(self.root, code,
            time.monotonic() - self.started, 'launch-failed' if self.launch_failure else 'unexpected-exit',
            read_logs=self.process is not None, launch_failure=self.launch_category, process_was_running=self.process_was_running)
        previous = []
        try:
            snapshot = self.snapshot(final=True, include_sent=True)
            if snapshot:previous = [json.loads(line) for line in gzip.decompress(snapshot[1]).decode().splitlines()]
        except (OSError, ValueError, TypeError, KeyError):pass
        truncated = False
        # Keep headers and the newest samples, preserving total record/byte limits.
        for attempt in range(10):
            rows = previous + records
            raw = ('\n'.join(json.dumps(row, separators=(',', ':')) for row in rows)+'\n').encode()
            if len(rows) <= 512 and len(raw) <= MAX_RAW:
                try:return pack(raw)
                except ValueError:pass
            samples = [i for i, row in enumerate(previous) if row.get('type') == 'sample']
            if not samples:raise ValueError('Crash report exceeds its bounds.')
            remove = set(samples[:max(1, (len(samples)+1)//2)])
            previous = [row for i, row in enumerate(previous) if i not in remove]
            truncated = True;records[0]['telemetryTruncated'] = truncated
        raise ValueError('Crash report exceeds its work bound.')

    def _run(self):
        # The existing four-hour/7,200-check lifetime watches the owned process;
        # files are read only for completed snapshots or once after an unexpected exit.
        for check in range(7200):
            if self.closed.is_set() or time.monotonic() >= self.until:break
            code = self.process.poll() if self.process is not None else None
            final = self.process is None or code is not None
            # A startup exit must retain the launch handler's classification before sending once.
            if final and not self.launch_outcome.is_set():
                if self.closed.wait(2):break
                continue
            crashed = final and not self.intentional.is_set() and (self.launch_failure or code != 0)
            try:
                snapshot = (3, self.crash_snapshot(code)) if crashed else self.snapshot(final) if self.revision < 2 else None
                if snapshot and not self.closed.is_set():
                    revision, data = snapshot
                    # Two ordinary revisions retain their existing four-attempt budget;
                    # only a crash can use the two reserved additional attempts.
                    ceiling = 6 if revision == 3 else 4
                    if self.attempts >= ceiling:break
                    self.revision = revision
                    ok, status = self.send(revision, data)
                    if not ok and status in (409, 503) and self.attempts < ceiling and not self.closed.wait(2) and time.monotonic() < self.until:
                        ok, _ = self.send(revision, data)
                    self.state = 'stored' if ok else 'unavailable'
            except (OSError, ValueError, TypeError, KeyError):self.state = 'unavailable'
            if final or self.closed.wait(2):break
        self.permission = None
