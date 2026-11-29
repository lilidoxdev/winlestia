# Pile des Winjets : cible d'insertion juste au-dessus du bureau (jamais HWND_BOTTOM) et transitions de mode.
import sys, unittest
from pathlib import Path
from types import SimpleNamespace

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from desktop_layer import HWND_BOTTOM, HWND_TOP, SWP_NOZORDER, bottom_insert_after, forced_insert_after, next_mode
from bridge_pointer import PointerMixin


class StackTests(unittest.TestCase):
    def test_below_first_foreign_window_above_desktop(self):
        self.assertEqual(bottom_insert_after([(10, False), (11, False)], set()), 10)

    def test_skips_own_cards(self):
        self.assertEqual(bottom_insert_after([(5, False), (6, False), (10, False)], {5, 6}), 10)

    def test_nothing_above_means_top_of_normal_band(self):
        self.assertEqual(bottom_insert_after([], set()), HWND_TOP)
        self.assertEqual(bottom_insert_after([(5, False)], {5}), HWND_TOP)

    def test_topmost_neighbour_never_makes_card_topmost(self):
        self.assertEqual(bottom_insert_after([(9, True)], set()), HWND_TOP)

    def test_never_bottom(self):
        self.assertNotEqual(bottom_insert_after([], set()), HWND_BOTTOM)

    def test_forced_insert_after(self):
        self.assertEqual(forced_insert_after('bottom', HWND_TOP, 0, 10), (10, 0))
        self.assertIsNone(forced_insert_after('bottom', 10, 0, 10))
        self.assertIsNone(forced_insert_after('bottom', HWND_TOP, SWP_NOZORDER, 10))
        self.assertIsNone(forced_insert_after('edit', HWND_TOP, 0, 10))

    def test_next_mode(self):
        self.assertEqual(next_mode('bottom', 'desktop', False, True), 'above')
        self.assertEqual(next_mode('bottom', 'desktop', False, False), 'bottom')
        self.assertEqual(next_mode('above', 'other', False), 'bottom')
        self.assertEqual(next_mode('edit', 'other', False), 'edit')


class PointerGateTests(unittest.TestCase):
    def host(self, editing):
        host = PointerMixin()
        host._winjets = SimpleNamespace(_edit=editing)
        return host

    def test_editing_flag(self):
        self.assertTrue(self.host(True).winjets_editing())
        self.assertFalse(self.host(False).winjets_editing())
        self.assertFalse(PointerMixin().winjets_editing())

    def test_dwell_fire_silent_while_editing(self):
        sent = []
        host = self.host(True)
        host.shellEvent = SimpleNamespace(emit=sent.append)
        host.top_dwell_fire()
        self.assertEqual(sent, [])


if __name__ == '__main__':
    unittest.main()
