# Python 3.12 / native_glass.py / Windows 11. Une géométrie de shell partagée et une seule matière.
from pathlib import Path
import ctypes
from PySide6.QtCore import QObject, Qt, QTimer
from PySide6.QtWidgets import QApplication
import panel_profile
from surface_geometry import path_commands
from sync_throttle import delay_ms
from time import monotonic


def default_library():
    """DLL installée à côté du frontend ; en dépôt (dev), repli sur <depot>/build/ où build-qt-glass.cmd la produit."""
    local = Path(__file__).with_name('QtGlassBackdrop.dll')
    built = Path(__file__).resolve().parents[2] / 'build' / 'QtGlassBackdrop.dll'
    return local if local.exists() or not built.exists() else built


def focus_native_window(hwnd):
    """Force le focus clavier sur une fenêtre (AttachThreadInput contourne le refus de SetForegroundWindow). Ne lève jamais."""
    try:
        hwnd = ctypes.c_void_p(int(hwnd))
        if not hwnd.value:
            return False
        user = ctypes.WinDLL('user32')  # instance privée : ne touche pas aux prototypes partagés
        user.GetForegroundWindow.restype = ctypes.c_void_p
        user.GetWindowThreadProcessId.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
        user.AttachThreadInput.argtypes = [ctypes.c_uint32, ctypes.c_uint32, ctypes.c_int]
        for name in ('BringWindowToTop', 'SetForegroundWindow', 'SetFocus'):
            getattr(user, name).argtypes = [ctypes.c_void_p]
        ours = ctypes.windll.kernel32.GetCurrentThreadId()
        foreground = user.GetForegroundWindow()
        theirs = user.GetWindowThreadProcessId(foreground, None) if foreground else 0
        attached = bool(theirs) and theirs != ours and bool(user.AttachThreadInput(ours, theirs, True))
        try:
            user.BringWindowToTop(hwnd)
            user.SetForegroundWindow(hwnd)
            user.SetFocus(hwnd)
        finally:
            if attached:
                user.AttachThreadInput(ours, theirs, False)
        return True
    except Exception:
        return False


class SurfaceCommand(ctypes.Structure):
    _fields_ = [('kind', ctypes.c_uint32), ('points', ctypes.c_float * 6)]


SAFETY_MS = 2000  # filet lent : ordre Z, redémarrage de DWM ou d'Explorer, reprise de veille sans événement
LOCK_MS = 500  # écran de verrouillage Winlestia affiché : il doit rester devant
SETTLE_MS = 250  # une passe après la fin d'une animation, pour relever le contenu
EVENT_SYSTEM_FOREGROUND = 0x0003


def topmost_due(previous, current, moved):
    """Vrai si les fenêtres de contenu doivent être ré-affirmées au premier plan : jeu de fenêtres modifié, ou fond
    stable (aucune géométrie envoyée pendant cette synchronisation)."""
    return bool(current) and (current != previous or not moved)


