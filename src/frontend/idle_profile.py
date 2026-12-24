"""Profilage opt-in de l'interface au repos : WINLESTIA_PROFILE_IDLE=1, lu une fois à l'import.

Désactivé, install() retourne immédiatement : aucun minuteur, signal ni filtre, aucun import lourd.
Activé : trois échantillons de 10 s, vers 60, 120 et 180 s après le démarrage, puis plus rien. Lignes `idle` dans
frontend.log via panel_profile._write. Les crochets sont posés pour l'échantillon seulement ; le parcours des objets
a lieu après la fenêtre comptée. Aucun titre de fenêtre ni contenu : types, noms d'objets et fichiers QML uniquement.
`cpu_sans_sonde` porte sur les secondes qui précèdent la pose des crochets, `cpu` sur l'échantillon instrumenté.
"""
from __future__ import annotations
import os

ENABLED = os.environ.get('WINLESTIA_PROFILE_IDLE') == '1'
DELAYS_MS = (60000, 120000, 180000)
DURATION_MS = 10000
MAX_LINES = 60
MAX_WINDOWS = 14
MAX_RUNNING = 22

_current = None  # profileur en cours, None une fois les trois échantillons faits


def install(app, engine, bridge=None, delays=DELAYS_MS, duration=DURATION_MS, emit=None):
    """Programme les échantillons (délais depuis cet appel, en ms). Sans effet si désactivé ; ne lève jamais."""
    global _current
    if not ENABLED or _current is not None:
        return None
    try:
        _current = _Profiler(app, engine, bridge, delays, duration, emit)
        _current.schedule()
    except Exception as error:
        _current = None
        _safe_write(emit, f'idle erreur install {type(error).__name__}')
    return _current


def _safe_write(emit, line):
    try:
        if emit is None:
            import panel_profile

            emit = panel_profile._write
        emit(line)
    except Exception:
        pass


