"""Les appels Windows des compagnons : fenetres, plein ecran, ouverture d'une application, appuis pour marcher."""
import ctypes
import os
import time
from ctypes import wintypes

user32, kernel32, dwmapi = ctypes.windll.user32, ctypes.windll.kernel32, ctypes.windll.dwmapi
HWND, RECT, DWORD, INT = wintypes.HWND, wintypes.RECT, wintypes.DWORD, ctypes.c_int
_Enum = ctypes.WINFUNCTYPE(wintypes.BOOL, HWND, wintypes.LPARAM)


class _Monitor(ctypes.Structure):
    _fields_ = [('size', DWORD), ('area', RECT), ('work', RECT), ('flags', DWORD)]


class _LastInput(ctypes.Structure):
    _fields_ = [('size', wintypes.UINT), ('time', DWORD)]


for _name, _args, _result in (
        ('GetForegroundWindow', [], HWND), ('GetWindowThreadProcessId', [HWND, ctypes.POINTER(DWORD)], DWORD),
        ('IsWindowVisible', [HWND], wintypes.BOOL), ('IsIconic', [HWND], wintypes.BOOL), ('IsWindow', [HWND], wintypes.BOOL),
        ('ShowWindow', [HWND, INT], wintypes.BOOL), ('SetForegroundWindow', [HWND], wintypes.BOOL),
        ('GetWindowTextLengthW', [HWND], INT), ('GetWindowTextW', [HWND, wintypes.LPWSTR, INT], INT),
        ('GetWindowLongW', [HWND, INT], wintypes.LONG), ('GetClassNameW', [HWND, wintypes.LPWSTR, INT], INT),
        ('GetWindowRect', [HWND, ctypes.POINTER(RECT)], wintypes.BOOL), ('GetWindow', [HWND, wintypes.UINT], HWND),
        ('MonitorFromWindow', [HWND, DWORD], wintypes.HANDLE),
        ('GetMonitorInfoW', [wintypes.HANDLE, ctypes.POINTER(_Monitor)], wintypes.BOOL),
        ('SetWindowPos', [HWND, HWND, INT, INT, INT, INT, wintypes.UINT], wintypes.BOOL)):
    _f = getattr(user32, _name)
    _f.argtypes, _f.restype = _args, _result
kernel32.OpenProcess.restype = wintypes.HANDLE
kernel32.QueryFullProcessImageNameW.argtypes = [wintypes.HANDLE, DWORD, wintypes.LPWSTR, ctypes.POINTER(DWORD)]
kernel32.GetExitCodeProcess.argtypes = [wintypes.HANDLE, ctypes.POINTER(DWORD)]
kernel32.CloseHandle.argtypes = [wintypes.HANDLE]
dwmapi.DwmGetWindowAttribute.argtypes = [HWND, DWORD, ctypes.c_void_p, DWORD]

ME = os.getpid()
SHELL = 0  # processus de Winlestia, donne au lancement
CACHES = ('Winlestia – Compagnons',)  # fenetres transparentes du shell : on ne marche pas dessus
_paths = {}


def pid_of(hwnd):
    pid = DWORD()
    user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    return pid.value


def path_of(hwnd):
    """Chemin de l'executable, en minuscules ; garde une minute (un numero de processus peut resservir)."""
    pid, now = pid_of(hwnd), time.monotonic()
    known = _paths.get(pid)
    if known and now - known[0] < 60:
        return known[1]
    if len(_paths) > 200:
        _paths.clear()
    handle = kernel32.OpenProcess(0x1000, False, pid)  # lecture d'informations limitees
    path = ''
    if handle:
        size = DWORD(1024)
        text = ctypes.create_unicode_buffer(size.value)
        if kernel32.QueryFullProcessImageNameW(handle, 0, text, ctypes.byref(size)):
            path = text.value.lower()
        kernel32.CloseHandle(handle)
    _paths[pid] = (now, path)
    return path


