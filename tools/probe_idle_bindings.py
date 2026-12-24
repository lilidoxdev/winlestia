"""Coût de l'interface au repos, hors écran : émissions de signaux, lectures de propriétés du pont (chaque liaison QML réévaluée
en relit au moins une), temps par état, fenêtres et threads. Aucun tube, aucune fenêtre réelle.

    python tools/probe_idle_bindings.py [--states 200] [--panes] [--animations]

--animations : avec des cartes Winjets réelles, liste ce qui tourne au repos puis en lecture (animations, Timer, QTimer <= 100 ms)
et compte sur 5 s les images par fenêtre et les événements de minuteur par objet. Témoin positif : une animation infinie volontaire.
"""
import argparse
import ctypes
import json
import os
import shutil
import sys
import tempfile
import threading
import time
from collections import Counter
from pathlib import Path
from types import SimpleNamespace

os.environ['QT_QPA_PLATFORM'] = 'offscreen'
os.environ['WINLESTIA_NO_WARMRENDER'] = '1'
DATA = tempfile.mkdtemp(prefix='wl-probe-')
os.environ['WINLESTIA_DATA_DIR'] = DATA
FRONT = Path(__file__).resolve().parent.parent / 'src' / 'frontend'
sys.path.insert(0, str(FRONT))

import shiboken6  # noqa: E402
from PySide6.QtCore import QCoreApplication, QEvent, QEventLoop, QMetaMethod, QObject, QTimer, QUrl, qInstallMessageHandler  # noqa: E402
from PySide6.QtGui import QFontDatabase, QGuiApplication  # noqa: E402
from PySide6.QtQml import QQmlApplicationEngine, QQmlComponent, qmlContext  # noqa: E402
from PySide6.QtQuick import QQuickItem, QQuickWindow  # noqa: E402
from PySide6.QtWidgets import QApplication  # noqa: E402

loops = set()
qInstallMessageHandler(lambda kind, ctx, message: loops.add(message) if 'Binding loop' in message else None)
app = QApplication([])
app.setQuitOnLastWindowClosed(False)
for font in (FRONT / 'assets' / 'fonts').glob('*.ttf'):
    QFontDatabase.addApplicationFont(str(font))

import app_state  # noqa: E402
from bridge_client import PipeClient  # noqa: E402
from localization import Translator  # noqa: E402

app_state.TRANSLATOR = Translator(tempfile.mkdtemp(prefix='wl-lang-', dir=DATA))
PipeClient.start = lambda self, *a, **k: None
import bridge as bridge_module  # noqa: E402
from shock_shot import ShockShot  # noqa: E402
from windows_player import WindowsPlayer  # noqa: E402

args = argparse.ArgumentParser()
args.add_argument('--states', type=int, default=200)
args.add_argument('--animations', action='store_true', help='liste ce qui tourne au repos (cartes Winjets comprises)')
args.add_argument('--panes', action='store_true', help='mesure aussi la première ouverture de chaque panneau')
options = args.parse_args()


def fake_state(n, playing):
    apps = [{'id': f'app{i}', 'name': f'Application {i}', 'path': ''} for i in range(150)]
    return {
        'audioReadMs': 1.0 + (n % 7) / 10,
        'diagnostics': {'cpuSeconds': n * 0.1, 'workingSet': 1000 + n},
        'performance': {'cpu': n % 30, 'memPercent': 0.4, 'samples': []},
        'sysInfo': {'osName': 'Windows 11', 'uptime': '1 h 0 min', 'userName': 'test'},
        'taskbarStats': {'app1': {'cpu': n % 5}},
        'settings': {'themeMode': 'dark', 'dockVisible': True, 'socialRailVisible': True, 'bookmarksRailVisible': True, 'pill': True},
        'dark': True, 'taskbarEnabled': True, 'networkKind': 'wifi',
        'virtualDesktops': {'count': 2, 'current': 0, 'names': ['1', '2']},
        'fullscreenMonitors': [], 'maximizedMonitors': [], 'quiet': False, 'quietForced': 'auto',
        'media': {
            'available': True, 'app': 'Lecteur', 'title': 'Titre', 'artist': 'Artiste', 'album': '', 'art': '', 'playing': playing,
            'position': 10.0 + (n * 0.5 if playing else 0), 'duration': 600.0, 'durationKnown': True, 'rate': 1, 'volume': 70,
            'canToggle': True, 'canNext': True, 'canPrevious': True, 'canSeek': True,
        },
        'controls': {'volume': 40, 'muted': False, 'device': 'HP', 'brightness': 50, 'brightnessAvailable': True, 'displays': [],
                     'wifiOn': True, 'wifi': None, 'bluetoothOn': False, 'network': 'box'},
        'social': {'muted': False, 'sound': True, 'volume': 70, 'history': [
            {'seq': 2, 'net': 'discord', 'title': 'a', 'body': 'b', 'kind': 'notif', 'at': 0}],
            'networks': [{'id': i, 'name': i.title(), 'enabled': True, 'connected': True, 'muted': False, 'count': 0}
                         for i in ('discord', 'gmail', 'instagram', 'whatsapp')]},
        'bookmarks': {'browser': 'edge', 'browsers': [], 'version': None},
        'link': None, 'music': {'enabled': True, 'state': 'idle', 'history': []}, 'quick': {}, 'lock': {'locked': False},
        'peripherals': {'enabled': False, 'devices': [], 'paired': []},
        'audioMixer': {'ready': True, 'running': True, 'applications': [], 'devices': []},
        'apps': apps, 'favorites': apps[:8], 'recent': apps[:8], 'websites': [], 'profiles': [], 'quickTabs': [],
        'taskbarApps': [{'id': f'app{i}', 'name': f'Application {i}', 'running': True, 'pinned': True, 'windows': []} for i in range(8)],
        'runningApps': [], 'trayIcons': [], 'trayMenu': {'active': False, 'ends': 0}, 'icons': {}, 'iconRevision': 1,
    }


