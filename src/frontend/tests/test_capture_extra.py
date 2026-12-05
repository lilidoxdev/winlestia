# Compléments : rangée de style, pipette, reprise, fuite mémoire, saisie réelle (AltGr), pixellisation sans bande, presse-papiers injecté.
import gc
import time
import unittest
import weakref

import capture_harness as h
from PySide6.QtCore import QPoint, Qt
from PySide6.QtGui import QColor, QImage
from PySide6.QtTest import QTest
from test_capture_qml import BIG, canvas_of, load_shell, overlay_window, pump

import capture_clipboard
import capture_document
import capture_native
import capture_render as render

APP = h.app()


def opened(bridge, crop=(100, 80, 400, 300)):
    engine, shell = load_shell(bridge)
    ed = h.open_capture(bridge, size=BIG)
    assert pump(lambda: overlay_window() is not None)
    window = overlay_window()
    window.requestActivate()
    pump(seconds=0.2)
    ed.enter_edit(crop)
    APP.processEvents()
    return engine, shell, ed, window, canvas_of(window)


class StyleAndTextTests(unittest.TestCase):
    def test_style_row_and_pick(self):
        bridge = h.StubBridge()
        with h.Messages():
            engine, shell, ed, window, canvas = opened(bridge)
            canvas.setInk('#112233')
            canvas.setTextBg(True)
            canvas.setTextSize(30)
            canvas.setFill(True)
            canvas.setWidthLevel(2)
            self.assertEqual((ed.style['color'], ed.style['bg'], ed.style['size'], bool(ed.style['fill'])), ('#112233', True, 30, True))
            self.assertEqual(canvas.ink, '#112233')
            canvas.startPick()
            self.assertTrue(canvas.picking)
            ed.escape()
            self.assertFalse(canvas.picking)
            bridge.capture.cancel(False)
            pump(lambda: overlay_window() is None)

    def test_text_typed_in_real_textedit_with_altgr(self):
        bridge = h.StubBridge()
        with h.Messages():
            engine, shell, ed, window, canvas = opened(bridge)
            QTest.keyClick(window, Qt.Key_T)
            QTest.mouseClick(window, Qt.LeftButton, Qt.NoModifier, QPoint(300, 200))
            APP.processEvents()
            self.assertTrue(canvas.editing)
            QTest.keyClick(window, '@', Qt.ControlModifier | Qt.AltModifier)
            for ch in 'ab':
                QTest.keyClick(window, ch)
            APP.processEvents()
            self.assertEqual(ed.doc.get(ed.editing)['text'], '@ab')
            QTest.keyClick(window, Qt.Key_Escape)
            self.assertFalse(canvas.editing)
            self.assertEqual(ed.doc.objects[-1]['text'], '@ab')
            bridge.capture.cancel(False)
            pump(lambda: overlay_window() is None)


class LifecycleTests(unittest.TestCase):
    def test_editor_is_freed_after_cancel(self):
        bridge = h.StubBridge()
        with h.Messages():
            engine, shell = load_shell(bridge)
            ed = h.open_capture(bridge, size=BIG)
            ref = weakref.ref(ed)
            del ed
            gc.collect()
            bridge.capture.cancel(False)
            pump(lambda: overlay_window() is None)
            for _ in range(5):
                pump(seconds=0.05)
                gc.collect()
            self.assertIsNone(ref())

    def test_resume_expires_and_region_repeats(self):
        bridge = h.StubBridge()
        saved = capture_native.RESUME_S
        capture_native.RESUME_S = 0.15
        try:
            with h.Messages():
                engine, shell = load_shell(bridge)
                ed = h.open_capture(bridge, size=BIG)
                ed.enter_edit((100, 80, 400, 300))
                ctl = bridge.capture
                ctl.cancel(True)
                self.assertTrue(ctl.canResume)
                self.assertEqual(ctl._last_region[0], (100, 80, 400, 300))
                self.assertTrue(pump(lambda: ctl._last is None, seconds=2))
                self.assertFalse(ctl.canResume)
                self.assertIsNone(ctl._last)
        finally:
            capture_native.RESUME_S = saved


class RenderAndClipboardTests(unittest.TestCase):
    def test_pixelate_has_no_unmasked_border(self):
        image = QImage(200, 120, QImage.Format_RGB32)
        for y in range(120):
            for x in range(200):
                image.setPixelColor(x, y, QColor((x * 37 + y * 11) % 256, (x * 13 + y * 29) % 256, (x * 7 + y * 53) % 256))
        doc = capture_document.Document()
        doc.add('pixelate', {'x': 20.4, 'y': 20.6, 'w': 100.3, 'h': 50.2}, {'level': 2})
        out = render.render_content(image, doc, (10, 10, 150, 90), (200, 120))
        ring = [(x, y) for x in range(20, 121) for y in range(20, 71) if x in (20, 120) or y in (20, 70)]
        border = [p for p in ring if out.pixelColor(p[0] - 10, p[1] - 10) == image.pixelColor(*p)]
        self.assertLess(len(border), 6, border[:6])

    def test_clipboard_with_injected_api(self):
        class Clip:
            def __init__(self):
                self.img = QImage()

            def setImage(self, image):
                self.img = image

            def image(self):
                return self.img

        class Api:
            def __init__(self, work):
                self.n, self.work, self.wrote = 0, work, False

            def sequence(self):
                self.n += self.work
                return self.n

            def has_image(self):
                return True

            def write_dib(self, image):
                self.wrote = True
                return True

        image = QImage(10, 10, QImage.Format_RGB32)
        ok = Api(1)
        self.assertTrue(capture_clipboard.try_copy(Clip(), image, ok))
        self.assertFalse(ok.wrote)
        fallback = Api(0)  # numéro de séquence figé : Qt n'a rien écrit, repli Win32 direct
        self.assertTrue(capture_clipboard.try_copy(Clip(), image, fallback))
        self.assertTrue(fallback.wrote)
        self.assertTrue(capture_clipboard.try_copy(Clip(), image))  # sans api : relecture par taille


if __name__ == '__main__':
    unittest.main()