class _Profiler:
    def __init__(self, app, engine, bridge, delays, duration, emit):
        import weakref

        # Références faibles : le profileur ne doit rien maintenir en vie.
        self.app = app
        self.engine = weakref.ref(engine) if engine is not None else lambda: None
        self.bridge = weakref.ref(bridge) if bridge is not None else lambda: None
        self.delays, self.duration, self.emit = tuple(delays), duration, emit
        self.index, self.done = 0, 0
        self.timers = []  # minuteurs du profileur, exclus du relevé
        self._reset()

    def _reset(self):
        self.hooks = []  # fonctions de retrait
        self.windows = []
        self.events = self.natives = None
        self.messages = None
        self.start = self.baseline = None

    def _write(self, line):
        _safe_write(self.emit, line)

    def _fail(self, stage, error):
        line = error.__traceback__.tb_lineno if error.__traceback__ else 0
        self._write(f'idle erreur {stage} {type(error).__name__} ligne={line}')

    def schedule(self):
        for delay in self.delays:
            # Le début du repère sans sonde précède l'échantillon d'au plus sa durée.
            lead = min(self.duration, delay)
            self._later(delay - lead, self._mark_baseline)
            self._later(delay, self.begin)

    def _later(self, ms, callback):
        from PySide6.QtCore import QTimer

        timer = QTimer()
        timer.setSingleShot(True)
        timer.timeout.connect(callback)
        timer.start(ms)
        self.timers.append(timer)

    def _mark_baseline(self):
        try:
            if self.start is None:
                self.baseline = _cpu_times()
        except Exception as error:
            self._fail('repere', error)

    def begin(self):
        try:
            if self.start is not None:  # échantillon précédent encore ouvert
                return
            self.index += 1
            before, now = self.baseline, _cpu_times()
            self.baseline = _rates(before, now) if before else None
            try:
                self._hook_windows()
                self._hook_events()
                self._hook_bridge()
            except Exception as error:
                self._fail('pose', error)
            self.start = _cpu_times()
            self._later(self.duration, self.end)
        except Exception as error:
            self._fail('debut', error)
            self._unhook()

    def end(self):
        try:
            stop = _cpu_times()
            self._unhook()
            self._report(self.start, stop)
        except Exception as error:
            self._fail('echantillon', error)
        finally:
            self._unhook()
            self._reset()
            self.done += 1
            if self.done >= len(self.delays):
                global _current
                _current = None

    def _unhook(self):
        hooks, self.hooks = self.hooks, []
        for remove in reversed(hooks):
            try:
                remove()
            except Exception as error:
                self._fail('retrait', error)

    def _hook_windows(self):
        import itertools

        from PySide6.QtGui import QGuiApplication
        from PySide6.QtQuick import QQuickWindow

        for window in QGuiApplication.topLevelWindows():
            counts = {}
            if isinstance(window, QQuickWindow):
                # Émis par le fil principal. Jamais frameSwapped ici : il vient du fil de rendu, qui attendrait le GIL
                # pendant que le fil principal l'attend (interface figée).
                counter = itertools.count()

                def slot(counter=counter):
                    next(counter)

                window.afterAnimating.connect(slot)
                self.hooks.append(_disconnector(window, 'afterAnimating', slot))
                counts['afterAnimating'] = counter
            self.windows.append((window, counts))

    def _hook_events(self):
        events, natives = _event_filter(), _native_filter()
        self.app.installEventFilter(events)
        self.hooks.append(lambda: self.app.removeEventFilter(events))
        self.app.installNativeEventFilter(natives)
        self.hooks.append(lambda: self.app.removeNativeEventFilter(natives))
        self.events, self.natives = events, natives

    def _hook_bridge(self):
        client = getattr(self.bridge(), 'client', None)
        if client is None:
            return
        import itertools

        from PySide6.QtCore import Qt

        counter = itertools.count()

        def slot(*_args, counter=counter):
            next(counter)

        client.received.connect(slot, Qt.DirectConnection)
        self.hooks.append(_disconnector(client, 'received', slot))
        self.messages = counter

    def _report(self, start, stop):
        import time

        seconds = max(stop[0] - start[0], 1e-3)
        thread_cpu, process_cpu = _rates(start, stop)
        lines = []
        for stage, build in (('entete', self._header), ('fenetres', self._window_lines)):
            try:
                lines.extend(build(seconds))
            except Exception as error:
                self._fail(stage, error)
        try:
            base = (f' cpu_sans_sonde fil={self.baseline[0]:.1f}% processus={self.baseline[1]:.1f}%'
                    if self.baseline else '')
            messages = f' messages_pont={next(self.messages) / seconds:.1f}/s' if self.messages else ''
            threads, private = _process_stats()
            lines.append(f'cpu fil_principal={thread_cpu:.1f}% processus={process_cpu:.1f}%{base} '
                         f'fils={threads} prive={private:.0f}Mo{messages}')
        except Exception as error:
            self._fail('cpu', error)
        walk_start = time.perf_counter()
        try:
            running = self._running()
            lines.append(f'parcours {(time.perf_counter() - walk_start) * 1000:.0f}ms (hors echantillon) '
                         f'actifs={sum(running.values())}')
            for text, count in running.most_common(MAX_RUNNING):
                lines.append(text + (f' x{count}' if count > 1 else ''))
            if len(running) > MAX_RUNNING:
                lines.append(f'... {len(running) - MAX_RUNNING} actifs distincts omis')
        except Exception as error:
            self._fail('parcours', error)
        for stage, build in (('evenements', self._event_lines), ('natifs', self._native_lines)):
            try:
                lines.extend(build(seconds))
            except Exception as error:
                self._fail(stage, error)
        for line in lines[:MAX_LINES]:
            self._write(f'idle s{self.index} {line}')

    def _header(self, seconds):
        from PySide6.QtCore import qVersion
        from PySide6.QtQuick import QQuickWindow

        env = ' '.join(f'{k}={v}' for k, v in sorted(os.environ.items()) if k.upper().startswith('QSG_'))
        return [f'qt={qVersion()} duree={seconds:.1f}s api={QQuickWindow.graphicsApi().name} env: {env or "-"}']

    def _window_lines(self, seconds):
        import shiboken6

        rows = []
        for window, counts in self.windows:
            if not shiboken6.isValid(window):
                continue
            rates = {name: next(counter) / seconds for name, counter in counts.items()}
            screen = window.screen()
            name = window.objectName()
            rows.append((
                (rates.get('afterAnimating', 0), window.isVisible()),
                f'fenetre {_label(window)}{" nom=" + name if name else ""} visible={int(window.isVisible())} '
                f'{window.width()}x{window.height()} etat={window.visibility().name} opacite={window.opacity():.2f} '
                f'ecran={screen.refreshRate() if screen else 0:.0f}Hz images={rates.get("afterAnimating", 0):.1f}/s'))
        rows.sort(key=lambda row: row[0], reverse=True)
        lines = [text for _key, text in rows[:MAX_WINDOWS]]
        if len(rows) > MAX_WINDOWS:
            lines.append(f'... {len(rows) - MAX_WINDOWS} autres fenetres moins actives')
        return lines

    def _running(self):
        from collections import Counter

        import shiboken6
        from PySide6.QtCore import QTimer

        found, owners = Counter(), _item_windows()
        bridge = self.bridge()
        own = {shiboken6.getCppPointer(t)[0] for t in self.timers}
        # Un minuteur sans parent se reconnaît au nom de l'attribut du pont qui le porte.
        held = {shiboken6.getCppPointer(v)[0]: f'Bridge.{k}' for k, v in getattr(bridge, '__dict__', {}).items()
                if isinstance(v, QTimer) and shiboken6.isValid(v)}
        for obj in _walk(self.app, self.engine(), bridge):
            try:
                key = shiboken6.getCppPointer(obj)[0]
                if key in own:
                    continue
                text = _describe(obj, owners)
                if text and key in held:
                    text += f' attribut={held[key]}'
            except Exception:
                continue  # objet détruit pendant le parcours
            if text:
                found[text] += 1
        return found

    def _event_lines(self, seconds):
        if self.events is None:
            return []
        items = [f'{kind.name if hasattr(kind, "name") else int(kind)}:{receiver}={n / seconds:.1f}/s'
                 for (kind, receiver), n in self.events.count.most_common(15)]
        total = sum(self.events.count.values()) / seconds
        return [f'evenements total={total:.0f}/s'] + ['ev ' + ' '.join(items[i:i + 3]) for i in range(0, len(items), 3)]

    def _native_lines(self, seconds):
        if self.natives is None:
            return []
        from collections import Counter

        classes, totals = {}, Counter()
        for (source, message, hwnd), n in self.natives.count.items():
            if hwnd not in classes:
                classes[hwnd] = _window_class(hwnd)
            totals[(source, message, classes[hwnd])] += n
        items = [f'0x{message:04X}@{name}({source})={n / seconds:.1f}/s'
                 for (source, message, name), n in totals.most_common(10)]
        return [f'natifs total={sum(totals.values()) / seconds:.0f}/s'] + [
            'msg ' + ' '.join(items[i:i + 3]) for i in range(0, len(items), 3)]


