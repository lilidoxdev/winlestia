# Python 3.12 / Windows. Profilage au repos opt-in : rien une fois désactivé, témoins positifs hors écran une fois activé.
import os, sys, time, unittest
from pathlib import Path

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import idle_profile as ip
import shiboken6
from PySide6.QtCore import QEventLoop, QObject, QTimer, QUrl
from PySide6.QtQml import QQmlApplicationEngine
from PySide6.QtWidgets import QApplication

QML = b'''import QtQuick
import QtQuick.Window
Window {
    width: 120; height: 80; visible: true; title: "TitrePrive"
    property alias spin: spinning.running
    Rectangle {
        width: 10; height: 10
        NumberAnimation on rotation { id: spinning; from: 0; to: 360; duration: 200; loops: Animation.Infinite }
    }
}
'''


class TemoinIdle(QObject):
    pass


class Spy:
    """Application réelle dont les poses et retraits de filtres sont comptés."""

    def __init__(self, app):
        self.app, self.installed, self.removed = app, [], []

    def __getattr__(self, name):
        real = getattr(self.app, name)

        def call(target):
            (self.installed if name.startswith('install') else self.removed).append(target.__class__.__name__)
            real(target)

        return call


class IdleProfileTests(unittest.TestCase):
    def setUp(self):
        self.app = QApplication.instance() or QApplication([])
        self._enabled = ip.ENABLED
        ip._current = None

    def tearDown(self):
        ip.ENABLED = self._enabled
        ip._current = None

    def wait(self, ms):
        loop = QEventLoop()
        QTimer.singleShot(ms, loop.quit)
        loop.exec()

    def test_disabled_installs_nothing(self):
        ip.ENABLED = False

        class Untouchable:
            def __getattr__(self, name):
                raise AssertionError('aucun acces attendu : ' + name)

        self.assertIsNone(ip.install(Untouchable(), Untouchable(), Untouchable()))
        self.assertIsNone(ip._current)

    def test_reports_witnesses_then_removes_hooks(self):
        ip.ENABLED = True
        lines, spy = [], Spy(self.app)
        engine = QQmlApplicationEngine()
        engine.loadData(QML, QUrl.fromLocalFile(str(Path(__file__).with_name('TemoinIdle.qml'))))
        window = engine.rootObjects()[0]
        owner = TemoinIdle()
        timer = QTimer(owner)
        timer.start(50)
        try:
            ip.install(spy, engine, delays=(100, 700), duration=250, emit=lines.append)
            self.wait(550)
            first = list(lines)
            self.assertTrue(shiboken6.isValid(window), 'enveloppe de la fenetre invalidee par le parcours')
            window.setProperty('spin', False)
            timer.stop()
            self.wait(700)
        finally:
            timer.stop()
            window.close()
            engine.deleteLater()
        second = lines[len(first):]
        self.assertTrue(any(l.startswith('idle s1 anim ') and 'TemoinIdle.qml' in l for l in first), first)
        self.assertTrue(any('QTimer 50ms' in l and 'TemoinIdle' in l for l in first), first)
        self.assertTrue(any(l.startswith('idle s2 cpu ') for l in second), second)
        self.assertFalse(any('anim ' in l and 'TemoinIdle.qml' in l for l in second), second)
        self.assertFalse(any('QTimer 50ms' in l and 'TemoinIdle' in l for l in second), second)
        self.assertFalse(any('erreur' in l or 'TitrePrive' in l for l in lines), lines)
        self.assertLessEqual(len(first), ip.MAX_LINES)
        self.assertEqual(len(spy.installed), 4)
        self.assertEqual(sorted(spy.installed), sorted(spy.removed))
        self.assertIsNone(ip._current)
        if os.environ.get('IDLE_SHOW'):
            print('\n'.join(first))

    def test_exception_is_logged_and_hooks_removed(self):
        ip.ENABLED = True
        lines = []

        class Broken(Spy):
            def __getattr__(self, name):
                if name == 'installNativeEventFilter':
                    raise RuntimeError('TitrePrive')
                return super().__getattr__(name)

        spy = Broken(self.app)
        ip.install(spy, None, delays=(20,), duration=50, emit=lines.append)
        # Le parcours des objets est lent après des centaines de tests : on attend la fin, pas une durée fixe.
        limite = time.monotonic() + 15
        while ip._current is not None and time.monotonic() < limite:
            self.wait(50)
        self.assertTrue(any(l.startswith('idle erreur pose RuntimeError') for l in lines), lines)
        self.assertFalse(any('TitrePrive' in l for l in lines))
        self.assertEqual(spy.installed, spy.removed)
        self.assertIsNone(ip._current)


if __name__ == '__main__':
    unittest.main()