def pump(seconds=0.0):
    end = time.monotonic() + seconds
    while True:
        app.processEvents()
        QCoreApplication.sendPostedEvents(None, 0)
        if time.monotonic() >= end:
            return
        time.sleep(0.005)


bridge = bridge_module.Bridge(SimpleNamespace(pipe='WinLestiaProbeOffline', backend_pid=0, preview=True))
bridge.pointer.stop()
bridge.city = ''
bridge.action = lambda *a, **k: None


# Cartes de test : un paquet par dossier inclus, l'exemple du dépôt, et une carte réunissant les blocs qu'ils n'emploient pas.
def winjets_state():
    root = FRONT.parent.parent
    packages = []
    for folder in (*sorted((FRONT.parent / 'winjets' / 'builtin').iterdir()),
        root / 'docs' / 'winjets' / 'examples' / 'com.exemple.citation'):
        manifest = json.loads((folder / 'manifest.json').read_text('utf-8'))
        definition = json.loads((folder / 'widget.json').read_text('utf-8'))
        packages.append({'id': manifest['id'], 'name': manifest['name'], 'builtin': True, 'dir': str(folder), 'network': [],
                         'definition': definition, 'manifest': manifest})
    blocks = [{'type': 'dots', 'pattern': 'torus'}, {'type': 'visualizer'}, {'type': 'media'},
              {'type': 'clock', 'showSeconds': True}, {'type': 'clock', 'variant': 'analog', 'seconds': True},
              {'type': 'progress', 'variant': 'ring', 'value': '{{ system.cpu }}'}]
    packages.append({'id': 'test.tout', 'name': 'Tout', 'builtin': False, 'dir': '', 'network': [], 'manifest': {},
                     'definition': {'size': {'default': [352, 352], 'min': [168, 168], 'max': [720, 720]},
                                    'layouts': [{'minWidth': 0, 'root': {'type': 'column', 'children': blocks}}]}})
    instances = [{'id': 'i-' + p['id'], 'packageId': p['id'], 'hidden': False, 'settings': {}, 'state': {}} for p in packages]
    return {'editMode': False, 'packages': packages, 'instances': instances, 'data': {}, 'lastImport': {}}


if options.animations:
    WINJETS = winjets_state()
    base_state = fake_state

    def fake_state(n, playing):
        return {**base_state(n, playing), 'winjets': WINJETS}


bridge.update_state({'state': fake_state(0, False)})

getters = {}
for cls in (bridge_module.Bridge, WindowsPlayer):
    for klass in cls.__mro__:
        for name, value in vars(klass).items():
            fget = getattr(value, 'fget', None)
            if type(value).__name__ == 'Property' and hasattr(fget, '__code__'):
                getters.setdefault(fget.__code__, f'{cls.__name__}.{name}')

signals = Counter()
meta = bridge.metaObject()
for source, prefix in ((bridge, ''), (bridge._player, 'player.')):
    meta = source.metaObject()
    for i in range(meta.methodCount()):
        method = meta.method(i)
        name = bytes(method.name()).decode()
        if method.methodType() == QMetaMethod.Signal and (name.endswith('Changed') or name in ('changed', 'positionUpdated')):
            if not method.parameterCount() and name not in ('destroyed', 'objectNameChanged'):
                getattr(source, name).connect(lambda *a, k=prefix + name: signals.update((k,)))

