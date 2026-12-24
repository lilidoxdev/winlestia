# Révélation du dock en plein écran (Win seul) : activation, bascule et arrêt, uniquement sur un écran en plein écran.
import sys, unittest
from unittest import mock
from pathlib import Path
from types import SimpleNamespace

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import bridge_pointer
from bridge_pointer import PointerMixin


class Screen:
    def __init__(self, name):
        self._name = name

    def name(self):
        return self._name


class Signal:
    def __init__(self):
        self.sent = []

    def emit(self, *args):
        self.sent.append(args)


class Host(PointerMixin):
    def __init__(self, fullscreen):
        self._screen = Screen('A')
        self.fullscreen_names = fullscreen
        self.frameChanged = Signal()
        self.shellEvent = Signal()


class DockPeekTests(unittest.TestCase):
    def test_ignored_outside_fullscreen(self):
        host = Host(())
        self.assertIsNone(host.dock_peek_toggle())
        self.assertEqual(host.peek_screen, '')

    def test_set_then_toggle_off(self):
        host = Host(('A',))
        self.assertEqual(host.dock_peek_toggle(), 'on')
        self.assertEqual(host.peek_screen, 'A')
        host._peek_toggled_at = -1  # hors du délai anti-rebond
        self.assertEqual(host.dock_peek_toggle(), 'off')
        self.assertEqual(host.peek_screen, '')
        self.assertIn(('dockHide',), host.shellEvent.sent)

    def test_clear_is_idempotent(self):
        host = Host(('A',))
        host.dock_peek_clear()
        self.assertEqual(host.shellEvent.sent, [])

    def test_ends_when_fullscreen_disappears(self):
        host = Host(('A',))
        host.dock_peek_toggle()
        host.dock_peek_sync()
        self.assertEqual(host.peek_screen, 'A')
        host.fullscreen_names = ()
        host.dock_peek_sync()
        self.assertEqual(host.peek_screen, '')

    def test_second_toggle_within_debounce_is_ignored(self):
        host = Host(('A',))
        self.assertEqual(host.dock_peek_toggle(), 'on')
        self.assertEqual(host.dock_peek_toggle(), 'ignored')
        self.assertEqual(host.peek_screen, 'A')

    def test_accepts_screen_reported_by_backend_with_stale_cache(self):
        host = Host(())
        host._backend_fullscreen_names = ('A',)
        self.assertEqual(host.dock_peek_toggle(), 'on')
        self.assertEqual(host.peek_screen, 'A')
        self.assertEqual(host.fullscreen_names, ('A',))


class Timer:
    def __init__(self):
        self.active = False

    def isActive(self):
        return self.active

    def start(self):
        self.active = True

    def stop(self):
        self.active = False


class TopDwellTests(unittest.TestCase):
    def test_timer_started_once_on_entry_and_cancelled_on_exit(self):
        host = Host(('A',))
        host._top_dwell = Timer()
        host.top_dwell_track(True)
        self.assertTrue(host._top_dwell.active)
        host.top_dwell_track(True)
        self.assertTrue(host._top_dwell.active)
        host.top_dwell_track(False)
        self.assertFalse(host._top_dwell.active)

    def test_no_timer_created_while_outside_band(self):
        host = Host(('A',))
        host.top_dwell_track(False)
        self.assertIsNone(getattr(host, '_top_dwell', None))

    def test_band_is_strict(self):
        geometry = SimpleNamespace(top=lambda: 0, center=lambda: SimpleNamespace(x=lambda: 500))
        host = Host(())
        pt = lambda x, y: SimpleNamespace(x=lambda: x, y=lambda: y)
        self.assertTrue(host.top_band(pt(500, 1), geometry, 1))
        self.assertFalse(host.top_band(pt(500, 2), geometry, 1))
        self.assertFalse(host.top_band(pt(1200, 0), geometry, 1))

    def test_fire_peeks_only_if_pointer_still_in_band(self):
        host = Host(())  # hors plein écran : en jeu, le maintien au bord est coupé (test_game_return)
        geometry = SimpleNamespace(top=lambda: 0, center=lambda: SimpleNamespace(x=lambda: 500))
        screen = SimpleNamespace(geometry=lambda: geometry, name=lambda: 'A')
        pt = lambda y: SimpleNamespace(x=lambda: 500, y=lambda: y)
        with mock.patch.object(bridge_pointer.QApplication, 'screenAt', return_value=screen):
            with mock.patch.object(bridge_pointer.QCursor, 'pos', return_value=pt(40)):
                host.top_dwell_fire()
            self.assertEqual(host.shellEvent.sent, [])
            with mock.patch.object(bridge_pointer.QCursor, 'pos', return_value=pt(0)):
                host.top_dwell_fire()
        self.assertEqual(host.shellEvent.sent, [('peek',)])


