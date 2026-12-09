"""Extract bounded technical crash evidence; never return raw messages or paths."""
from collections import deque
import math
import os
from pathlib import Path
import re
import stat

LAUNCH_FAILURES = ('session-handoff', 'radio-setup', 'appearance-setup', 'setup-mailbox', 'process-start', 'startup-wait', 'startup-timeout', 'request-cancelled', 'request-data', 'result-missing', 'result-read', 'appearance-mismatch', 'circuit-open-failed', 'session-rejected', 'circuit-mismatch', 'settings-mismatch', 'reference-check', 'other')


def launch_failure(error, stage):
    if stage == 'startup-wait':
        if isinstance(error, TimeoutError):return 'startup-timeout'
        if isinstance(error, OSError) and error.args == ('Cancelled.',):return 'request-cancelled'
        if isinstance(error, ValueError) and error.args == ('Unexpected connection data.',):return 'request-data'
    return stage if stage in LAUNCH_FAILURES else 'other'


MAX_TAIL = 128 * 1024
MAX_LINES = 2048
MAX_TECHNICAL = 64
MODULES = ('UnityPlayer', 'GameAssembly', 'Drive424', 'mono-2.0-bdwgc', 'openxr_loader',
           'UnityOpenXR', 'vrclient_x64', 'nvwgf2umx', 'nvldumdx', 'nvoglv64',
           'd3d11', 'd3d12', 'dxgi', 'ntdll', 'KERNELBASE', 'KERNEL32', 'other')
EXCEPTIONS = ('AccessViolationException', 'OutOfMemoryException', 'NullReferenceException',
              'InvalidOperationException', 'ArgumentException', 'ArgumentNullException',
              'IndexOutOfRangeException', 'DllNotFoundException', 'EntryPointNotFoundException',
              'TypeLoadException', 'MissingMethodException', 'NotSupportedException',
              'IOException', 'FileNotFoundException', 'BadImageFormatException', 'StackOverflowException')
SYMBOL = re.compile(r'(?:(?:UnityEngine|Unity|Perrinn|Perrinn424|VehiclePhysics|System|Microsoft)\.[A-Za-z0-9_.$:<>+`-]+|(?:mono_|il2cpp::|UnityPlayer::)[A-Za-z0-9_.$:<>+`-]+)')
SECRET = re.compile(r'Bearer|Firebase|eyJ[A-Za-z0-9_-]{15}', re.I)
HEX = re.compile(r'0x[0-9a-fA-F]{1,16}')
MODULE = re.compile(r'(?<![A-Za-z0-9_])('+'|'.join(re.escape(m) for m in MODULES[:-1])+r')(?:\.dll|\.exe)?(?![A-Za-z0-9_])', re.I)
KINDS = (
    ('access-violation', re.compile(r'access violation|accessviolationexception|invalid address', re.I)),
    ('out-of-memory', re.compile(r'out of memory|outofmemoryexception|could not allocate memory', re.I)),
    ('native-crash', re.compile(r'^\s*(?:Crash!!!|Caught fatal signal|SIGSEGV|SIGABRT)', re.I)),
    ('fatal-error', re.compile(r'^\s*(?:Fatal error|Fatal Error|FATAL:)')),
    ('graphics-failure', re.compile(r'DXGI_ERROR_DEVICE_(?:REMOVED|HUNG|RESET)|D3D11 device.*(?:lost|failed)|failed to create graphics device', re.I)),
    ('xr-failure', re.compile(r'\bXR_ERROR_[A-Z_]+\b')),
    ('loader-failure', re.compile(r'DllNotFoundException|BadImageFormatException|failed to load.*(?:dll|library)', re.I)),
)


def valid_symbol(value):
    return isinstance(value, str) and len(value) <= 160 and bool(SYMBOL.fullmatch(value)) and not SECRET.search(value)