def alive(pid):
    handle = kernel32.OpenProcess(0x1000, False, int(pid))
    if not handle:
        return False
    code = DWORD()
    kernel32.GetExitCodeProcess(handle, ctypes.byref(code))
    kernel32.CloseHandle(handle)
    return code.value == 259


def foreground(marks):
    hwnd = user32.GetForegroundWindow()
    return bool(hwnd) and any(m in path_of(hwnd) for m in marks)


def _windows():
    """Fenetres visibles et non reduites, de la plus haute a la plus basse."""
    found = []

    def visit(hwnd, _):
        if user32.IsWindowVisible(hwnd):
            found.append(hwnd)
        return True

    user32.EnumWindows(_Enum(visit), 0)
    return found


def title(hwnd):
    text = ctypes.create_unicode_buffer(64)
    user32.GetWindowTextW(hwnd, text, 64)
    return text.value


def app_window(marks):
    for hwnd in _windows():
        if user32.GetWindowTextLengthW(hwnd) and any(m in path_of(hwnd) for m in marks):
            return hwnd
    return None


def open_app(marks, appid):
    hwnd = app_window(marks)
    if hwnd:
        if user32.IsIconic(hwnd):
            user32.ShowWindow(hwnd, 9)
        user32.SetForegroundWindow(hwnd)
    else:
        os.startfile('shell:AppsFolder\\' + appid)


TRAVAIL = ('\\winword.exe', '\\excel.exe', '\\onenote.exe')  # en plein ecran aussi, on y travaille : le robot peut prevenir


def busy():
    """Jeu ou video en plein ecran devant : on ne derange pas.

    SHQueryUserNotificationState ne convient pas : le cadre de Winlestia couvre l'ecran et la fait toujours repondre oui.
    """
    hwnd = user32.GetForegroundWindow()
    if not hwnd or user32.GetWindowLongW(hwnd, -16) & 0xC00000 == 0xC00000:  # barre de titre : fenetre ordinaire
        return False
    name = ctypes.create_unicode_buffer(64)
    user32.GetClassNameW(hwnd, name, 64)
    if path_of(hwnd).endswith(TRAVAIL):
        return False
    if name.value in ('Progman', 'WorkerW', 'Shell_TrayWnd') or pid_of(hwnd) in (ME, SHELL) or '\\winlestia\\' in path_of(hwnd):
        return False  # le bureau, Winlestia ou nous
    rect, monitor = RECT(), _Monitor(size=ctypes.sizeof(_Monitor))
    user32.GetWindowRect(hwnd, ctypes.byref(rect))
    user32.GetMonitorInfoW(user32.MonitorFromWindow(hwnd, 2), ctypes.byref(monitor))
    area = monitor.area
    return rect.left <= area.left and rect.top <= area.top and rect.right >= area.right and rect.bottom >= area.bottom


def animations():
    """Reglage Windows « Effets d'animation »."""
    value = wintypes.BOOL(True)
    user32.SystemParametersInfoW(0x1042, 0, ctypes.byref(value), 0)
    return bool(value.value)


def away():
    """Secondes depuis le dernier geste de l'utilisateur."""
    info = _LastInput(ctypes.sizeof(_LastInput))
    user32.GetLastInputInfo(ctypes.byref(info))
    return ((kernel32.GetTickCount() - info.time) & 0xFFFFFFFF) / 1000


# --- la ou les robots peuvent marcher

def frame(hwnd):
    """Bords visibles de la fenetre (sans l'ombre), ou None si elle n'est plus la."""
    if not user32.IsWindow(hwnd) or not user32.IsWindowVisible(hwnd) or user32.IsIconic(hwnd):
        return None
    hidden, rect = INT(), RECT()
    dwmapi.DwmGetWindowAttribute(hwnd, 14, ctypes.byref(hidden), 4)
    if hidden.value:
        return None
    if dwmapi.DwmGetWindowAttribute(hwnd, 9, ctypes.byref(rect), ctypes.sizeof(rect)):
        user32.GetWindowRect(hwnd, ctypes.byref(rect))
    return rect.left, rect.top, rect.right, rect.bottom


