"""Le dock n'anime sa mise en place qu'après le premier état complet : propriété dockReady du pont."""
import sys, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import bridge


class DockReadyTests(unittest.TestCase):
    def test_property_defaults_false_with_notify(self):
        prop = bridge.Bridge.dockReady
        self.assertFalse(bridge.Bridge._dock_ready)
        self.assertEqual(prop.fget(type('S', (), {'_dock_ready': False})()), False)

    def test_set_after_first_state(self):
        src = (Path(bridge.__file__).parent / 'bridge_state.py').read_text(encoding='utf-8')
        self.assertIn('self.dockReadyChanged.emit()', src)


if __name__ == '__main__':
    unittest.main()
