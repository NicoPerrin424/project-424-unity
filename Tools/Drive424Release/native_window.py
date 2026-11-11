"""Bring only the fixed, already-started Unity simulation application to the front."""
import subprocess
import sys


def foreground(player, pid):
    if sys.platform == 'darwin':
        # Without -g, Launch Services activates the existing app; never use -n.
        subprocess.run(['/usr/bin/open', '-a', str(player.parents[2])],
                       check=True, timeout=5, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    elif sys.platform == 'win32':
        user32, hwnd, wintypes = owned_window(pid)
        user32.ShowWindow.argtypes = [wintypes.HWND, ctypes.c_int]
        user32.SetForegroundWindow.argtypes = [wintypes.HWND]
        user32.ShowWindow(hwnd, 9)  # Restore the simulation window if minimized.
        if not user32.SetForegroundWindow(hwnd):
            raise OSError('Windows did not allow the test window to take focus.')


def owned_window(pid):
    import ctypes
    from ctypes import wintypes
    user32 = ctypes.windll.user32
    callback_type = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
    user32.IsWindowVisible.argtypes = [wintypes.HWND]
    user32.EnumWindows.argtypes = [callback_type, wintypes.LPARAM]
    windows = []
    visited = 0

    @callback_type
    def collect(window, _):
        nonlocal visited
        visited += 1
        owner = wintypes.DWORD()
        user32.GetWindowThreadProcessId(window, ctypes.byref(owner))
        if owner.value == pid and user32.IsWindowVisible(window):
            windows.append(window)
            return False
        return visited < 512

    user32.EnumWindows(collect, 0)
    if not windows:
        raise OSError('The simulation window is not available.')
    return user32, windows[0], wintypes


def close_window(pid):
    user32, hwnd, wintypes = owned_window(pid)
    user32.PostMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
    if not user32.PostMessageW(hwnd, 0x0010, 0, 0):  # WM_CLOSE
        raise OSError('Windows did not accept the close request.')
