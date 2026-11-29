# Échelle d'interface : références, bornes et surcharge WINLESTIA_UI_SCREEN.
import sys, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from ui_scale import parse_override, ui_scale, ui_scale_for_screen


class UiScaleTests(unittest.TestCase):
    def test_examples(self):
        cases = {(3440, 1440): 1.0, (2560, 1440): 1.0, (1920, 1080): 0.75, (1536, 864): 0.6,
                 (1366, 768): 0.533, (1280, 720): 0.5, (3840, 2160): 1.5}
        for size, want in cases.items():
            self.assertEqual(ui_scale(*size), want, size)

    def test_clamps(self):
        self.assertEqual(ui_scale(800, 600), 0.5)
        self.assertEqual(ui_scale(10000, 5000), 2.0)

    def test_narrow_width_limits(self):
        self.assertEqual(ui_scale(1920, 1440), 0.75)

    def test_invalid_input(self):
        self.assertEqual(ui_scale(0, 0), 1.0)
        self.assertEqual(ui_scale(None, 10), 1.0)

    def test_override_parsing(self):
        self.assertEqual(parse_override('1366x768'), (1366, 768))
        self.assertEqual(parse_override(' 1280 X 720 '), (1280, 720))
        for bad in ('', 'abc', '1366', '0x0', None):
            self.assertIsNone(parse_override(bad))

    def test_override_applied(self):
        self.assertEqual(ui_scale_for_screen(3440, 1440, {'WINLESTIA_UI_SCREEN': '1366x768'}), 0.533)
        self.assertEqual(ui_scale_for_screen(3440, 1440, {'WINLESTIA_UI_SCREEN': 'zz'}), 1.0)
        self.assertEqual(ui_scale_for_screen(3440, 1440, {}), 1.0)


if __name__ == '__main__':
    unittest.main()
