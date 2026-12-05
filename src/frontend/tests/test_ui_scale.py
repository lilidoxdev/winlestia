# Échelle d'interface : références, bornes et surcharge WINLESTIA_UI_SCREEN.
import re, sys, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from ui_scale import clamp_multiplier, final_scale, parse_override, ui_scale, ui_scale_for_screen

FRONTEND = Path(__file__).resolve().parents[1]


class UiScaleTests(unittest.TestCase):
    def test_examples(self):
        cases = {(3440, 1440): 1.0, (2560, 1440): 1.0, (1920, 1080): 0.866, (1536, 864): 0.775,
                 (1366, 768): 0.73, (1280, 720): 0.707, (3840, 2160): 1.5, (1080, 1920): 0.65}
        for size, want in cases.items():
            self.assertEqual(ui_scale(*size), want, size)

    def test_clamps(self):
        self.assertEqual(ui_scale(800, 600), 0.6)
        self.assertEqual(ui_scale(10000, 5000), 2.0)

    def test_narrow_width_limits(self):
        self.assertEqual(ui_scale(1920, 1440), 0.866)

    def test_monotonic_with_windows_dpi(self):
        # Résolution physique fixe : le logique vaut physique/dpr ; s*dpr (taille physique) ne diminue jamais quand le DPI monte.
        for width, height in ((1920, 1080), (1366, 768), (2560, 1440), (1280, 720), (3840, 2160)):
            if min(width / 2560, height / 1440) >= 1:
                continue
            last = 0
            for dpr in (1, 1.25, 1.5, 2):
                value = ui_scale(width / dpr, height / dpr) * dpr
                self.assertGreaterEqual(round(value, 2), round(last, 2), (width, height, dpr))
                last = value

    def test_multiplier_clamps(self):
        self.assertEqual(clamp_multiplier(10), 80)
        self.assertEqual(clamp_multiplier(900), 150)
        self.assertEqual(clamp_multiplier(112.4), 112)
        self.assertEqual(clamp_multiplier('x'), 100)
        self.assertEqual(clamp_multiplier(None), 100)
        self.assertEqual(final_scale(1.0, 100), 1.0)
        self.assertEqual(final_scale(0.866, 120), 1.039)
        self.assertEqual(final_scale(0.6, 80), 0.5)
        self.assertEqual(final_scale(2.0, 150), 2.5)

    def test_font_floors_keep_hierarchy(self):
        text = (FRONTEND / 'qml/qs/config/AppearanceConfig.qml').read_text(encoding='utf-8')
        found = re.findall(r'property int (\w+): Math\.max\((\d+), Math\.round\((\d+) \* scale\)\)', text)
        names = [name for name, _floor, _base in found]
        self.assertEqual(names, ['small', 'smaller', 'normal', 'larger', 'large', 'title', 'extraLarge'])
        floors = [int(floor) for _n, floor, _b in found]
        self.assertEqual(floors, sorted(set(floors)))
        for _n, floor, base in found:
            self.assertLessEqual(int(floor), int(base))

    def test_screen_added_hook(self):
        bridge = (FRONTEND / 'bridge.py').read_text(encoding='utf-8')
        theme = (FRONTEND / 'bridge_theme.py').read_text(encoding='utf-8')
        self.assertIn('screenAdded.connect(self.screen_list_changed)', bridge)
        self.assertIn('logicalDotsPerInchChanged.connect', bridge)
        self.assertIn('self.watch_display(display)', theme)
        self.assertIn('if display in self._watched_screens', bridge)

    def test_invalid_input(self):
        self.assertEqual(ui_scale(0, 0), 1.0)
        self.assertEqual(ui_scale(None, 10), 1.0)

    def test_override_parsing(self):
        self.assertEqual(parse_override('1366x768'), (1366, 768))
        self.assertEqual(parse_override(' 1280 X 720 '), (1280, 720))
        for bad in ('', 'abc', '1366', '0x0', None):
            self.assertIsNone(parse_override(bad))

    def test_override_applied(self):
        self.assertEqual(ui_scale_for_screen(3440, 1440, {'WINLESTIA_UI_SCREEN': '1366x768'}), 0.73)
        self.assertEqual(ui_scale_for_screen(3440, 1440, {'WINLESTIA_UI_SCREEN': 'zz'}), 1.0)
        self.assertEqual(ui_scale_for_screen(3440, 1440, {}), 1.0)


if __name__ == '__main__':
    unittest.main()
