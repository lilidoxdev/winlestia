# Capture dans un vrai moteur QML hors écran : export (régression QRectF / QJSValue), chargement sans avertissement, scénario souris et
# clavier.
import time
import unittest

import capture_harness as h
from PySide6.QtCore import QCoreApplication, QEvent, QMetaObject, QPoint, QPointF, QRectF, Qt, QUrl
from PySide6.QtGui import QGuiApplication
from PySide6.QtQml import QQmlComponent
from PySide6.QtQuick import QQuickItem, QQuickWindow
from PySide6.QtTest import QTest

APP = h.app()
BIG = (1280, 720)


def pump(until=None, seconds=3.0):
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        APP.processEvents()
        QCoreApplication.sendPostedEvents(None, QEvent.DeferredDelete)
        if until and until():
            return True
        time.sleep(0.005)
    return until() is True if until else True


def build(bridge, source):
    engine = h.make_engine(bridge)
    comp = QQmlComponent(engine)
    comp.setData(source.encode('utf-8'), QUrl.fromLocalFile(str(h.ROOT / 'qml' / 'x.qml')))
    obj = comp.create()
    assert obj is not None, [e.toString() for e in comp.errors()]
    engine.keep = comp  # le composant doit survivre à l'objet créé
    return engine, obj


def clipboard_size():
    image = QGuiApplication.clipboard().image()
    return (image.width(), image.height())


class ExportRegressionTests(unittest.TestCase):
    """Le bogue d'origine : la zone arrivait du QML sous une forme que l'export ne savait pas lire."""

    def run_export(self, region_js):
        bridge = h.StubBridge()
        h.open_capture(bridge)
        QGuiApplication.clipboard().clear()
        engine, root = build(bridge, 'import QtQuick\nItem { function go() { Bridge.capture.export("copy", %s, '
                                     '[{tool: "pen", color: "#ff0000", '
                                     'width: 4, points: [{x: 20, y: 20}, {x: 60, y: 50}]}]) } }' % region_js)
        with h.Messages() as messages:
            QMetaObject.invokeMethod(root, 'go')
            self.assertTrue(pump(lambda: clipboard_size() != (0, 0)), messages.lines)
        self.assertEqual(clipboard_size(), (100, 80))
        self.assertEqual(bridge.capture.errorText, '')
        pump(lambda: not bridge.capture.visible)
        self.assertFalse(bridge.capture.visible)
        del root, engine

    def test_qrectf_from_qt_rect(self):
        self.run_export('Qt.rect(10, 10, 100, 80)')

    def test_qjsvalue_object(self):
        self.run_export('({x: 10, y: 10, width: 100, height: 80})')

    def test_qjsvalue_with_fractions(self):
        self.run_export('({x: 10.4, y: 10.6, width: 99.7, height: 80.2})')

    def test_invalid_region_stays_open_with_message(self):
        bridge = h.StubBridge()
        h.open_capture(bridge)
        engine, root = build(bridge, 'import QtQuick\nItem { function go() { Bridge.capture.export("copy", "n importe quoi", []) } }')
        with h.Messages() as messages:
            QMetaObject.invokeMethod(root, 'go')
        self.assertTrue(bridge.capture.visible)
        self.assertNotEqual(bridge.capture.errorText, '')
        self.assertTrue(any('capture:' in m for m in messages.lines), 'l\'échec doit être journalisé')
        bridge.capture.dismissError()
        self.assertEqual(bridge.capture.errorText, '')
        bridge.capture.cancel(False)
        del root, engine


def overlay_window():
    return next((w for w in APP.allWindows() if w.objectName() == 'captureWindow' and w.isVisible()), None)


def canvas_of(window):
    return window.findChild(QQuickItem, 'captureCanvas')


def load_shell(bridge):
    engine = h.make_engine(bridge)
    comp = QQmlComponent(engine, QUrl.fromLocalFile(str(h.ROOT / 'qml' / 'CaptureWindow.qml')))
    obj = comp.create()
    assert obj is not None, [e.toString() for e in comp.errors()]
    engine.keep = comp  # le composant doit survivre à l'objet créé
    return engine, obj


class OverlayLoadTests(unittest.TestCase):
    def test_idle_creates_nothing_then_frees(self):
        bridge = h.StubBridge()
        with h.Messages() as messages:
            engine, shell = load_shell(bridge)
            pump(seconds=0.2)
            self.assertIsNone(overlay_window(), 'rien ne doit être affiché au repos')
            hidden = next(w for w in APP.allWindows() if w.objectName() == 'captureWindow')
            self.assertIsNone(canvas_of(hidden), 'aucun éditeur ne doit exister au repos')
            h.open_capture(bridge, size=BIG)
            self.assertTrue(pump(lambda: overlay_window() is not None))
            window = overlay_window()
            self.assertEqual((window.width(), window.height()), BIG)
            self.assertEqual(canvas_of(window).phase, 'select')
            bridge.capture.cancel(False)
            self.assertTrue(pump(lambda: overlay_window() is None), 'la fenêtre doit se cacher à la fermeture')
            self.assertTrue(pump(lambda: canvas_of(hidden) is None), 'le contenu doit être libéré à la fermeture')
        self.assertEqual(messages.problems(), [])
        del shell, engine


