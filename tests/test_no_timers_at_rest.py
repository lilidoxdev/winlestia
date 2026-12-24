"""Au repos, aucun minuteur répétitif hors liste explicite ; les changements de géométrie et de visibilité sont des événements."""
import os
import sys
import tempfile
from pathlib import Path
from types import SimpleNamespace

import pytest

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
os.environ.setdefault('WINLESTIA_DATA_DIR', tempfile.mkdtemp(prefix='wl-rest-'))

FRONT = Path(__file__).resolve().parent.parent / 'src' / 'frontend'
sys.path.insert(0, str(FRONT))

from PySide6.QtCore import Qt, QTimer, QUrl  # noqa: E402
from PySide6.QtQml import QQmlComponent, QQmlEngine  # noqa: E402
from PySide6.QtTest import QTest  # noqa: E402
from PySide6.QtWidgets import QApplication  # noqa: E402


@pytest.fixture(scope='module')
def shell():
    app = QApplication.instance() or QApplication([])
    import app_state
    from bridge_client import PipeClient
    from localization import Translator

    app_state.TRANSLATOR = app_state.TRANSLATOR or Translator(tempfile.mkdtemp(prefix='wl-lang-'))
    original = PipeClient.start
    PipeClient.start = lambda self, *a, **k: None
    from bridge import Bridge
    from native_glass import NativeGlass
    from surface_geometry import SurfaceScene

    bridge = Bridge(SimpleNamespace(pipe='WinLestiaRestOffline', backend_pid=0, preview=True))
    PipeClient.start = original
    bridge.action = lambda *a, **k: None
    engine = QQmlEngine()
    component = QQmlComponent(engine)
    component.setData(b'import QtQuick\nimport QtQuick.Window\nWindow { width: 300; height: 200; visible: false\n'
                      b'property real panelHeight: 100; property real offset: 0 }', QUrl())
    bridge.top = component.create()
    bridge.dock = None
    bridge.surface_scene = SurfaceScene(bridge)
    bridge.glass = NativeGlass(bridge, library='absente.dll')
    app.processEvents()
    yield bridge
    bridge.glass.stop()
    bridge.surface_scene.stop()
    bridge.pointer.stop()
    bridge.walltheme.stop()


def repeating(bridge):
    return [t for t in bridge.findChildren(QTimer) if t.isActive() and not t.isSingleShot()]


def settle():
    QTest.qWait(120)


def deliver():
    """Seulement les événements en file (minuteurs à 0 ms) : un minuteur périodique n'a pas le temps de compenser."""
    for _ in range(3):
        QApplication.processEvents()


def test_only_the_pointer_timer_repeats_at_rest(shell):
    settle()
    # Liste blanche : le pointeur (bords d'écran), tant que la session est ouverte.
    assert repeating(shell) == [shell.pointer]


def test_session_lock_stops_every_repeating_timer(shell):
    shell.glass.set_session_locked(True)
    shell.set_session_locked(True)
    assert repeating(shell) == []
    shell.glass.set_session_locked(False)
    shell.set_session_locked(False)
    assert shell.pointer.isActive()


def test_safety_check_runs_only_while_a_surface_is_visible(shell):
    shell.top.setProperty('visible', True)
    settle()
    timer = shell.glass.timer
    assert timer.isActive() and timer.interval() >= 2000 and timer.timerType() == Qt.VeryCoarseTimer
    shell.top.setProperty('visible', False)
    settle()
    assert not timer.isActive()


@pytest.mark.parametrize('name, value', [('panelHeight', 140.0), ('offset', 12.0), ('width', 340), ('x', 40), ('visible', False)])
def test_window_changes_reach_the_surfaces(shell, name, value):
    shell.top.setProperty('visible', True)
    settle()
    if name == 'offset':  # ne déplace que le dock : la passe doit tout de même avoir lieu
        shell.surface_scene.signature = None
    assert not [t for t in shell.surface_scene.findChildren(QTimer) if t.isActive() and not t.isSingleShot()]
    before = shell.surface_scene.revision
    shell.top.setProperty(name, value)
    deliver()
    assert shell.surface_scene.revision > before