def _disconnector(sender, signal, slot):
    import weakref

    ref = weakref.ref(sender)

    def remove():
        import shiboken6

        target = ref()
        if target is not None and shiboken6.isValid(target):
            getattr(target, signal).disconnect(slot)

    return remove


def _event_filter():
    from collections import Counter

    from PySide6.QtCore import QObject

    class Events(QObject):
        def __init__(self):
            super().__init__()
            self.count = Counter()

        def eventFilter(self, obj, event):
            try:
                self.count[(event.type(), obj.metaObject().className().split('_QML')[0])] += 1
            except Exception:
                pass
            return False

    return Events()


def _native_filter():
    from collections import Counter
    from ctypes import wintypes

    from PySide6.QtCore import QAbstractNativeEventFilter

    class Natives(QAbstractNativeEventFilter):
        def __init__(self):
            super().__init__()
            self.count = Counter()

        def nativeEventFilter(self, event_type, message):
            try:
                msg = wintypes.MSG.from_address(int(message))
                source = 'file' if b'dispatcher' in bytes(event_type) else 'proc'
                self.count[(source, msg.message, msg.hWnd or 0)] += 1
            except Exception:
                pass
            return False, 0

    return Natives()


def _walk(app, engine, bridge):
    """Objets atteignables (comme tools/probe_idle_bindings.py), plus les minuteurs et animations Python sans parent."""
    import gc

    import shiboken6
    from PySide6.QtCore import QAbstractAnimation, QTimer
    from PySide6.QtGui import QGuiApplication
    from PySide6.QtQuick import QQuickItem, QQuickWindow

    stack = [o for o in (app, engine, bridge, *QGuiApplication.allWindows()) if o is not None]
    if engine is not None:
        stack.extend(engine.rootObjects())
    stack.extend(o for o in gc.get_objects() if issubclass(type(o), (QTimer, QAbstractAnimation)))
    seen = {}
    while stack:
        obj = stack.pop()
        try:
            if not shiboken6.isValid(obj):
                continue
            key = shiboken6.getCppPointer(obj)[0]
            if key in seen:
                continue
            seen[key] = obj
            stack.extend(obj.children())
            if isinstance(obj, QQuickItem):
                stack.extend(obj.childItems())
            if isinstance(obj, QQuickWindow):
                stack.append(obj.contentItem())
        except Exception:
            continue
    return list(seen.values())