class InteractionTests(unittest.TestCase):
    """Souris et clavier réels sur la fenêtre hors écran : zone -> rectangle -> déplacement -> texte -> annuler -> copier."""

    def drag(self, window, a, b, steps=6):
        QTest.mousePress(window, Qt.LeftButton, Qt.NoModifier, QPoint(*a))
        for i in range(1, steps + 1):
            QTest.mouseMove(window, QPoint(round(a[0] + (b[0] - a[0]) * i / steps), round(a[1] + (b[1] - a[1]) * i / steps)))
            APP.processEvents()
        QTest.mouseRelease(window, Qt.LeftButton, Qt.NoModifier, QPoint(*b))
        APP.processEvents()

    def test_full_scenario(self):
        bridge = h.StubBridge()
        QGuiApplication.clipboard().clear()
        with h.Messages() as messages:
            engine, shell = load_shell(bridge)
            ed = h.open_capture(bridge, size=BIG)
            self.assertTrue(pump(lambda: overlay_window() is not None))
            window = overlay_window()
            window.requestActivate()
            pump(seconds=0.3)
            canvas = canvas_of(window)

            self.drag(window, (100, 80), (500, 380))
            self.assertEqual(canvas.phase, 'edit')
            self.assertEqual(tuple(round(v) for v in ed.crop), (100, 80, 400, 300))

            QTest.keyClick(window, Qt.Key_R)
            self.assertEqual(canvas.tool, 'rectangle')
            self.drag(window, (150, 150), (300, 250))
            self.assertEqual([o['type'] for o in ed.doc.objects], ['rectangle'])
            before = dict(ed.doc.objects[0]['geometry'])

            QTest.keyClick(window, Qt.Key_V)
            self.drag(window, (150, 200), (180, 200))
            moved = ed.doc.objects[0]['geometry']
            self.assertAlmostEqual(moved['x'] - before['x'], 30, delta=1.5)

            QTest.keyClick(window, Qt.Key_T)
            QTest.mouseClick(window, Qt.LeftButton, Qt.NoModifier, QPoint(350, 300))
            APP.processEvents()
            self.assertTrue(canvas.editing)
            [QTest.keyClick(window, ch) for ch in 'Hi']
            QTest.keyClick(window, Qt.Key_Return, Qt.ControlModifier)
            self.assertFalse(canvas.editing)
            self.assertEqual([o['type'] for o in ed.doc.objects], ['rectangle', 'text'])
            self.assertEqual(ed.doc.objects[1]['text'], 'Hi')

            QTest.keyClick(window, Qt.Key_Z, Qt.ControlModifier)
            self.assertEqual([o['type'] for o in ed.doc.objects], ['rectangle'])
            self.assertTrue(canvas.canRedo)
            QTest.keyClick(window, Qt.Key_Y, Qt.ControlModifier)
            self.assertEqual(len(ed.doc.objects), 2)
            QTest.keyClick(window, Qt.Key_Z, Qt.ControlModifier)

            QTest.keyClick(window, Qt.Key_C, Qt.ControlModifier)
            self.assertTrue(pump(lambda: clipboard_size() != (0, 0)), messages.lines)
            self.assertEqual(clipboard_size(), (400, 300))
            self.assertTrue(pump(lambda: not bridge.capture.visible), 'la fenêtre se ferme après le toast')
            self.assertTrue(pump(lambda: overlay_window() is None))
        self.assertEqual(messages.problems(), [])
        self.assertTrue(bridge.capture.canResume)
        del shell, engine

    def test_escape_goes_back_one_level_per_press(self):
        bridge = h.StubBridge()
        engine, shell = load_shell(bridge)
        ed = h.open_capture(bridge, size=BIG)
        pump(lambda: overlay_window() is not None)
        window = overlay_window()
        window.requestActivate()
        pump(seconds=0.3)
        canvas = canvas_of(window)
        ed.enter_edit((100, 80, 400, 300))
        QTest.keyClick(window, Qt.Key_R)
        self.drag(window, (150, 150), (300, 250))
        QTest.keyClick(window, Qt.Key_Escape)
        self.assertIsNone(ed.doc.selected)
        QTest.keyClick(window, Qt.Key_Escape)
        self.assertEqual(canvas.phase, 'select')
        QTest.keyClick(window, Qt.Key_Escape)
        self.assertTrue(pump(lambda: not bridge.capture.visible))
        del shell, engine


if __name__ == '__main__':
    unittest.main()
