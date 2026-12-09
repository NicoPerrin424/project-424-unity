"""OS performance-counter milliseconds, shared with Unity's Stopwatch on this boot."""
import sys
import time

if sys.platform == 'darwin':
    # Python before 3.10 subtracts a process-specific origin from time.monotonic().
    # Use the same raw Mach performance counter as the Unity Mono runtime.
    import ctypes
    class _Timebase(ctypes.Structure):
        _fields_ = [('numer', ctypes.c_uint32), ('denom', ctypes.c_uint32)]
    _system = ctypes.CDLL('/usr/lib/libSystem.B.dylib')
    _system.mach_absolute_time.restype = ctypes.c_uint64
    _base = _Timebase()
    if _system.mach_timebase_info(ctypes.byref(_base)) != 0 or not _base.denom:
        raise RuntimeError('Monotonic performance counter unavailable.')
    def milliseconds():
        return _system.mach_absolute_time() * _base.numer // _base.denom // 1000000
else:
    def milliseconds():
        return time.monotonic_ns() // 1000000