def obstacles():
    """[(hwnd, cadre)] des fenetres qui comptent, de la plus haute a la plus basse."""
    result = []
    for hwnd in _windows():
        if user32.GetWindowLongW(hwnd, -20) & 0x20 or pid_of(hwnd) == ME:  # calque traverse par la souris, ou nous
            continue
        name = ctypes.create_unicode_buffer(32)
        user32.GetClassNameW(hwnd, name, 32)
        box = None if name.value in ('Progman', 'WorkerW') or pid_of(hwnd) == SHELL and title(hwnd) in CACHES else frame(hwnd)
        if box and box[2] - box[0] > 40 and box[3] - box[1] > 20:
            result.append((hwnd, box))
    return result


def widget(hwnd):
    """Une carte du bureau de Winlestia : fenetre du shell qui ne prend jamais la main et reste sous les autres."""
    return pid_of(hwnd) == SHELL and user32.GetWindowLongW(hwnd, -20) & 0x080800A8 == 0x08080080


def top_widget():
    """Le widget le plus en avant : le robot se place juste devant lui."""
    return next((h for h in _windows() if widget(h)), None)


def ledges(area, height=150, narrow=120, side=40):
    """Appuis libres : [(hwnd ou 0, gauche, droite, y)] ; hwnd 0 est le bas de l'ecran `area`."""
    return free_edges(obstacles(), area, height, narrow, side)


def shelves(boxes, cards, area, height, narrow, side=20):
    """Dessus des widgets [(hwnd, gauche, droite, y)]. Le robot se tient devant toutes les cartes : seule une fenetre l'y cache."""
    found = []
    for hwnd, box in boxes:
        if hwnd in cards:
            front = [b for b in boxes if b[0] not in cards]
            found += [e for e in free_edges(front + [(hwnd, box)], area, height, narrow, side) if e[0] == hwnd]
    return found


def free_edges(boxes, area, height=150, narrow=120, side=40):
    """`side` : ce qu'il laisse entre ses pieds et une fenetre placee devant lui."""
    left, top, right, bottom = area
    found = []
    for index, (hwnd, box) in enumerate(boxes + [(0, (left, bottom, right, bottom + 1))]):
        y = box[1]
        if y - height < top or y > bottom:
            continue
        spans = [(max(box[0], left) + 40, min(box[2], right) - 40)]
        for _, other in boxes[:index]:  # seulement les fenetres placees devant
            if other[1] < y and other[3] > y - height:
                spans = [part for a, b in spans
                    for part in ((a, min(b, other[0] - side)), (max(a, other[2] + side), b)) if part[1] - part[0] > 0]
        found += [(hwnd, a, b, y) for a, b in spans if b - a >= narrow]
    return found


def level(hwnd, below):
    """Place le robot : 'dessus' au premier plan, 'fond' sur le bureau, sinon juste devant la fenetre `below`."""
    if below in ('dessus', 'fond'):
        user32.SetWindowPos(hwnd, HWND(-1 if below == 'dessus' else 1), 0, 0, 0, 0, 0x13)  # sans bouger, redimensionner ni activer
        return
    before = user32.GetWindow(below, 3)
    while before and pid_of(before) == ME and before != hwnd:
        before = user32.GetWindow(before, 3)
    if before == hwnd:
        return
    if user32.GetWindowLongW(hwnd, -20) & 8:
        user32.SetWindowPos(hwnd, HWND(-2), 0, 0, 0, 0, 0x13)
    # se placer derriere une fenetre toujours visible rendrait le robot toujours visible lui aussi
    after = before if before and not user32.GetWindowLongW(before, -20) & 8 else 0
    user32.SetWindowPos(hwnd, HWND(after), 0, 0, 0, 0, 0x13)
