"""One revocable remembered browser for the current operating-system user."""
import hashlib
import hmac
from pathlib import Path
import re
import tempfile
import time
import sys
import ctypes


ORIGINS = frozenset(('https://perrinn.com', 'https://www.perrinn.com', 'http://localhost:4200', 'http://127.0.0.1:4200'))
LIFETIME = 30 * 24 * 60 * 60
FILENAME = 'browser-approval'


def fingerprint(origin, key):
    if not isinstance(key, str) or not re.fullmatch('[a-f0-9]{64}', key):
        raise ValueError('Invalid browser key.')
    return hashlib.sha256(f'{origin}\n{key}'.encode('ascii')).hexdigest()


def boot_clock():
    """A boot identity and uptime clock including sleep; unavailable fails closed."""
    try:
        if sys.platform == 'darwin':
            system = ctypes.CDLL('/usr/lib/libSystem.B.dylib')
            value = ctypes.create_string_buffer(64)
            size = ctypes.c_size_t(len(value))
            if system.sysctlbyname(b'kern.bootsessionuuid', value, ctypes.byref(size), None, 0):
                return None
            boot = value.value.decode('ascii').replace('-', '').lower()
            class Timebase(ctypes.Structure):
                _fields_ = [('numer', ctypes.c_uint32), ('denom', ctypes.c_uint32)]
            base = Timebase()
            if system.mach_timebase_info(ctypes.byref(base)) or not base.denom:
                return None
            system.mach_continuous_time.restype = ctypes.c_uint64
            clock = lambda: system.mach_continuous_time() * base.numer // base.denom // 1000000
        elif sys.platform == 'win32':
            class BootEnvironment(ctypes.Structure):
                _fields_ = [('identifier', ctypes.c_ubyte * 16), ('firmware', ctypes.c_uint32),
                            ('flags', ctypes.c_uint64)]
            info = BootEnvironment()
            ntdll = ctypes.WinDLL('ntdll')
            query = ntdll.NtQuerySystemInformation
            query.argtypes = [ctypes.c_uint32, ctypes.c_void_p, ctypes.c_uint32, ctypes.c_void_p]
            query.restype = ctypes.c_int32
            if query(90, ctypes.byref(info), ctypes.sizeof(info), None) < 0:
                return None
            boot = bytes(info.identifier).hex()
            system = ctypes.WinDLL('kernel32')
            system.GetTickCount64.restype = ctypes.c_uint64
            clock = lambda: system.GetTickCount64()
        elif sys.platform.startswith('linux'):
            boot = Path('/proc/sys/kernel/random/boot_id').read_text().strip().replace('-', '')
            clock = lambda: time.clock_gettime_ns(time.CLOCK_BOOTTIME) // 1000000
        else:
            return None
        if not re.fullmatch('[a-f0-9]{32}', boot) or boot == '0' * 32:
            return None
        return boot, clock
    except (OSError, AttributeError, ValueError, UnicodeError):
        return None


class BrowserApproval:
    def __init__(self, root):
        self.path = Path(root) / FILENAME
        self.clock = boot_clock()

    def accepts(self, digest):
        if not self.clock:
            return False
        try:
            with self.path.open('rb') as source:
                record = source.read(256)
            match = re.fullmatch(rb'2 ([a-f0-9]{32}) (\d{1,16}) (\d{1,16}) ([a-f0-9]{64})\n', record)
            if not match or match[1].decode('ascii') != self.clock[0]:
                return False
            started, expires = int(match[2]), int(match[3])
            return (expires - started == LIFETIME * 1000
                    and started <= self.clock[1]() < expires
                    and hmac.compare_digest(match[4], digest.encode('ascii')))
        except (OSError, ValueError):
            return False

    def remember(self, digest):
        if not self.clock:
            return False
        started = self.clock[1]()
        expires = started + LIFETIME * 1000
        record = tempfile.NamedTemporaryFile(dir=self.path.parent, delete=False)
        temporary = Path(record.name)
        try:
            with record:
                record.write(f'2 {self.clock[0]} {started} {expires} {digest}\n'.encode('ascii'))
            temporary.replace(self.path)
        finally:
            temporary.unlink(missing_ok=True)
        return True

    def forget(self):
        self.path.unlink(missing_ok=True)