def tail(path):
    """Read only a fixed regular file, at most 128 KiB, with no directory scan."""
    descriptor = None
    try:
        if path.is_symlink():return b'', False
        descriptor = os.open(str(path), os.O_RDONLY | getattr(os, 'O_NOFOLLOW', 0) | getattr(os, 'O_NONBLOCK', 0))
        info = os.fstat(descriptor)
        if not stat.S_ISREG(info.st_mode):return b'', False
        offset = max(0, info.st_size - MAX_TAIL)
        os.lseek(descriptor, offset, os.SEEK_SET)
        raw = os.read(descriptor, MAX_TAIL)
        if offset:raw = raw.partition(b'\n')[2]
        return raw, bool(offset)
    except OSError:
        return b'', False
    finally:
        if descriptor is not None:os.close(descriptor)


def technical(line, source):
    if len(line.encode('utf-8')) > 4095:return None
    event = {'type': 'crash-frame', 'source': source}
    kind = next((name for name, pattern in KINDS if pattern.search(line)), None)
    exception = next((name for name in EXCEPTIONS if re.search(r'\b'+name+r'\b', line)), None)
    stack = re.match(r'^\s*(?:at\s+|0x[0-9a-fA-F]+\s|\[0x[0-9a-fA-F]+\]\s)', line)
    if not kind and not exception and not stack:return None
    event['kind'] = kind or ('managed-exception' if exception else 'stack-frame')
    if exception:event['exception'] = exception
    if stack:
        module = MODULE.search(line)
        if module:event['module'] = next(m for m in MODULES if m.lower() == module[1].lower())
        address = HEX.search(line)
        if address:event['address'] = address[0].lower()
        # A stack identifier stops before its argument list. Messages/arguments,
        # source paths, file names and line text never enter the payload.
        symbol = SYMBOL.search(line)
        if symbol and valid_symbol(symbol[0]):event['symbol'] = symbol[0]
        offset = re.search(r'\+\s*(0x[0-9a-fA-F]{1,16})\b', line)
        if offset:event['offset'] = offset[1].lower()
        if event['kind'] == 'stack-frame' and not any(event.get(key) for key in ('module', 'symbol', 'address')):return None
    return event


def collect(root, return_code, elapsed, reason='unexpected-exit', read_logs=True, launch_failure=None, process_was_running=None):
    if reason not in ('unexpected-exit', 'launch-failed'):raise ValueError('Invalid crash reason.')
    records, seen, count, total, truncated = deque(maxlen=MAX_TECHNICAL), set(), 0, 0, False
    logs = (('player.log', 'player'), ('player-output.log', 'output')) if read_logs else ()
    for filename, source in logs:
        raw, clipped = tail(Path(root)/filename)
        total += len(raw);truncated |= clipped
        lines = raw.decode('utf-8', errors='replace').splitlines()
        truncated |= len(lines) > MAX_LINES
        for line in lines[-MAX_LINES:]:
            event = technical(line, source)
            if not event:continue
            identity = tuple(event.items())
            if identity in seen:continue
            # Keep deduplication bounded independently of the number of lines.
            if len(seen) >= MAX_TECHNICAL:seen.clear()
            seen.add(identity);count += 1;records.append(event)
    seconds = min(14400, max(0, elapsed)) if isinstance(elapsed, (int, float)) and math.isfinite(elapsed) else 0
    summary = dict(type='crash', format='drive424-crash-v1', reason=reason, elapsedSeconds=round(seconds, 3),
                   bytesRead=total, logTruncated=truncated, technicalTruncated=count > MAX_TECHNICAL)
    if launch_failure is not None:
        if reason != 'launch-failed' or launch_failure not in LAUNCH_FAILURES or type(process_was_running) is not bool:raise ValueError('Invalid launch failure.')
        summary['launchFailure'] = launch_failure
        summary['processWasRunning'] = process_was_running
    if type(return_code) is int:summary['exitCode'] = f'0x{return_code & 0xffffffff:08x}'
    return [summary, *records]