class NativeGlass(QObject):
    def __init__(self, bridge, library=None):
        super().__init__(bridge)
        self.bridge = bridge
        self.topmost_handles = ()
        self.windows = {}
        self.errors = []
        self.dll = None
        self.stopped = False
        self.last_run = 0.0
        self.queued = False
        self.watched = set()
        try:
            self.dll = ctypes.WinDLL(str(library or default_library()))
            signatures = {
                'BackdropAttach': [ctypes.c_void_p],
                'BackdropUpdate': [ctypes.c_void_p, ctypes.c_double, ctypes.c_int, ctypes.c_int],
                'BackdropSurface': [ctypes.c_void_p, ctypes.POINTER(SurfaceCommand), ctypes.c_uint32],
                'BackdropMaterial': [ctypes.c_void_p, ctypes.c_float],
                'BackdropDetach': [ctypes.c_void_p],
                'BackdropPart': [ctypes.c_void_p, ctypes.c_int],
            }
            for name, args in signatures.items():
                getattr(self.dll, name).argtypes = args
            self.dll.BackdropPart.restype = ctypes.c_void_p
            if hasattr(self.dll, 'BackdropSurfaceDirty'):
                self.dll.BackdropSurfaceDirty.argtypes = [
                    ctypes.c_void_p,
                    ctypes.POINTER(SurfaceCommand),
                    ctypes.c_uint32,
                ] + [ctypes.c_float] * 4
            if hasattr(self.dll, 'BackdropRaise'):  # absent d'une ancienne DLL : repli sur SetWindowPos
                self.dll.BackdropRaise.argtypes = [ctypes.c_void_p]
        except (OSError, AttributeError) as error:
            self.errors.append(str(error))
            self.dll = None
        self.user = ctypes.windll.user32
        self.user.SetWindowPos.argtypes = [
            ctypes.c_void_p,
            ctypes.c_void_p,
            ctypes.c_int,
            ctypes.c_int,
            ctypes.c_int,
            ctypes.c_int,
            ctypes.c_uint,
        ]
        bridge.changed.connect(self.request_sync)
        bridge.surfaceChanged.connect(self.request_sync)
        self.session_locked = False
        self.hook = None
        # Filet de sécurité seulement : les changements arrivent par signaux Qt et par le crochet de premier plan.
        self.timer = QTimer(self)
        self.timer.setTimerType(Qt.VeryCoarseTimer)
        self.timer.setInterval(SAFETY_MS)
        self.timer.timeout.connect(self.safety_check)
        self.settle = QTimer(self)
        self.settle.setSingleShot(True)
        self.settle.setInterval(SETTLE_MS)
        self.settle.timeout.connect(self.sync)
        app = QApplication.instance()
        app.screenAdded.connect(self.screens_moved)
        app.screenRemoved.connect(self.screens_moved)
        # Signaux par section du pont : `changed` seul ne couvre ni les réglages du verre ni les cadres.
        for name in ('settingsChanged', 'frameChanged', 'screensChanged', 'lockChanged'):
            signal = getattr(bridge, name, None)
            if signal is not None:
                signal.connect(self.request_sync)
        self.hook_foreground()
        self.request_sync()

    def hook_foreground(self):
        """Changement d'application au premier plan : WinEvent hors contexte, ni sondage ni crochet clavier ou souris."""
        proc = ctypes.WINFUNCTYPE(None, ctypes.c_void_p, ctypes.c_uint, ctypes.c_void_p, ctypes.c_long, ctypes.c_long,
                                  ctypes.c_uint, ctypes.c_uint)
        self.callback = proc(lambda *args: self.foreground_changed())
        hooker = ctypes.WinDLL('user32').SetWinEventHook
        hooker.restype = ctypes.c_void_p
        hooker.argtypes = [ctypes.c_uint, ctypes.c_uint, ctypes.c_void_p, proc, ctypes.c_ulong, ctypes.c_ulong, ctypes.c_uint]
        self.hook = hooker(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, None, self.callback, 0, 0, 0)

    def foreground_changed(self):
        self.request_sync()
        if not self.stopped and not self.session_locked:
            self.settle.start()  # l'ordre Z peut ne se poser qu'après l'événement

    def screens_moved(self, *args):
        if self.session_locked:
            return  # resynchronisation complète au déverrouillage
        self.request_sync()
        self.settle.start()  # les fenêtres de cadre du nouvel écran sont créées après le signal

    def set_session_locked(self, locked):
        self.session_locked = locked
        if locked:
            self.timer.stop()
            self.settle.stop()
        else:
            self.request_sync()

    def safety_check(self):
        scene = getattr(self.bridge, 'surface_scene', None)
        if scene:
            scene.request()
        self.sync()

    def watch(self, window):
        key = int(window.winId())
        if key not in self.watched:
            self.watched.add(key)
            for signal in (window.visibleChanged, window.xChanged, window.yChanged, window.widthChanged,
                           window.heightChanged, window.screenChanged):
                signal.connect(self.request_sync)

    def request_sync(self, *args):
        if not self.stopped and not self.session_locked and not self.queued:
            self.queued = True
            QTimer.singleShot(delay_ms(self.last_run, live=getattr(self.bridge, 'surface_live', False) is True), self.sync)

    def sync(self):
        self.queued = False
        self.last_run = monotonic()
        if self.stopped:
            return
        started = panel_profile.tick()
        try:
            self.sync_frames()
        finally:
            panel_profile.tock('glass', started)

    def sync_frames(self):
        scene = self.bridge.surface_scene
        if not scene:
            return
        live = set()
        native_bump = {3: -1, 4: -1}
        frames = False
        moved = False
        # Sans la DLL native, la partie fond est ignorée, mais les fenêtres de contenu doivent rester au-dessus de la
        # fenêtre de cadre ci-dessous.
        for window in QApplication.allWindows() if self.dll else ():
            if not window.title().startswith(('Winlestia · Cadre ', 'Panneaux · Cadre ')):
                continue
            handle = int(window.winId())
            live.add(handle)
            frames = frames or window.isVisible()
            self.watch(window)
            record = self.windows.get(handle)
            name = window.property('screenName')
            # Le verre QML (fond d'écran flouté) remplace le fond DWM, seulement là où sa texture existe.
            glass = self.bridge.glassStyle != 'actuel' and name in self.bridge.glassBackdrops
            if not self.bridge.glassEnabled or self.bridge.reducedEffects or glass:
                if record:
                    self.dll.BackdropDetach(handle)
                    self.windows.pop(handle, None)
                continue
            path = scene.paths.get(name)
            if not window.isVisible() or path is None or path.isEmpty():
                if record:
                    self.dll.BackdropUpdate(handle, 0, False, True)
                continue
            if record is None:
                status = self.dll.BackdropAttach(handle)
                if status < 0:
                    self.error('Attach', status)
                    continue
                record = {'key': None, 'opacity': None, 'components': None}
                self.windows[handle] = record
            if record['opacity'] != self.bridge.glassOpacity:
                status = self.dll.BackdropMaterial(handle, self.bridge.glassOpacity)
                if status < 0:
                    self.error('Material', status)
                    continue
                record['opacity'] = self.bridge.glassOpacity
            components = scene.data[name].get('components')
            key = (window.width(), window.height(), window.devicePixelRatio(), components)
            if record['key'] != key:
                commands = path_commands(path, window.devicePixelRatio())
                array = (SurfaceCommand * len(commands))()
                for index, (kind, *points) in enumerate(commands):
                    array[index].kind = kind
                    array[index].points[:] = points
                old = record['components']
                dirty = None
                if old and components and old[0] == components[0] and record['key'][:3] == key[:3]:
                    boxes = [
                        spec
                        for previous, current in zip(old[1:], components[1:])
                        if previous != current
                        for spec in (previous, current)
                        if spec
                    ]
                    if boxes:
                        scale = window.devicePixelRatio()
                        # Les raccords concaves de la Pilule débordent de sa fenêtre (jusqu'à 26 px) : marge à leur mesure.
                        margin = 28
                        dirty = (
                            (min(b[0] for b in boxes) - margin) * scale,
                            (min(b[1] for b in boxes) - margin) * scale,
                            (max(b[0] + b[2] for b in boxes) + margin) * scale,
                            (max(b[1] + b[3] for b in boxes) + margin) * scale,
                        )
                if dirty and hasattr(self.dll, 'BackdropSurfaceDirty'):
                    status = self.dll.BackdropSurfaceDirty(handle, array, len(commands), *dirty)
                else:
                    status = self.dll.BackdropSurface(handle, array, len(commands))
                if status < 0:
                    self.error('Geometry', status)
                    self.dll.BackdropUpdate(handle, 0, False, True)
                    continue
                record['key'] = key
                record['components'] = components
                moved = True
            status = self.dll.BackdropUpdate(handle, 0, True, True)
            if status < 0:
                self.error('Update', status)
            elif components:
                for slot in (3, 4):
                    if len(components) > slot and components[slot]:
                        native_bump[slot] = components[slot][2]
        # Le contenu du rail suit la largeur de bosse envoyée en dernier au fond natif (-1 = pas de fond natif : le
        # QML suit sa propre animation).
        for slot, attr in ((3, 'social_win'), (4, 'bookmarks_win')):
            rail = getattr(self.bridge, attr, None)
            if rail and rail.property('nativeBump') != native_bump[slot]:
                rail.setProperty('nativeBump', native_bump[slot])
        for handle in set(self.windows) - live:
            self.dll.BackdropDetach(handle)
            self.windows.pop(handle, None)
        # Les fenêtres de contenu seules restent au-dessus du fond partagé et ne teintent jamais leur texte deux fois.
        # Verrouillé : elles ne se ré-affirment plus, ce sont les fenêtres de verrouillage qui passent en dernier.
        locking = self.bridge.live_lock_windows()
        content = () if locking else (
            self.bridge.top,
            self.bridge.dock,
            getattr(self.bridge, 'social_win', None),
            getattr(self.bridge, 'bookmarks_win', None),
            getattr(self.bridge, 'dictation_win', None),
            getattr(self.bridge, 'pill_win', None),
        )
        for window in content:
            if window:
                self.watch(window)
        visible = [window for window in content if window and window.isVisible()]
        handles = tuple(int(window.winId()) for window in visible)
        # Pendant une animation (la géométrie change à chaque image) l'ordre Z ne change pas : la passe n'a lieu qu'à
        # l'apparition d'une fenêtre, puis à la première synchronisation sans mouvement (fin d'animation, minuteur unique `settle`).
        if topmost_due(self.topmost_handles, handles, moved):
            self.raise_content(handles)
        self.topmost_handles = handles
        for window in locking:
            self.user.SetWindowPos(int(window.winId()), ctypes.c_void_p(-1), 0, 0, 0, 0, 0x13)
        if moved:
            self.settle.start()
        # Rien de visible ou session verrouillée : aucun minuteur ; visibleChanged relance la synchronisation.
        if self.session_locked or not (frames or visible or locking):
            self.timer.stop()
            return
        interval = LOCK_MS if locking else SAFETY_MS
        if not self.timer.isActive() or self.timer.interval() != interval:
            self.timer.start(interval)

    def raise_content(self, handles):
        """Remet les fenêtres de contenu au premier plan, dans l'ordre : les dernières finissent au-dessus. Celles qui ont
        un fond natif passent par BackdropRaise (contenu puis hôtes chaînés dessous) ; les autres par SetWindowPos."""
        native = self.dll and hasattr(self.dll, 'BackdropRaise')
        for handle in handles:
            if native and handle in self.windows and self.dll.BackdropRaise(handle) >= 0:
                continue
            self.user.SetWindowPos(handle, ctypes.c_void_p(-1), 0, 0, 0, 0, 0x13)

    def error(self, phase, status):
        message = f'{phase}: {status:#x}'
        if message not in self.errors:
            self.errors.append(message)

    def stop(self):
        self.stopped = True
        self.timer.stop()
        self.settle.stop()
        if self.hook:
            unhook = ctypes.WinDLL('user32').UnhookWinEvent
            unhook.argtypes = [ctypes.c_void_p]
            unhook(self.hook)
            self.hook = None
        if self.dll:
            for handle in self.windows:
                self.dll.BackdropDetach(handle)
        self.windows.clear()