class RefreshOrderTests(unittest.TestCase):
    def test_fullscreen_names_refreshed_before_quiet_slow_return(self):
        host = Host(())
        geometry = SimpleNamespace(top=lambda: 0, center=lambda: SimpleNamespace(x=lambda: 500))
        screen = Screen('A')
        screen.geometry = lambda: geometry
        host._backend_fullscreen = True  # le cache local reste vide : le rafraîchissement ne change rien ici
        host.poll_file_drag = lambda: None
        host.modal = False
        host.top = SimpleNamespace(isVisible=lambda: False)
        host.args = SimpleNamespace(backend_pid=0)
        host.edge_policy = SimpleNamespace(away_since=0)
        host.quiet_slow = lambda: True
        host._state = {}
        calls = []
        host.fullscreen = lambda s=None: calls.append(s) or True
        host._backend_fullscreen = False  # détection locale : doit tourner même en mode silencieux lent
        pt = SimpleNamespace(x=lambda: 500, y=lambda: 300)
        with mock.patch.object(bridge_pointer.QCursor, 'pos', return_value=pt), mock.patch.object(
            bridge_pointer.QApplication, 'screenAt', return_value=screen
        ), mock.patch.object(bridge_pointer.QApplication, 'screens', return_value=[screen]):
            host._screen = screen
            host._poll_pointer()
        self.assertEqual(host.fullscreen_names, ('A',))
        self.assertTrue(calls)


class WorkScreenFrozenTests(unittest.TestCase):
    def poll(self, frozen):
        a, b = Screen('A'), Screen('B')
        for s in (a, b):
            s.geometry = lambda: SimpleNamespace(top=lambda: 0, center=lambda: SimpleNamespace(x=lambda: 500))
        host = Host(())
        host._screen = a
        host.geometryChanged = Signal()
        host.changed = Signal()
        host.poll_file_drag = lambda: None
        host.modal = False
        host.top = SimpleNamespace(isVisible=lambda: False)
        host.args = SimpleNamespace(backend_pid=0)
        host.edge_policy = SimpleNamespace(away_since=0)
        host.quiet_slow = lambda: True
        host.top_shown = lambda: False
        host.scale_frozen = lambda: frozen
        host._state = {}
        host._backend_fullscreen = False
        host.fullscreen = lambda s=None: False
        pt = SimpleNamespace(x=lambda: 500, y=lambda: 300)
        with mock.patch.object(bridge_pointer.QCursor, 'pos', return_value=pt), mock.patch.object(
            bridge_pointer.QApplication, 'screenAt', return_value=b
        ), mock.patch.object(bridge_pointer.QApplication, 'screens', return_value=[a, b]):
            host._poll_pointer()
        return host, a, b

    def test_open_panel_keeps_work_screen(self):
        host, a, _ = self.poll(True)
        self.assertIs(host._screen, a)

    def test_closed_panel_follows_cursor(self):
        host, _, b = self.poll(False)
        self.assertIs(host._screen, b)


class PointerPaceTests(unittest.TestCase):
    def pace(self, y):
        host = Host(('A',))
        host.quiet_slow = lambda: True
        host.top = None
        host.pointer = mock.Mock()
        host.pointer.interval.return_value = 0
        screen = Screen('A')
        screen.geometry = lambda: SimpleNamespace(top=lambda: 0)
        pt = SimpleNamespace(x=lambda: 500, y=lambda: y)
        with mock.patch.object(bridge_pointer.QCursor, 'pos', return_value=pt), mock.patch.object(
            bridge_pointer.QApplication, 'screenAt', return_value=screen
        ):
            host.pointer_pace()
        return host.pointer.setInterval.call_args[0][0]

    def test_quiet_slow_is_500_away_from_top_edge(self):
        self.assertEqual(self.pace(300), 500)

    def test_quiet_slow_is_250_at_top_edge(self):
        self.assertEqual(self.pace(5), 250)


if __name__ == '__main__':
    unittest.main()
