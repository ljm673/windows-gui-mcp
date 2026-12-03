"""Detect *real* human input so automation never fights the user.

Two layers:

1. Low-level hooks (``WH_MOUSE_LL`` / ``WH_KEYBOARD_LL``) record the moment a
   **non-injected** input event arrives. Injected events — i.e. the ones this
   server sends via SendInput — are ignored, so our own clicks never look like
   user activity.
2. ``GetLastInputInfo`` fallback for when hooks cannot be installed (AV / policy
   / non-Windows). It cannot tell injected from real input, so we additionally
   ignore activity that happened right after we sent something ourselves.

Everything is best-effort: if detection fails we report "idle" so the server
keeps working rather than dead-locking.
"""

from __future__ import annotations

import ctypes
import json
import logging
import os
import sys
import threading
import time
from ctypes import wintypes
from pathlib import Path
from typing import Any

log = logging.getLogger("windows_gui_mcp.userpresence")

_IS_WINDOWS = sys.platform == "win32"
_LLMHF_INJECTED = 0x00000001
_LLKHF_INJECTED = 0x00000010
WH_KEYBOARD_LL = 13
WH_MOUSE_LL = 14
WM_QUIT = 0x0012

_lock = threading.Lock()
_last_user_input = 0.0  # monotonic timestamp of the latest real input
_last_self_input = 0.0  # monotonic timestamp of the latest input we injected
_hook_thread: threading.Thread | None = None
_hook_handles: list[int] = []
_hook_ok = False
_started = False

# --- settings.json bridge (the GUI owns the file) -------------------------- #
_SETTINGS_PATH = Path(os.environ.get("LOCALAPPDATA", Path.home())) / "windows_gui_mcp" / "settings.json"
_settings_cache: dict[str, Any] = {}
_settings_mtime: float = -1.0
_settings_lock = threading.Lock()


def settings_value(key: str, default: Any) -> Any:
    """Read a runtime tunable from settings.json (cached, mtime-invalidated)."""
    global _settings_cache, _settings_mtime
    try:
        mtime = _SETTINGS_PATH.stat().st_mtime
        if mtime != _settings_mtime:
            with _settings_lock:
                if mtime != _settings_mtime:
                    _settings_cache = json.loads(_SETTINGS_PATH.read_text(encoding="utf-8-sig"))
                    _settings_mtime = mtime
        return _settings_cache.get(key, default)
    except Exception:  # noqa: BLE001 - missing/corrupt file -> defaults
        return default


# --------------------------------------------------------------------------- #
# hooks
# --------------------------------------------------------------------------- #
class _POINT(ctypes.Structure):
    _fields_ = [("x", wintypes.LONG), ("y", wintypes.LONG)]


class _MSLLHOOKSTRUCT(ctypes.Structure):
    _fields_ = [
        ("pt", _POINT),
        ("mouseData", wintypes.DWORD),
        ("flags", wintypes.DWORD),
        ("time", wintypes.DWORD),
        ("dwExtraInfo", ctypes.c_size_t),
    ]


class _KBDLLHOOKSTRUCT(ctypes.Structure):
    _fields_ = [
        ("vkCode", wintypes.DWORD),
        ("scanCode", wintypes.DWORD),
        ("flags", wintypes.DWORD),
        ("time", wintypes.DWORD),
        ("dwExtraInfo", ctypes.c_size_t),
    ]


LRESULT = ctypes.c_ssize_t
HOOKPROC = ctypes.WINFUNCTYPE(LRESULT, ctypes.c_int, wintypes.WPARAM, wintypes.LPARAM)

_user32 = ctypes.WinDLL("user32", use_last_error=True) if _IS_WINDOWS else None
_kernel32 = ctypes.WinDLL("kernel32", use_last_error=True) if _IS_WINDOWS else None

if _IS_WINDOWS:
    # Explicit signatures: default ctypes guesses turn DWORD into signed int and
    # break SetWindowsHookEx (ERROR_MOD_NOT_FOUND / 126) and tick arithmetic.
    _kernel32.GetModuleHandleW.argtypes = [wintypes.LPCWSTR]
    _kernel32.GetModuleHandleW.restype = wintypes.HMODULE
    _kernel32.GetTickCount.restype = wintypes.DWORD

    _user32.SetWindowsHookExW.argtypes = [ctypes.c_int, HOOKPROC,
                                          wintypes.HMODULE, wintypes.DWORD]
    _user32.SetWindowsHookExW.restype = ctypes.c_void_p
    _user32.UnhookWindowsHookEx.argtypes = [ctypes.c_void_p]
    _user32.UnhookWindowsHookEx.restype = wintypes.BOOL
    _user32.CallNextHookEx.argtypes = [ctypes.c_void_p, ctypes.c_int,
                                       wintypes.WPARAM, wintypes.LPARAM]
    _user32.CallNextHookEx.restype = LRESULT
    _user32.GetMessageW.argtypes = [ctypes.POINTER(wintypes.MSG), wintypes.HWND,
                                    wintypes.UINT, wintypes.UINT]
    _user32.GetMessageW.restype = ctypes.c_int
    _user32.TranslateMessage.argtypes = [ctypes.POINTER(wintypes.MSG)]
    _user32.DispatchMessageW.argtypes = [ctypes.POINTER(wintypes.MSG)]
    _user32.GetLastInputInfo.argtypes = [ctypes.c_void_p]
    _user32.GetLastInputInfo.restype = wintypes.BOOL


