# Retour au jeu : fenêtre mémorisée puis rendue, texte de recherche conservé, gestes de bord coupés en plein écran.
import sys, unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import bridge_actions
from bridge_actions import ActionMixin
from bridge_palette import PaletteMixin
from bridge_pointer import PointerMixin
from foreground_memory import ForegroundMemory

GAME, OTHER, OURS, DESKTOP = 100, 200, 300, 400
ME = 9


class Api:
    def __init__(self):
        self.current = GAME
        self.pids = {GAME: 1, OTHER: 2, OURS: ME, DESKTOP: 3}
        self.minimized = set()
        self.hidden = set()
        self.given, self.restored, self.forced = [], [], []
        self.refusals = 0

    def foreground(self):
        return self.current

    def pid(self, hwnd):
        return self.pids.get(hwnd, 0)

    def class_name(self, hwnd):
        return 'Progman' if hwnd == DESKTOP else 'Game'

    def exists(self, hwnd):
        return hwnd in self.pids

    def visible(self, hwnd):
        return hwnd not in self.hidden

    def iconic(self, hwnd):
        return hwnd in self.minimized

    def restore(self, hwnd):
        self.restored.append(hwnd)

    def give(self, hwnd):
        self.given.append(hwnd)

    def force(self, hwnd):
        self.forced.append(hwnd)
        if len(self.forced) > self.refusals:
            self.current = hwnd


def opened():
    api = Api()
    memory = ForegroundMemory((ME,), api)
    memory.remember()
    api.current = OURS
    return api, memory


class MemoryTests(unittest.TestCase):
    def test_returns_to_the_game_and_restores_it_if_our_opening_minimized_it(self):
        api, memory = opened()
        api.minimized.add(GAME)
        self.assertTrue(memory.restore())
        self.assertEqual((api.restored, api.given), ([GAME], [GAME]))
        self.assertFalse(memory.restore())

    def test_moving_between_panels_keeps_the_first_window(self):
        api, memory = opened()
        memory.remember()
        self.assertTrue(memory.restore())
        self.assertEqual(api.given, [GAME])

    def test_a_window_hidden_meanwhile_stays_hidden(self):
        api, memory = opened()
        api.hidden.add(GAME)
        self.assertFalse(memory.restore())
        self.assertEqual(api.given, [])

    def test_never_takes_the_foreground_back_from_another_application(self):
        api, memory = opened()
        api.current = OTHER
        self.assertFalse(memory.restore())
        self.assertEqual(api.given, [])

    def test_recycled_or_closed_window_is_ignored(self):
        api, memory = opened()
        api.pids[GAME] = 77
        self.assertFalse(memory.restore())
        api, memory = opened()
        del api.pids[GAME]
        self.assertFalse(memory.restore())
        self.assertEqual(api.given, [])

    def test_desktop_is_not_a_destination(self):
        api = Api()
        memory = ForegroundMemory((ME,), api)
        api.current = DESKTOP
        memory.remember()
        api.current = OURS
        self.assertFalse(memory.restore())


class Field:
    def __init__(self, text):
        self.text = text

    def property(self, _):
        return self.text

    def setProperty(self, _, value):
        self.text = value


class Palette(PaletteMixin):
    def __init__(self):
        self.field = Field('ancien')
        self._palette_fresh = True

    def palette_field(self):
        return self.field


class PaletteTextTests(unittest.TestCase):
    def test_text_is_cleared_once_per_opening(self):
        host = Palette()
        self.assertEqual(host.beginPalette(), '')
        host.field.text = 'fire'
        self.assertEqual(host.beginPalette(), 'fire')

    def test_only_results_that_launch_nothing_give_the_window_back(self):
        for kind, returns in (('calc', True), ('emoji', True), ('wallpaper', True), ('app', False)):
            host = Palette()
            calls = []
            host.query = ''
            host.dismissPanel = lambda: calls.append('dismiss')
            host.closePanel = lambda: calls.append('close')
            host.action = lambda *a: None
            host.setWallpaper = lambda key: None
            host.executeResult({'kind': kind, 'id': 'x', 'name': '= 1'})
            self.assertEqual(calls, ['dismiss' if returns else 'close'], kind)


class Top:
    def requestActivate(self):
        pass

    def isVisible(self):
        return True

    def winId(self):
        return OURS


class Activation(ActionMixin):
    def __init__(self, refusals):
        api = Api()
        api.refusals = refusals
        self.foreground = ForegroundMemory((ME,), api)
        self.top = Top()
        self.mode = 'palette'
        self._activation = 0


class ActivationTests(unittest.TestCase):
    def run_activation(self, host):
        pending = []
        with mock.patch.object(bridge_actions.QTimer, 'singleShot', lambda _, call: pending.append(call)):
            host.activate()
            while pending:
                pending.pop(0)()
        return host.foreground.api

    def test_retries_until_the_window_is_in_front(self):
        self.assertEqual(len(self.run_activation(Activation(2)).forced), 3)

    def test_retries_are_bounded(self):
        api = self.run_activation(Activation(1000))
        self.assertEqual(len(api.forced), len(ActionMixin.ACTIVATE_DELAYS) + 1)


class Point:
    def y(self):
        return 0


class Guard(PointerMixin):
    def __init__(self, fullscreen, settings, forced='auto'):
        self.fullscreen_names = fullscreen
        self._state = {'settings': settings}
        self.quiet_forced = forced


class GameGuardTests(unittest.TestCase):
    def test_edge_gestures_are_off_only_in_fullscreen(self):
        self.assertTrue(Guard(('A',), {}).game_guard('A'))
        self.assertFalse(Guard((), {}).game_guard('A'))
        self.assertFalse(Guard(('A',), {'quietFullscreen': False}).game_guard('A'))
        self.assertFalse(Guard(('A',), {}, 'off').game_guard('A'))


if __name__ == '__main__':
    unittest.main()
