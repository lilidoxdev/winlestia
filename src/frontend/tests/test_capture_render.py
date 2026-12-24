# Rendu de la capture à dpr 1 / 1.25 / 1.5 / 2 : pixels attendus, pixellisation destructive, cadre, presse-papiers hors écran.
import unittest

import capture_harness as h
from PySide6.QtGui import QGuiApplication, QImage

import capture_clipboard as clip
import capture_document as cd
import capture_frame as frame
import capture_render as render

APP = h.app()
SCALES = (1.0, 1.25, 1.5, 2.0)
RED = (255, 0, 0)


def px(scale, x, y):
    return round(x * scale), round(y * scale)


def make(scale, crop=(0.0, 0.0, 400.0, 240.0)):
    doc = cd.Document()
    doc.crop = crop
    return doc, h.screen_image(scale)


def render_doc(doc, image, crop=None):
    return render.render_content(image, doc, crop or doc.crop, h.SCREEN)


class RenderPixelTests(unittest.TestCase):
    def each(self):
        for scale in SCALES:
            with self.subTest(dpr=scale):
                yield scale

    def test_output_size_is_physical(self):
        for scale in self.each():
            doc, image = make(scale, (100.0, 50.0, 200.0, 100.0))
            out = render_doc(doc, image)
            self.assertEqual((out.width(), out.height()), (round(200 * scale), round(100 * scale)))
            self.assertEqual(out.devicePixelRatio(), 1)

    def test_crop_pixels_match_source(self):
        for scale in self.each():
            doc, image = make(scale, (100.0, 50.0, 200.0, 100.0))
            out = render_doc(doc, image)
            x, y = px(scale, 100, 50)
            self.assertEqual(h.channels(out, 0, 0), h.channels(image, x, y))
            self.assertEqual(h.channels(out, 10, 10), h.channels(image, x + 10, y + 10))

    def test_rectangle_outline_and_hollow_center(self):
        for scale in self.each():
            doc, image = make(scale)
            doc.add('rectangle', {'x': 50.0, 'y': 40.0, 'w': 100.0, 'h': 60.0}, {'color': '#ff0000', 'width': 4})
            out = render_doc(doc, image)
            self.assertTrue(h.near(h.channels(out, *px(scale, 50, 70)), RED, 30))
            self.assertEqual(h.channels(out, *px(scale, 100, 70)), h.channels(image, *px(scale, 100, 70)))

    def test_ellipse_filled_center(self):
        for scale in self.each():
            doc, image = make(scale)
            doc.add('ellipse', {'x': 150.0, 'y': 60.0, 'w': 100.0, 'h': 80.0}, {'color': '#ff0000', 'width': 4, 'fill': True})
            out = render_doc(doc, image)
            center = h.channels(out, *px(scale, 200, 100))
            self.assertGreater(center[0], center[1] + 40)
            self.assertNotEqual(center, h.channels(image, *px(scale, 200, 100)))
            corner = px(scale, 152, 62)
            self.assertEqual(h.channels(out, *corner), h.channels(image, *corner))

    def test_arrow_shaft_and_head(self):
        for scale in self.each():
            doc, image = make(scale)
            doc.add('arrow', {'x1': 20.0, 'y1': 20.0, 'x2': 180.0, 'y2': 20.0}, {'color': '#ff0000', 'width': 4})
            out = render_doc(doc, image)
            self.assertTrue(h.near(h.channels(out, *px(scale, 100, 20)), RED, 30))
            self.assertTrue(h.near(h.channels(out, *px(scale, 172, 20)), RED, 30))
            self.assertEqual(h.channels(out, *px(scale, 100, 40)), h.channels(image, *px(scale, 100, 40)))

    def test_text_paints_ink(self):
        for scale in self.each():
            doc, image = make(scale)
            w, hh = render.measure_text('HELLO', 28)
            doc.add('text', {'x': 20.0, 'y': 20.0, 'w': w, 'h': hh}, {'color': '#ff0000', 'size': 28}, 'HELLO')
            out = render_doc(doc, image)
            changed = sum(1 for dx in range(round(w * scale)) for dy in range(0, round(hh * scale), 2)
                          if h.channels(out, *px(scale, 20, 20), ) is not None and
                          h.channels(out, round(20 * scale) + dx, round(20 * scale) + dy) != h.channels(image, round(20 * scale) + dx,
                              round(20 * scale) + dy))
            self.assertGreater(changed, 40)

    def test_pixelate_is_destructive(self):
        for scale in self.each():
            doc, image = make(scale)
            doc.add('pixelate', {'x': 40.0, 'y': 20.0, 'w': 200.0, 'h': 60.0}, {'level': 2})
            out = render_doc(doc, image)
            y = round(40 * scale)
            x0, x1 = round(40 * scale), round(240 * scale)
            before = {h.channels(image, x, y) for x in range(x0, x1)}
            after = {h.channels(out, x, y) for x in range(x0, x1)}
            self.assertLess(len(after), len(before) / 3)
            self.assertEqual(h.channels(out, *px(scale, 300, 40)), h.channels(image, *px(scale, 300, 40)))

    def test_spotlight_dims_outside(self):
        for scale in self.each():
            doc, image = make(scale)
            doc.add('spotlight', {'x': 100.0, 'y': 60.0, 'w': 100.0, 'h': 80.0}, {})
            out = render_doc(doc, image)
            inside, outside = px(scale, 150, 100), px(scale, 330, 30)
            self.assertEqual(h.channels(out, *inside), h.channels(image, *inside))
            self.assertLess(sum(h.channels(out, *outside)), sum(h.channels(image, *outside)) - 30)

    def test_frame_grows_and_keeps_content(self):
        for scale in self.each():
            doc, image = make(scale, (100.0, 50.0, 200.0, 100.0))
            content = render_doc(doc, image)
            framed = frame.compose_frame(content, ['#ff0000', '#0000ff'], scale)
            margin = round(frame.frame_metrics(200, 100)[0] * scale)
            self.assertEqual((framed.width(), framed.height()), (content.width() + 2 * margin, content.height() + 2 * margin))
            cx, cy = margin + content.width() // 2, margin + content.height() // 2
            self.assertEqual(h.channels(framed, cx, cy), h.channels(content, content.width() // 2, content.height() // 2))
            self.assertNotEqual(h.channels(framed, 1, 1), h.channels(content, 0, 0))

    def test_frame_preview_leaves_the_image_visible(self):
        from PySide6.QtGui import QPainter

        image = h.screen_image(1.0)
        shown, crop = image.copy(), (100.0, 80.0, 200.0, 100.0)
        painter = QPainter(shown)
        frame.paint_ring(painter, crop, ['#ff0000', '#0000ff'])
        painter.end()
        for x, y in ((200, 130), (120, 100), (285, 165), (200, 82)):
            self.assertEqual(h.channels(shown, x, y), h.channels(image, x, y))
        for x, y in ((80, 130), (200, 60), (101, 81)):
            self.assertNotEqual(h.channels(shown, x, y), h.channels(image, x, y))

    def test_negative_origin_screen_has_local_coordinates(self):
        # Les coordonnées de l'éditeur sont locales à l'écran : un écran dont l'origine est négative ne change rien au rendu.
        from capture_editor import CaptureEditor

        ed = CaptureEditor(h.screen_image(1.5), h.SCREEN)
        ed.enter_edit((10, 10, 100, 80))
        self.assertEqual(ed.scale, (1.5, 1.5))
        self.assertEqual(ed.crop, (10, 10, 100, 80))


class ClipboardTests(unittest.TestCase):
    def test_copy_verifies_size(self):
        image = h.screen_image(1.5)
        result = []
        clip.copy_with_retry(QGuiApplication.clipboard(), image, result.append)
        self.assertEqual(result, [True])
        self.assertEqual(QGuiApplication.clipboard().image().size(), image.size())

    def test_retry_then_success(self):
        calls = {'n': 0}

        class Flaky:
            def setImage(self, image):
                calls['n'] += 1
                self.last = image

            def image(self):
                return self.last if calls['n'] >= 3 else QImage()

        result = []
        clip.copy_with_retry(Flaky(), h.screen_image(), result.append, attempts=5, delay_ms=5)
        deadline = __import__('time').monotonic() + 3
        while not result and __import__('time').monotonic() < deadline:
            APP.processEvents()
        self.assertEqual(result, [True])
        self.assertEqual(calls['n'], 3)

    def test_gives_up_after_attempts(self):
        class Broken:
            def setImage(self, image):
                pass

            def image(self):
                return QImage()

        result = []
        clip.copy_with_retry(Broken(), h.screen_image(), result.append, attempts=3, delay_ms=5)
        deadline = __import__('time').monotonic() + 3
        while not result and __import__('time').monotonic() < deadline:
            APP.processEvents()
        self.assertEqual(result, [False])


if __name__ == '__main__':
    unittest.main()