engine = QQmlApplicationEngine()
bridge.engine = engine
shock = ShockShot()
engine.addImportPath(str(FRONT / 'qml'))
engine.addImageProvider('capture', bridge.capture.provider)
engine.addImageProvider('shockshot', shock.provider)
engine.rootContext().setContextProperty('ShockShot', shock)
engine.rootContext().setContextProperty('Bridge', bridge)
engine.load(QUrl.fromLocalFile(str(FRONT / 'qml' / 'Main.qml')))
root = engine.rootObjects()[0]
bridge.top = root
bridge.update_state({'state': fake_state(1, False)})
pump(3.5)  # préchargement échelonné des panneaux


def private_mb():
    class Counters(ctypes.Structure):
        _fields_ = [('cb', ctypes.c_ulong), ('faults', ctypes.c_ulong)] + [(f'v{i}', ctypes.c_size_t) for i in range(9)]

    k32 = ctypes.windll.kernel32
    k32.GetCurrentProcess.restype = ctypes.c_void_p
    k32.K32GetProcessMemoryInfo.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_ulong]
    counters = Counters()
    counters.cb = ctypes.sizeof(counters)
    k32.K32GetProcessMemoryInfo(k32.GetCurrentProcess(), ctypes.byref(counters), counters.cb)
    return round(counters.v8 / 1048576, 1)


def walk():
    """Tous les objets atteignables : enfants QObject et enfants visuels, depuis les fenêtres, le moteur et le pont."""
    seen, stack = {}, [app, engine, bridge, *engine.rootObjects(), *QGuiApplication.allWindows()]
    while stack:
        obj = stack.pop()
        key = shiboken6.getCppPointer(obj)[0]
        if key in seen:
            continue
        seen[key] = obj
        stack.extend(obj.children())
        if isinstance(obj, QQuickItem):
            stack.extend(obj.childItems())
        if isinstance(obj, QQuickWindow):
            stack.append(obj.contentItem())
    return list(seen.values())


def classes(obj):
    meta = obj.metaObject()
    while meta:
        yield meta.className()
        meta = meta.superClass()


def where(obj):
    """Fichier QML et chaîne des parents, pour retrouver l'objet dans les sources."""
    chain, node = [], obj
    while node is not None and len(chain) < 7:
        context = qmlContext(node)
        url = context.baseUrl().fileName() if context else ''
        name = node.metaObject().className().split('_QML')[0]
        chain.append(f'{name}@{url}' if url else name)
        node = node.parent()
    return ' < '.join(chain)


class TimerEvents(QObject):
    def __init__(self):
        super().__init__()
        self.count, self.example = Counter(), {}

    def eventFilter(self, obj, event):
        if event.type() == QEvent.Timer:
            key = obj.metaObject().className()
            self.count[key] += 1
            self.example.setdefault(key, where(obj))
        return False


def idle_report(label, seconds=5.0):
    # Temps processeur d'abord, sans crochet ni filtre Python ; boucle bloquante (processEvents avec délai tournerait à vide).
    loop = QEventLoop()
    QTimer.singleShot(int(seconds * 1000), loop.quit)
    cpu = time.process_time()
    loop.exec()
    cpu = (time.process_time() - cpu) / seconds * 100
    frames = Counter()
    hooks = []
    for i, window in enumerate(QGuiApplication.allWindows()):
        if isinstance(window, QQuickWindow):
            name = f'{i}:{window.title() or window.metaObject().className()} visible={window.isVisible()}'
            for signal in ('frameSwapped', 'afterAnimating'):
                slot = lambda name=name, signal=signal: frames.update((f'{signal} {name}',))
                getattr(window, signal).connect(slot)
                hooks.append((getattr(window, signal), slot))
    events = TimerEvents()
    app.installEventFilter(events)
    loop = QEventLoop()
    QTimer.singleShot(int(seconds * 1000), loop.quit)
    loop.exec()
    app.removeEventFilter(events)
    for signal, slot in hooks:
        signal.disconnect(slot)
    objects = walk()
    print(f'--- [{label}] {len(objects)} objets, fenêtres visibles={sum(w.isVisible() for w in QGuiApplication.allWindows())}')
    for obj in objects:
        names = list(classes(obj))
        if 'QQuickAbstractAnimation' in names and obj.property('running') and not obj.property('paused'):
            print(f'  ANIMATION loops={obj.property("loops")} {where(obj)}')
        elif 'QQmlTimer' in names and obj.property('running'):
            print(f'  Timer {obj.property("interval")} ms repeat={obj.property("repeat")} {where(obj)}')
        elif isinstance(obj, QTimer) and obj.isActive() and obj.interval() <= 100:
            print(f'  QTimer {obj.interval()} ms {where(obj)}')
    print(f'  processeur : {cpu:.1f} % d\'un cœur (rendu hors écran)')
    print('  images :', dict(frames))
    for key, count in events.count.most_common():
        print(f'  événements de minuteur {key} : {count / seconds:.1f}/s  ex. {events.example[key]}')