def _item_windows():
    """{adresse d'un élément visuel : libellé et visibilité de sa fenêtre}, par descente depuis les fenêtres.

    Jamais QQuickItem.window() : PySide rattache alors l'enveloppe Python de la fenêtre à celle de l'élément et
    l'invalide avec elle, y compris celle que le shell conserve.
    """
    import shiboken6
    from PySide6.QtGui import QGuiApplication
    from PySide6.QtQuick import QQuickWindow

    owners = {}
    for window in QGuiApplication.allWindows():
        if not isinstance(window, QQuickWindow):
            continue
        info, stack = (_label(window), window.isVisible()), [window.contentItem()]
        while stack:
            item = stack.pop()
            owners[shiboken6.getCppPointer(item)[0]] = info
            stack.extend(item.childItems())
    return owners


def _classes(obj):
    meta = obj.metaObject()
    while meta:
        yield meta.className()
        meta = meta.superClass()


def _label(obj):
    from PySide6.QtQml import qmlContext

    context = qmlContext(obj)
    url = context.baseUrl().fileName() if context else ''
    name = obj.metaObject().className().split('_QML')[0]
    return f'{name}@{url}' if url else name


def _where(obj):
    chain, node = [], obj
    while node is not None and len(chain) < 5:
        chain.append(_label(node))
        node = node.parent()
    return ' < '.join(chain)


def _target(obj, owners):
    """Visibilité et fenêtre de la cible (à défaut, du premier parent visuel)."""
    from PySide6.QtGui import QWindow
    from PySide6.QtQuick import QQuickItem

    import shiboken6

    node = obj.property('target') or obj
    while node is not None and not isinstance(node, (QQuickItem, QWindow)):
        node = node.parent()
    if node is None:
        return ''
    if isinstance(node, QWindow):
        label, shown = _label(node), node.isVisible()
    else:
        label, visible = owners.get(shiboken6.getCppPointer(node)[0], ('-', False))
        shown = visible and node.isVisible()
    return f' cible_visible={int(shown)} fenetre={label}'


def _describe(obj, owners):
    """Ligne décrivant un objet qui travaille (animation, minuteur, lecture), sinon None."""
    from PySide6.QtCore import QAbstractAnimation, QTimer

    if isinstance(obj, QTimer):
        if not obj.isActive():
            return None
        parent = obj.parent()
        owner = _label(parent) if parent is not None else '-'
        return f'QTimer {obj.interval()}ms unique={int(obj.isSingleShot())} parent={owner}'
    if isinstance(obj, QAbstractAnimation):
        if obj.state() != QAbstractAnimation.Running:
            return None
        return f'{type(obj).__name__} boucles={obj.loopCount()} {_where(obj)}'
    # Behavior : son animation enfant passe `running` à vrai pendant la transition, rien de particulier à faire.
    names = set(_classes(obj))
    running, paused = obj.property('running'), obj.property('paused')
    if 'QQmlTimer' in names:
        return (f'Timer {obj.property("interval")}ms repete={int(obj.property("repeat"))} {_where(obj)}{_target(obj, owners)}'
                if running else None)
    if 'QQuickAbstractAnimation' in names:
        if not running or paused:
            return None
        return f'anim {obj.metaObject().className().split("_QML")[0]} boucles={obj.property("loops")} {_where(obj)}{_target(obj, owners)}'
    if 'QQuickAnimatedImage' in names:
        if not obj.property('playing') or paused or (obj.property('frameCount') or 0) <= 1:
            return None
        return f'image_animee {_where(obj)}{_target(obj, owners)}'
    if names & {'QQuickFrameAnimation', 'QQuickAnimatedSprite', 'QQuickSpriteSequence', 'QQuickParticleSystem'}:
        if not running or paused:
            return None
        return f'{obj.metaObject().className().split("_QML")[0]} {_where(obj)}{_target(obj, owners)}'
    return None


