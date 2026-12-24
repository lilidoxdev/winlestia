# Python 3.12 / capture_windows.py / Fenêtres survolables pendant la sélection : énumération Win32 (une seule fois) et filtrage pur.
import ctypes
import os
from ctypes import wintypes
from PySide6.QtCore import qWarning

MIN_SIDE = 24
KEEP_UNTITLED = ('Shell_TrayWnd',)
DROP_CLASSES = ('Progman', 'WorkerW', 'Windows.UI.Core.CoreWindow', 'XamlExplorerHostIslandWindow')
OWN_IMAGES = ('panneaux', 'winlestia')
GWL_EXSTYLE, WS_EX_TOOLWINDOW, WS_EX_NOACTIVATE = -20, 0x80, 0x08000000
DWMWA_CLOAKED, DWMWA_EXTENDED_FRAME_BOUNDS = 14, 9


def pick_candidates(raw, monitor, scale, exclude_pids=()):
    """Filtre pur. `raw` : fenêtres du haut vers le bas (dicts hwnd, rect (l,t,r,b) physique, visible, cloaked, iconic, title, cls, pid,
    ex_style, image). `monitor` : (l,t,r,b) physique de l'écran ; `scale` : pixels physiques par pixel logique.
    Retourne [(x, y, w, h, titre)] en pixels logiques locaux à l'écran, même ordre (le dessus d'abord)."""
    ml, mt, mr, mb = monitor
    seen, out = set(), []
    for win in raw:
        if not win.get('visible') or win.get('cloaked') or win.get('iconic'):
            continue
        if win.get('pid') in exclude_pids or str(win.get('image', '')).lower().startswith(OWN_IMAGES):
            continue
        cls, title = win.get('cls', ''), win.get('title', '')
        if cls in DROP_CLASSES or (not title and cls not in KEEP_UNTITLED):
            continue
        if win.get('ex_style', 0) & WS_EX_NOACTIVATE and win.get('ex_style', 0) & WS_EX_TOOLWINDOW:
            continue
        left, top, right, bottom = win['rect']
        left, top, right, bottom = max(left, ml), max(top, mt), min(right, mr), min(bottom, mb)
        rect = ((left - ml) / scale, (top - mt) / scale, (right - left) / scale, (bottom - top) / scale)
        if rect[2] < MIN_SIDE or rect[3] < MIN_SIDE or rect in seen:
            continue
        seen.add(rect)
        out.append((*rect, title))
    return out


def window_at(candidates, x, y):
    return next((c for c in candidates if c[0] <= x < c[0] + c[2] and c[1] <= y < c[1] + c[3]), None)


def _image_name(kernel32, pid):
    handle = kernel32.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
    if not handle:
        return ''
    try:
        buffer = ctypes.create_unicode_buffer(520)
        size = wintypes.DWORD(520)
        return os.path.basename(buffer.value) if kernel32.QueryFullProcessImageNameW(handle, 0, buffer, ctypes.byref(size)) else ''
    finally:
        kernel32.CloseHandle(handle)


def _declare(user32, dwm, kernel32):
    """Types explicites : sans eux les HWND/HANDLE 64 bits sont tronqués en int 32 bits par ctypes."""
    h, d, b = wintypes.HWND, wintypes.DWORD, wintypes.BOOL
    for fn, args, res in (
            (user32.IsWindowVisible, [h], b), (user32.IsIconic, [h], b), (user32.GetWindowRect, [h, ctypes.POINTER(wintypes.RECT)], b),
            (user32.GetWindowTextW, [h, wintypes.LPWSTR, ctypes.c_int], ctypes.c_int),
            (user32.GetClassNameW, [h, wintypes.LPWSTR, ctypes.c_int], ctypes.c_int),
            (user32.GetWindowThreadProcessId, [h, ctypes.POINTER(d)], d), (user32.GetWindowLongW, [h, ctypes.c_int], ctypes.c_long),
            (dwm.DwmGetWindowAttribute, [h, d, ctypes.c_void_p, d], ctypes.c_long),
            (kernel32.OpenProcess, [d, b, d], wintypes.HANDLE), (kernel32.CloseHandle, [wintypes.HANDLE], b),
            (kernel32.QueryFullProcessImageNameW, [wintypes.HANDLE, d, wintypes.LPWSTR, ctypes.POINTER(d)], b)):
        fn.argtypes, fn.restype = args, res


