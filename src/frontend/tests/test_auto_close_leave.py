# Fermeture du panneau déployé à la sortie du pointeur : préférence, entrée préalable et retenues.
import sys, unittest
from unittest import mock
from pathlib import Path
from types import SimpleNamespace

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import bridge_pointer
from bridge_pointer import PointerMixin
from PySide6.QtCore import Qt


def host(settings=None, seen=True, hold=False, drag=False):
    h = PointerMixin()
    h._state = {'settings': settings if settings is not None else {}}
    h.top_seen = seen
    h._file_drag_down = drag
    h.top = SimpleNamespace(property=lambda name: hold if name == 'holdOpen' else None)
    return h


class AutoCloseLeaveTests(unittest.TestCase):
    def armed(self, buttons=Qt.NoButton, **kw):
        with mock.patch.object(bridge_pointer.QApplication, 'mouseButtons', return_value=buttons):
            return host(**kw).top_auto_close_armed()

    def test_default_on_once_pointer_entered(self):
        self.assertTrue(self.armed())

    def test_preference_off(self):
        self.assertFalse(self.armed(settings={'autoCloseOnLeave': False}))

    def test_never_entered(self):
        self.assertFalse(self.armed(seen=False))

    def test_holds(self):
        self.assertFalse(self.armed(hold=True))
        self.assertFalse(self.armed(drag=True))
        self.assertFalse(self.armed(buttons=Qt.LeftButton))


if __name__ == '__main__':
    unittest.main()
