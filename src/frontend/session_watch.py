"""Verrouillage de la session Windows, reçu par message (WM_WTSSESSION_CHANGE) : aucun sondage."""
import ctypes
from ctypes import wintypes

from PySide6.QtCore import QAbstractNativeEventFilter, QCoreApplication, QEvent, QObject, Signal

WM_WTSSESSION_CHANGE = 0x02B1
WTS_SESSION_LOCK, WTS_SESSION_UNLOCK = 7, 8
EVENT_SYSTEM_FOREGROUND = 0x0003
WTS_SESSION_INFO_EX, WTS_SESSIONSTATE_UNLOCK = 25, 1

WinEventProc = ctypes.WINFUNCTYPE(None, ctypes.c_void_p, ctypes.c_uint, ctypes.c_void_p, ctypes.c_long, ctypes.c_long,
                                  ctypes.c_uint, ctypes.c_uint)


def register(hwnd):
    return bool(ctypes.windll.wtsapi32.WTSRegisterSessionNotification(ctypes.c_void_p(hwnd), 0))


def unregister(hwnd):
    ctypes.windll.wtsapi32.WTSUnRegisterSessionNotification(ctypes.c_void_p(hwnd))


def session_unlocked():
    """Vrai seulement si Windows dit la session courante déverrouillée (WTSINFOEXW.SessionFlags)."""
    wts = ctypes.WinDLL('wtsapi32')
    buffer, size = ctypes.c_void_p(), wintypes.DWORD()
    if not wts.WTSQuerySessionInformationW(None, wintypes.DWORD(0xFFFFFFFF), WTS_SESSION_INFO_EX, ctypes.byref(buffer),
                                           ctypes.byref(size)):
        return False
    try:
        # Level, alignement, SessionId, SessionState, SessionFlags.
        return size.value >= 20 and ctypes.c_long.from_address(buffer.value + 16).value == WTS_SESSIONSTATE_UNLOCK
    finally:
        wts.WTSFreeMemory.argtypes = [ctypes.c_void_p]
        wts.WTSFreeMemory(buffer)


def hook_foreground(callback):
    hooker = ctypes.WinDLL('user32').SetWinEventHook
    hooker.restype = ctypes.c_void_p
    hooker.argtypes = [ctypes.c_uint, ctypes.c_uint, ctypes.c_void_p, WinEventProc, ctypes.c_ulong, ctypes.c_ulong,
                       ctypes.c_uint]
    return hooker(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, None, callback, 0, 0, 0)


def unhook(handle):
    function = ctypes.WinDLL('user32').UnhookWinEvent
    function.argtypes = [ctypes.c_void_p]
    function(handle)


class _Filter(QAbstractNativeEventFilter):
    def __init__(self, owner):
        super().__init__()
        self.owner = owner

    def nativeEventFilter(self, event_type, message):
        if event_type == b'windows_generic_MSG':
            msg = wintypes.MSG.from_address(int(message))
            if msg.message == WM_WTSSESSION_CHANGE:
                self.owner.handle(msg.wParam)
        return False, 0


class SessionWatch(QObject):
    lockedChanged = Signal(bool)

    def __init__(self, window, parent=None):
        super().__init__(parent)
        self.window = window
        self.locked = False
        self.registered = False
        self.hwnd = 0
        self.hook = None
        self.callback = WinEventProc(lambda *args: self.check_unlocked())
        self.filter = _Filter(self)
        QCoreApplication.instance().installNativeEventFilter(self.filter)
        window.installEventFilter(self)
        self.register()

    def register(self):
        hwnd = int(self.window.winId())
        if self.registered and hwnd == self.hwnd:
            return
        if self.registered:
            unregister(self.hwnd)
        self.hwnd = hwnd
        self.registered = register(hwnd)
        if not self.registered:
            self.set_locked(False)  # sans notification, le déverrouillage ne serait jamais vu : rien ne s'arrête

    def eventFilter(self, watched, event):
        kind = event.type()
        # La fenêtre recréée a un nouveau HWND : l'abonnement de l'ancien est perdu.
        if kind == QEvent.WinIdChange or (kind == QEvent.PlatformSurface
                                          and event.surfaceEventType().name == 'SurfaceCreated'):
            self.register()
        return False

    def handle(self, code):
        if code == WTS_SESSION_LOCK and self.registered:
            self.set_locked(True)
        elif code == WTS_SESSION_UNLOCK:
            self.set_locked(False)

    def check_unlocked(self):
        """Filet : un déverrouillage non reçu est rattrapé au premier changement de premier plan."""
        if self.locked and session_unlocked():
            self.set_locked(False)

    def set_locked(self, locked):
        if locked == self.locked:
            return
        self.locked = locked
        if locked:
            self.hook = hook_foreground(self.callback)
        else:
            self.release_hook()
        self.lockedChanged.emit(locked)

    def release_hook(self):
        if self.hook:
            unhook(self.hook)
            self.hook = None

    def stop(self):
        self.release_hook()
        if self.registered:
            unregister(self.hwnd)
            self.registered = False
        self.window.removeEventFilter(self)
        QCoreApplication.instance().removeNativeEventFilter(self.filter)
