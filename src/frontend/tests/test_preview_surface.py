# Aperçu en direct des réglages de taille : maintien du dock / des rails pendant le geste, relâché ensuite, visite guidée respectée.
import sys, unittest
from pathlib import Path
from types import SimpleNamespace

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from bridge_tutorial import TutorialMixin


class Signal:
    def __init__(self):
        self.sent = []

    def emit(self, *args):
        self.sent.append(args)


class Host(TutorialMixin):
    def __init__(self):
        self.tutorial_wait = False
        self.tutorial_on = False
        self.tutorial_hold = set()
        self.preview_hold = set()
        self.shellEvent = Signal()
        self.args = SimpleNamespace(preview=False)


class PreviewSurfaceTests(unittest.TestCase):
    def test_hold_then_release(self):
        h = Host()
        h.previewSurface('bookmarks', True)
        h.previewSurface('bookmarks', True)  # idempotent
        self.assertEqual(h.shellEvent.sent, [('bookmarksPeek',)])
        self.assertIn('bookmarks', h.tutorial_hold)
        h.previewSurface('bookmarks', False)
        self.assertEqual(h.shellEvent.sent[-1], ('bookmarksHide',))
        self.assertFalse(h.tutorial_hold)

    def test_unknown_surface_ignored(self):
        h = Host()
        h.previewSurface('panel', True)
        h.previewSurface('nope', True)
        self.assertFalse(h.tutorial_hold)
        self.assertEqual(h.shellEvent.sent, [])

    def test_tutorial_keeps_surface(self):
        h = Host()
        h.tutorial_on = True
        h.previewSurface('dock', True)
        h.previewSurface('dock', False)
        self.assertIn('dock', h.tutorial_hold)


if __name__ == '__main__':
    unittest.main()