def test_state_delta_is_merged_and_local_edits_do_not_reach_the_cache(shell):
    client = shell.client
    rows = client.merge_state({'state': {'controls': {'displays': [{'id': 'a', 'value': 40}]}}, 'stateRev': 1,
                               'stateDelta': False})
    rows['state']['controls']['displays'][0]['value'] = 90  # écriture optimiste, refusée par le moteur
    same = client.merge_state({'state': {}, 'stateRev': 1, 'stateDelta': True})
    assert same['state']['controls']['displays'][0]['value'] == 40
    full = client.merge_state({'state': {'settings': {'a': 1}, 'dark': True, 'gone': 1}, 'stateRev': 1, 'stateDelta': False})
    full['state']['settings']['a'] = 9
    merged = client.merge_state({'state': {'dark': False}, 'stateRev': 2, 'stateDelta': True, 'stateRemoved': ['gone']})
    assert merged['state'] == {'settings': {'a': 1}, 'dark': False}
    assert client.state_rev == 2
    assert client.merge_state({'state': {'x': 1}})['state'] == {'x': 1}  # moteur sans révision


@pytest.mark.parametrize('name', ['settingsChanged', 'frameChanged', 'lockChanged', 'screensChanged'])
def test_section_signals_reach_the_glass(shell, name):
    settle()
    shell.glass.settle.stop()
    before = shell.glass.last_run
    getattr(shell, name).emit()
    deliver()
    assert shell.glass.last_run > before


def test_locked_session_ignores_sync_requests_and_resyncs_on_unlock(shell):
    settle()
    shell.glass.set_session_locked(True)
    before = shell.glass.last_run
    shell.glass.request_sync()
    shell.glass.screens_moved()
    assert not shell.glass.queued and not shell.glass.settle.isActive()
    deliver()
    assert shell.glass.last_run == before
    shell.glass.set_session_locked(False)
    deliver()
    assert shell.glass.last_run > before


def test_foreground_event_also_arms_the_settle_shot(shell):
    settle()
    shell.glass.settle.stop()
    shell.glass.callback(None, 3, None, 0, 0, 0, 0)
    assert shell.glass.settle.isActive()


@pytest.fixture
def session(shell, monkeypatch):
    import session_watch

    calls = SimpleNamespace(registered=[], unregistered=[], hooks=[], ok=True, unlocked=False)
    for name, fake in (('register', lambda hwnd: calls.registered.append(hwnd) or calls.ok),
                       ('unregister', calls.unregistered.append),
                       ('session_unlocked', lambda: calls.unlocked),
                       ('hook_foreground', lambda callback: calls.hooks.append(callback) or 1),
                       ('unhook', lambda handle: calls.hooks.clear())):
        monkeypatch.setattr(session_watch, name, fake, raising=False)
    watches = []

    def make():
        watch = session_watch.SessionWatch(shell.top)
        watch.changes = []
        watch.lockedChanged.connect(watch.changes.append)
        watches.append(watch)
        return watch

    calls.make = make
    yield calls
    for watch in watches:
        watch.stop()


def test_missed_unlock_is_recovered_on_a_foreground_event(session):
    watch = session.make()
    watch.handle(7)
    assert watch.changes == [True] and len(session.hooks) == 1
    session.hooks[0](None, 3, None, 0, 0, 0, 0)
    assert watch.locked  # Windows dit encore verrouillé
    session.unlocked = True
    session.hooks[0](None, 3, None, 0, 0, 0, 0)
    assert watch.changes == [True, False] and not session.hooks


def test_failed_registration_never_reports_a_lock(session):
    session.ok = False
    watch = session.make()
    watch.handle(7)
    assert watch.changes == [] and not watch.locked


def test_recreated_window_is_registered_again(shell, session):
    watch = session.make()
    first = watch.hwnd
    shell.top.destroy()
    shell.top.create()
    deliver()
    assert watch.hwnd == int(shell.top.winId()) != first
    assert session.unregistered == [first] and session.registered[-1] == watch.hwnd


def test_bridge_stop_stops_the_session_watch(shell, monkeypatch):
    stopped = []
    for name in ('glass', 'surface_scene', 'walltheme', 'pointer', 'client'):
        monkeypatch.setattr(shell, name, SimpleNamespace(stop=lambda: None, wait=lambda *a: None))
    monkeypatch.setattr(shell, 'session', SimpleNamespace(stop=lambda: stopped.append(True)), raising=False)
    shell.stop()
    assert stopped