def _window_class(hwnd):
    if not hwnd:
        return '(fil)'
    import ctypes
    from ctypes import wintypes

    user32 = ctypes.WinDLL('user32')
    user32.GetClassNameW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
    buffer = ctypes.create_unicode_buffer(128)
    return buffer.value if user32.GetClassNameW(hwnd, buffer, 128) else '?'


def _kernel32():
    import ctypes
    from ctypes import wintypes

    k32 = ctypes.WinDLL('kernel32')
    k32.GetCurrentProcess.restype = wintypes.HANDLE
    k32.GetCurrentThread.restype = wintypes.HANDLE
    times = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
    k32.GetProcessTimes.argtypes = k32.GetThreadTimes.argtypes = times
    return k32


def _cpu_times():
    """(horloge, cpu du fil appelant, cpu du processus) en secondes ; à appeler depuis le fil principal."""
    import ctypes
    import time
    from ctypes import wintypes

    k32 = _kernel32()
    result = [time.perf_counter()]
    for read, handle in ((k32.GetThreadTimes, k32.GetCurrentThread()), (k32.GetProcessTimes, k32.GetCurrentProcess())):
        values = [wintypes.FILETIME() for _ in range(4)]
        read(handle, *(ctypes.byref(v) for v in values))
        result.append(sum((v.dwHighDateTime << 32) | v.dwLowDateTime for v in values[2:]) / 1e7)
    return tuple(result)


def _rates(start, stop):
    seconds = max(stop[0] - start[0], 1e-3)
    return (stop[1] - start[1]) / seconds * 100, (stop[2] - start[2]) / seconds * 100


def _process_stats():
    """(nombre de fils, mémoire privée en Mo)."""
    import ctypes
    from ctypes import wintypes

    class Memory(ctypes.Structure):
        _fields_ = [('cb', wintypes.DWORD), ('faults', wintypes.DWORD)] + [(f'v{i}', ctypes.c_size_t) for i in range(9)]

    class Thread(ctypes.Structure):
        _fields_ = [(name, wintypes.DWORD) for name in ('size', 'usage', 'thread', 'owner')] + [
            ('base', wintypes.LONG), ('delta', wintypes.LONG), ('flags', wintypes.DWORD)]

    k32 = _kernel32()
    k32.K32GetProcessMemoryInfo.argtypes = [wintypes.HANDLE, ctypes.c_void_p, wintypes.DWORD]
    memory = Memory()
    memory.cb = ctypes.sizeof(memory)
    k32.K32GetProcessMemoryInfo(k32.GetCurrentProcess(), ctypes.byref(memory), memory.cb)
    k32.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
    k32.Thread32First.argtypes = k32.Thread32Next.argtypes = [wintypes.HANDLE, ctypes.c_void_p]
    k32.CloseHandle.argtypes = [wintypes.HANDLE]
    snapshot = k32.CreateToolhelp32Snapshot(0x4, 0)
    entry, count, pid = Thread(), 0, os.getpid()
    entry.size = ctypes.sizeof(entry)
    more = k32.Thread32First(snapshot, ctypes.byref(entry))
    while more:
        count += entry.owner == pid
        more = k32.Thread32Next(snapshot, ctypes.byref(entry))
    k32.CloseHandle(snapshot)
    return count, memory.v8 / 1048576
