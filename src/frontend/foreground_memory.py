"""Fenêtre à retrouver après un panneau : mémorisée à l'ouverture, rendue seulement sur une fermeture voulue."""
from __future__ import annotations
import ctypes
from native_glass import focus_native_window

# Bureau et barres des tâches : jamais une destination de retour.
SHELL_CLASSES = frozenset(('Progman', 'WorkerW', 'Shell_TrayWnd', 'Shell_SecondaryTrayWnd'))


class Win32Foreground:
    """Accès Windows, sur une instance privée de user32 (les prototypes partagés ne sont pas touchés)."""

    def __init__(self):
        user = ctypes.WinDLL('user32')
        user.GetForegroundWindow.restype = ctypes.c_void_p
        user.GetWindowThreadProcessId.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_uint32)]
        user.GetClassNameW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p, ctypes.c_int]
        for name in ('IsWindow', 'IsIconic', 'SetForegroundWindow'):
            getattr(user, name).argtypes = [ctypes.c_void_p]
        user.ShowWindow.argtypes = [ctypes.c_void_p, ctypes.c_int]
        self.user = user

    def foreground(self):
        return self.user.GetForegroundWindow() or 0

    def pid(self, hwnd):
        owner = ctypes.c_uint32(0)
        self.user.GetWindowThreadProcessId(hwnd, ctypes.byref(owner))
        return owner.value

    def class_name(self, hwnd):
        text = ctypes.create_unicode_buffer(64)
        self.user.GetClassNameW(hwnd, text, 64)
        return text.value

    def exists(self, hwnd):
        return bool(self.user.IsWindow(hwnd))

    def visible(self, hwnd):
        return bool(self.user.IsWindowVisible(hwnd))

    def iconic(self, hwnd):
        return bool(self.user.IsIconic(hwnd))

    def restore(self, hwnd):
        self.user.ShowWindow(hwnd, 9)  # SW_RESTORE

    def give(self, hwnd):
        self.user.SetForegroundWindow(hwnd)

    def force(self, hwnd):
        focus_native_window(hwnd)


class ForegroundMemory:
    def __init__(self, own_pids, api=None):
        self.api = api or Win32Foreground()
        self.own = frozenset(p for p in own_pids if p)
        self.entry = None  # (hwnd, pid, déjà réduite)

    def remember(self):
        hwnd = self.api.foreground()
        if not hwnd:
            return
        pid = self.api.pid(hwnd)
        if pid in self.own:
            return  # d'un panneau à l'autre : la fenêtre d'origine reste
        if self.api.class_name(hwnd) in SHELL_CLASSES:
            self.entry = None
            return
        self.entry = (hwnd, pid, self.api.iconic(hwnd))

    def forget(self):
        self.entry = None

    def restore(self):
        """Rend le premier plan, sauf si l'utilisateur est déjà ailleurs ou si le HWND a changé de propriétaire."""
        entry, self.entry = self.entry, None
        if entry is None:
            return False
        hwnd, pid, was_iconic = entry
        current = self.api.foreground()
        if current and current != hwnd and self.api.pid(current) not in self.own:
            return False
        if not self.api.exists(hwnd) or not self.api.visible(hwnd) or self.api.pid(hwnd) != pid:
            return False
        if not was_iconic and self.api.iconic(hwnd):
            self.api.restore(hwnd)  # réduite par notre ouverture (plein écran exclusif)
        self.api.give(hwnd)
        return True