def dwm_flush():
    """Attend que le compositeur ait présenté l'image courante : les panneaux masqués ne sont plus à l'écran au prochain grab."""
    try:
        ctypes.WinDLL('dwmapi').DwmFlush()
    except Exception as error:
        qWarning(f'capture: DwmFlush impossible : {error!r}')


def enumerate_windows():
    """Toutes les fenêtres de premier niveau, du dessus vers le dessous, avec leurs bornes visibles (DWM)."""
    user32, dwm, kernel32 = ctypes.WinDLL('user32'), ctypes.WinDLL('dwmapi'), ctypes.WinDLL('kernel32')
    _declare(user32, dwm, kernel32)
    result = []
    images = {}

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def visit(hwnd, _):
        try:
            if not user32.IsWindowVisible(hwnd):
                return True
            rect, cloaked = wintypes.RECT(), ctypes.c_int(0)
            dwm.DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, ctypes.byref(cloaked), 4)
            if dwm.DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, ctypes.byref(rect), ctypes.sizeof(rect)) != 0:
                user32.GetWindowRect(hwnd, ctypes.byref(rect))
            title, cls, pid = ctypes.create_unicode_buffer(256), ctypes.create_unicode_buffer(128), wintypes.DWORD()
            user32.GetWindowTextW(hwnd, title, 256)
            user32.GetClassNameW(hwnd, cls, 128)
            user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
            if pid.value not in images:
                images[pid.value] = _image_name(kernel32, pid.value)
            result.append({
                'hwnd': int(hwnd or 0), 'rect': (rect.left, rect.top, rect.right, rect.bottom), 'visible': True,
                'cloaked': bool(cloaked.value), 'iconic': bool(user32.IsIconic(hwnd)), 'title': title.value, 'cls': cls.value,
                'pid': pid.value, 'ex_style': user32.GetWindowLongW(hwnd, GWL_EXSTYLE) & 0xFFFFFFFF, 'image': images[pid.value],
            })
        except Exception as error:
            qWarning(f'capture: fenêtre ignorée : {error!r}')
        return True

    user32.EnumWindows(visit, 0)
    return result


def monitor_rect(device_name):
    """Rectangle physique (l,t,r,b) du moniteur dont le nom Windows est `device_name` (QScreen.name()), sinon None."""

    class Info(ctypes.Structure):
        _fields_ = [('cbSize', wintypes.DWORD), ('rcMonitor', wintypes.RECT), ('rcWork', wintypes.RECT),
                    ('dwFlags', wintypes.DWORD), ('szDevice', ctypes.c_wchar * 32)]

    found = []
    user32 = ctypes.WinDLL('user32')
    user32.GetMonitorInfoW.argtypes, user32.GetMonitorInfoW.restype = [wintypes.HANDLE, ctypes.c_void_p], wintypes.BOOL

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HANDLE, wintypes.HDC, ctypes.POINTER(wintypes.RECT), wintypes.LPARAM)
    def visit(monitor, _dc, _rect, _param):
        info = Info()
        info.cbSize = ctypes.sizeof(Info)
        if user32.GetMonitorInfoW(monitor, ctypes.byref(info)) and info.szDevice == device_name:
            r = info.rcMonitor
            found.append((r.left, r.top, r.right, r.bottom))
        return True

    user32.EnumDisplayMonitors(None, None, visit, 0)
    return found[0] if found else None


def collect(screen_name, geometry, dpr, extra_pids=()):
    """Candidats pour l'écran gelé ; liste vide si Win32 est indisponible (la sélection libre continue de fonctionner)."""
    try:
        monitor = monitor_rect(screen_name) or (
            round(geometry[0] * dpr), round(geometry[1] * dpr), round((geometry[0] + geometry[2]) * dpr),
                round((geometry[1] + geometry[3]) * dpr))
        return pick_candidates(enumerate_windows(), monitor, dpr, {os.getpid(), *extra_pids})
    except Exception as error:
        qWarning(f'capture: énumération des fenêtres impossible : {error!r}')
        return []