def animations():
    cards = [w for w in QGuiApplication.allWindows() if w.property('instanceId')]
    print(f'cartes={len(cards)} visibles={sum(w.isVisible() for w in cards)} suspendues={sum(bool(w.property("paused")) for w in cards)}')
    silent = {'available': False, 'playing': False}
    for label, media, playing in (('sans musique', silent, False), ('musique en lecture', None, True), ('musique arrêtée', silent, False)):
        state = fake_state(3000, playing)
        if media:
            state['media'] = media
        bridge.update_state({'state': state})
        pump(4.0)
        idle_report(label)
    control = QQmlComponent(engine)
    control.setData(b'import QtQuick\nItem { property real v; '
                        b'NumberAnimation on v { from: 0; to: 1; duration: 300; loops: Animation.Infinite } }',
                    QUrl.fromLocalFile(str(FRONT / 'qml' / 'TemoinPositif.qml')))
    witness = control.create()
    witness.setParent(engine)
    idle_report('témoin positif : une animation infinie doit apparaître', 2.0)


def run(label, playing):
    bridge.update_state({'state': fake_state(1000, playing)})
    pump(0.3)
    reads = Counter()

    def profile(frame, event, arg):
        if event == 'call':
            name = getters.get(frame.f_code)
            if name:
                reads[name] += 1

    signals.clear()
    sys.setprofile(profile)
    for n in range(1001, 1001 + options.states):
        bridge.update_state({'state': fake_state(n, playing)})
        pump()
    sys.setprofile(None)
    emitted = dict(signals)
    # Temps mesuré sans le profileur.
    states = [fake_state(n, playing) for n in range(2001, 2001 + options.states)]
    start = time.perf_counter()
    for state in states:
        bridge.update_state({'state': state})
        pump()
    elapsed = (time.perf_counter() - start) * 1000 / options.states
    print(f'[{label}] {options.states} états : changed={emitted.get("changed", 0)} '
          f'lectures/état={sum(reads.values()) / options.states:.1f} ms/état={elapsed:.2f}')
    print('  signaux :', json.dumps(dict(sorted(emitted.items()))))
    print('  lectures les plus fréquentes :', reads.most_common(6))


if options.animations:
    try:
        animations()
    except BaseException:
        import traceback

        traceback.print_exc()
    sys.stdout.flush()
    shutil.rmtree(DATA, ignore_errors=True)
    # TerminateProcess : os._exit fait planter shiboken à la fermeture (fenêtre d'erreur Windows).
    sys.stdout.flush()
    __import__('ctypes').windll.kernel32.TerminateProcess(__import__('ctypes').c_void_p(-1), 0)

run('repos', False)
run('lecture', True)
print(f'fenêtres={len(QGuiApplication.allWindows())} visibles={sum(w.isVisible() for w in QGuiApplication.allWindows())} '
      f'threads_python={threading.active_count()} mémoire_privée_Mo={private_mb()}')

if options.panes:
    for mode in ('tools', 'audio', 'mixer', 'capture', 'clipboard', 'settings', 'palette', 'workspace', 'controls'):
        times = []
        for _ in range(2):
            start = time.perf_counter()
            from PySide6.QtCore import Q_ARG, QMetaObject

            QMetaObject.invokeMethod(root, 'openMode', Q_ARG('QVariant', mode))
            pump()
            times.append(round((time.perf_counter() - start) * 1000, 1))
            pump(0.4)
            QMetaObject.invokeMethod(root, 'openMode', Q_ARG('QVariant', 'close'))
            pump(0.4)
        print(f'ouverture {mode}: 1re={times[0]} ms 2e={times[1]} ms')

print(f'boucles de liaison : {len(loops)}', *sorted(loops), sep='\n  ')
bridge.walltheme.stop()
sys.stdout.flush()
shutil.rmtree(DATA, ignore_errors=True)
# TerminateProcess : os._exit fait planter shiboken à la fermeture (fenêtre d'erreur Windows).
sys.stdout.flush()
__import__('ctypes').windll.kernel32.TerminateProcess(__import__('ctypes').c_void_p(-1), 0)
