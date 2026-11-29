# Passe de rendu à blanc : le sondeur du pointeur traite la fenêtre haute comme masquée tant que warmRunning est vrai.
import sys, unittest
from pathlib import Path
from types import SimpleNamespace

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from bridge_pointer import PointerMixin


class Host(PointerMixin):
    def __init__(self, visible, warm):
        self.top = SimpleNamespace(isVisible=lambda: visible)
        self._warm_running = warm


class WarmPointerTests(unittest.TestCase):
    def test_visible_counts_normally(self):
        self.assertTrue(Host(True, False).top_shown())

    def test_hidden_while_warm(self):
        self.assertFalse(Host(True, True).top_shown())

    def test_no_top(self):
        h = Host(True, False)
        h.top = None
        self.assertFalse(h.top_shown())


if __name__ == '__main__':
    unittest.main()
