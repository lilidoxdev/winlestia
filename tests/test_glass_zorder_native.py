"""Ordre Z avec la vraie DLL (build/) : un (ré)affichage relève la fenêtre de verre topmost, un déplacement jamais.

Fenêtres d'essai hors écran, sans activation, détruites aussitôt ; exécutées dans un processus à part.
Ignoré si la DLL n'a pas été compilée (tools/build-native.ps1).
"""
import subprocess
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parent.parent
DLL = ROOT / 'build' / 'QtGlassBackdrop.dll'

PROBE = r'''
import ctypes, sys
from ctypes import wintypes as wt

user = ctypes.WinDLL('user32', use_last_error=True)
user.CreateWindowExW.restype = wt.HWND
user.CreateWindowExW.argtypes = [wt.DWORD, wt.LPCWSTR, wt.LPCWSTR, wt.DWORD] + [ctypes.c_int] * 4 + [wt.HWND, wt.HMENU,
    wt.HINSTANCE, wt.LPVOID]
user.GetWindow.restype = wt.HWND
user.GetWindow.argtypes = [wt.HWND, wt.UINT]
user.SetWindowPos.argtypes = [wt.HWND, wt.HWND] + [ctypes.c_int] * 4 + [wt.UINT]
user.ShowWindow.argtypes = [wt.HWND, ctypes.c_int]
user.DestroyWindow.argtypes = [wt.HWND]
user.IsWindowVisible.argtypes = [wt.HWND]
user.GetWindowLongPtrW.argtypes = [wt.HWND, ctypes.c_int]
user.GetWindowLongPtrW.restype = ctypes.c_ssize_t

class Command(ctypes.Structure):
    _fields_ = [('kind', ctypes.c_uint32), ('points', ctypes.c_float * 6)]

dll = ctypes.WinDLL(sys.argv[1])
for name, args in {'BackdropAttach': [wt.HWND], 'BackdropDetach': [wt.HWND],
                   'BackdropSurface': [wt.HWND, ctypes.POINTER(Command), ctypes.c_uint32],
                   'BackdropUpdate': [wt.HWND, ctypes.c_double, ctypes.c_int, ctypes.c_int],
                   'BackdropPart': [wt.HWND, ctypes.c_int]}.items():
    getattr(dll, name).argtypes = args
dll.BackdropPart.restype = wt.HWND

def make(topmost):
    ex = 0x80 | 0x08000000 | (0x8 if topmost else 0)  # TOOLWINDOW | NOACTIVATE | TOPMOST
    h = user.CreateWindowExW(ex, 'Static', 'essai ordre Z', 0x80000000, -30000, -30000, 200, 100, None, None, None, None)
    assert h, ctypes.get_last_error()
    user.ShowWindow(h, 4)  # SW_SHOWNOACTIVATE
    return h

def above(a, b):
    w = user.GetWindow(b, 3)  # GW_HWNDPREV
    while w:
        if w == a:
            return True
        w = user.GetWindow(w, 3)
    return False

def is_topmost(h):
    return bool(user.GetWindowLongPtrW(h, -20) & 0x8)

for topmost in (True, False):
    content, other = make(topmost), make(topmost)
    try:
        user.SetWindowPos(other, -1 if topmost else 0, 0, 0, 0, 0, 0x13)
        assert above(other, content), 'préparation'
        assert dll.BackdropAttach(content) >= 0
        points = [(0, 0, 0), (1, 200, 0), (1, 200, 100), (1, 0, 100)]
        commands = (Command * 4)()
        for i, (kind, x, y) in enumerate(points):
            commands[i].kind = kind
            commands[i].points[0], commands[i].points[1] = x, y
        status = dll.BackdropSurface(content, commands, 4)
        assert status >= 0, hex(status & 0xffffffff)
        def show():
            assert dll.BackdropUpdate(content, 0, 1, topmost) >= 0

        def cover():
            user.SetWindowPos(other, -1 if topmost else 0, 0, 0, 0, 0, 0x13)
            assert above(other, content), 'préparation'

        for label in ('premier affichage', 'réaffichage'):
            show()
            assert above(content, other) == topmost, f'{label} (topmost={topmost})'
            cover()
            assert dll.BackdropUpdate(content, 0, 0, topmost) >= 0
        show()
        assert above(content, other) == topmost, f'retour (topmost={topmost})'
        cover()
        for step in range(3):
            user.SetWindowPos(content, None, -30000 + step * 10, -30000, 0, 0, 0x15)  # déplacé, Z et focus intacts
            assert dll.BackdropUpdate(content, 0, 1, topmost) >= 0
            assert above(other, content), f'remontée (topmost={topmost}, pas {step})'
            assert is_topmost(content) == topmost
            host = dll.BackdropPart(content, 0)
            assert host and above(content, host), 'hôte hors de sa place sous le contenu'
        # Propriétaire masqué : le verre disparaît sur le message lui-même, sans minuteur ni appel de la synchro.
        for how in ('ShowWindow', 'SetWindowPos'):
            show()
            host = dll.BackdropPart(content, 0)
            assert user.IsWindowVisible(host)
            if how == 'ShowWindow':
                user.ShowWindow(content, 0)
            else:
                user.SetWindowPos(content, None, 0, 0, 0, 0, 0x97)  # SWP_HIDEWINDOW
            assert not user.IsWindowVisible(host), f'verre resté après {how}'
            user.ShowWindow(content, 4)
    finally:
        dll.BackdropDetach(content)
        user.DestroyWindow(content)
        user.DestroyWindow(other)
print('OK')
'''


@pytest.mark.skipif(sys.platform != 'win32' or not DLL.exists(), reason='DLL de verre non compilée')
def test_glass_window_rises_when_shown_and_never_on_a_move():
    run = subprocess.run([sys.executable, '-c', PROBE, str(DLL)], capture_output=True, text=True, timeout=60)
    assert run.returncode == 0 and 'OK' in run.stdout, run.stderr[-800:]
