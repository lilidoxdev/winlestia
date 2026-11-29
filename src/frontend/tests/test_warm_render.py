# Drapeau d'échappement de la passe de rendu à blanc : WINLESTIA_NO_WARMRENDER=1 la coupe, tout le reste la laisse active.
import sys, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import warm_render


class WarmRenderFlag(unittest.TestCase):
    def test_default_enabled(self):
        self.assertTrue(warm_render.is_enabled({}))

    def test_disabled_by_one(self):
        self.assertFalse(warm_render.is_enabled({'WINLESTIA_NO_WARMRENDER': '1'}))

    def test_other_values_keep_enabled(self):
        self.assertTrue(warm_render.is_enabled({'WINLESTIA_NO_WARMRENDER': '0'}))


if __name__ == '__main__':
    unittest.main()