def _mark_user_input() -> None:
    global _last_user_input
    with _lock:
        _last_user_input = time.monotonic()


def _mouse_proc(code, wparam, lparam):
    if code >= 0 and lparam:
        info = ctypes.cast(lparam, ctypes.POINTER(_MSLLHOOKSTRUCT)).contents
        if not info.flags & _LLMHF_INJECTED:
            _mark_user_input()
    return _user32.CallNextHookEx(0, code, wparam, lparam)


def _keyboard_proc(code, wparam, lparam):
    if code >= 0 and lparam:
        info = ctypes.cast(lparam, ctypes.POINTER(_KBDLLHOOKSTRUCT)).contents
        if not info.flags & _LLKHF_INJECTED:
            _mark_user_input()
    return _user32.CallNextHookEx(0, code, wparam, lparam)


_MOUSE_CB = HOOKPROC(_mouse_proc)
_KEY_CB = HOOKPROC(_keyboard_proc)


def _hook_thread_main(ready: threading.Event) -> None:
    global _hook_ok
    mod = _kernel32.GetModuleHandleW(None)
    handles: list[int] = []
    for hook_id, proc in ((WH_MOUSE_LL, _MOUSE_CB), (WH_KEYBOARD_LL, _KEY_CB)):
        handle = _user32.SetWindowsHookExW(hook_id, proc, mod, 0)
        if not handle:
            log.warning("SetWindowsHookEx(%s) failed: %s", hook_id,
                        ctypes.get_last_error())
            continue
        handles.append(handle)
    _hook_handles.extend(handles)
    _hook_ok = bool(handles)
    ready.set()
    if not handles:
        return

    msg = wintypes.MSG()
    # Message loop: required for low-level hooks to fire.
    while _user32.GetMessageW(ctypes.byref(msg), 0, 0, 0) > 0:
        _user32.TranslateMessage(ctypes.byref(msg))
        _user32.DispatchMessageW(ctypes.byref(msg))

    for handle in handles:
        _user32.UnhookWindowsHookEx(handle)
    _hook_handles.clear()
    _hook_ok = False


def start() -> bool:
    """Install the hooks once. Returns True when they are active."""
    global _hook_thread, _started
    if _started:
        return _hook_ok
    _started = True
    if not _IS_WINDOWS or os.environ.get("WGMCP_NO_INPUT_HOOK") == "1":
        log.info("input hooks disabled; falling back to GetLastInputInfo")
        return False
    if settings_value("input_hook_enabled", True) is False:
        log.info("input hooks disabled via settings.json; using GetLastInputInfo")
        return False

    # Seed with whatever the OS already knows so the first check is sane.
    with _lock:
        global _last_user_input
        _last_user_input = time.monotonic() - _api_idle_seconds()

    ready = threading.Event()
    _hook_thread = threading.Thread(target=_hook_thread_main, args=(ready,),
                                    daemon=True, name="wgmcp-inputhook")
    _hook_thread.start()
    ready.wait(timeout=2.0)
    return _hook_ok


# --------------------------------------------------------------------------- #
# fallback source
# --------------------------------------------------------------------------- #
class _LASTINPUTINFO(ctypes.Structure):
    _fields_ = [("cbSize", wintypes.UINT), ("dwTime", wintypes.DWORD)]


def _api_idle_seconds() -> float:
    """Seconds since the last input event of *any* origin (0.0 on failure)."""
    if not _IS_WINDOWS:
        return 0.0
    try:
        info = _LASTINPUTINFO()
        info.cbSize = ctypes.sizeof(_LASTINPUTINFO)
        if not _user32.GetLastInputInfo(ctypes.byref(info)):
            return 0.0
        now = int(_kernel32.GetTickCount()) & 0xFFFFFFFF
        delta_ms = (now - int(info.dwTime)) & 0xFFFFFFFF
        if delta_ms > 0x7FFFFFFF:  # clock wrapped -> treat as fresh input
            delta_ms = 0
        return delta_ms / 1000.0
    except Exception:  # noqa: BLE001
        return 0.0


# --------------------------------------------------------------------------- #
# public API
# --------------------------------------------------------------------------- #
def note_self_input() -> None:
    """Call right after *we* inject input, so the fallback can discount it."""
    global _last_self_input
    _last_self_input = time.monotonic()


def idle_seconds() -> float:
    """How long the human has been quiet (seconds). 0.0 == actively typing."""
    if _hook_ok:
        with _lock:
            last = _last_user_input
        return max(0.0, time.monotonic() - last)

    api_idle = _api_idle_seconds()
    if _last_self_input and time.monotonic() - _last_self_input < 0.5:
        # Whatever the API reports right now is (mostly) caused by us.
        return max(api_idle, time.monotonic() - _last_self_input)
    return api_idle


def is_user_busy(min_idle_seconds: float) -> bool:
    """True when the human used the mouse/keyboard more recently than the bar."""
    return idle_seconds() < min_idle_seconds


def wait_until_idle(min_idle_seconds: float, timeout_seconds: float) -> bool:
    """Block up to ``timeout_seconds`` waiting for the user to go quiet."""
    deadline = time.monotonic() + max(0.0, timeout_seconds)
    while True:
        if idle_seconds() >= min_idle_seconds:
            return True
        if time.monotonic() >= deadline:
            return False
        time.sleep(0.05)


def hooks_active() -> bool:
    return _hook_ok


def simulate_user_input() -> None:
    """Test helper: pretend a real (non-injected) input just happened."""
    _mark_user_input()
