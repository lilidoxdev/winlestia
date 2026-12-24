# Aides communes aux tests de la capture : application hors écran, écran synthétique, faux Bridge avec un vrai CaptureController.
import os, sys, tempfile
from pathlib import Path

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(Path(__file__).parent))
from PySide6.QtCore import QObject, Property, QUrl, Signal, Slot, qInstallMessageHandler
from PySide6.QtGui import QColor, QGuiApplication, QImage, QLinearGradient, QPainter
from PySide6.QtQml import QQmlEngine
from PySide6.QtQuick import QQuickView

from render_workspaces import PAL  # même palette que les rendus existants

SCREEN = (400, 240)


def app():
    inst = QGuiApplication.instance() or QGuiApplication(sys.argv)
    from PySide6.QtGui import QFontDatabase

    for font in (ROOT / 'assets/fonts').glob('*.ttf'):
        QFontDatabase.addApplicationFont(str(font))
    return inst


def screen_image(scale=1.0, size=SCREEN):
    """Écran synthétique : dégradé horizontal (chaque colonne diffère), bandes et un cadre, en pixels physiques."""
    w, h = round(size[0] * scale), round(size[1] * scale)
    image = QImage(w, h, QImage.Format_RGB32)
    painter = QPainter(image)
    grad = QLinearGradient(0, 0, w, 0)
    grad.setColorAt(0, QColor('#203040'))
    grad.setColorAt(0.5, QColor('#a0b0c0'))
    grad.setColorAt(1, QColor('#304050'))
    painter.fillRect(image.rect(), grad)
    painter.fillRect(0, h // 2, w, max(1, h // 8), QColor('#e0e0e0'))
    painter.end()
    image.setDevicePixelRatio(1)
    return image


def channels(image, x, y):
    c = image.pixelColor(int(x), int(y))
    return c.red(), c.green(), c.blue()


def near(a, b, tol=12):
    return all(abs(p - q) <= tol for p, q in zip(a, b))


class StubBridge(QObject):
    """Ce que CaptureController et le QML lisent du vrai Bridge, avec la palette rouge sombre."""

    changed = Signal()
    noticeChanged = Signal()
    shellEvent = Signal(str)

    def __init__(self, palette='red-dark'):
        super().__init__()
        self._pal = PAL[palette]
        self.modal, self.force_dock, self.top, self.dock, self._screen, self._notice = False, 0, None, None, None, ''
        self.args = None
        self.config_path = Path(tempfile.mkdtemp(prefix='capture-test-'))
        self.log = []
        from capture_native import CaptureController

        self._capture = CaptureController(self)

    dark = Property(bool, lambda s: s._pal['dark'], notify=changed)
    adaptivePalette = Property('QVariantMap', lambda s: s._pal['p'], notify=changed)
    iconRevision = Property(int, lambda s: 0, notify=changed)
    reducedEffects = Property(bool, lambda s: False, notify=changed)
    glassEnabled = Property(bool, lambda s: False, notify=changed)
    glassOpacity = Property(float, lambda s: 1.0, notify=changed)
    glassTintOpacity = Property(float, lambda s: 1.0, notify=changed)
    frameEnabled = Property(bool, lambda s: False, notify=changed)
    frameThickness = Property(int, lambda s: 0, notify=changed)
    themeMode = Property(str, lambda s: 'dark', notify=changed)
    assetRoot = Property(str, lambda s: ROOT.joinpath('assets').as_uri(), notify=changed)
    capture = Property(QObject, lambda s: s._capture, constant=True)

    def closePanel(self):
        self.log.append(('closePanel',))

    def navigate(self, target):
        self.log.append(('navigate', target))

    def action(self, name, payload=None):
        self.log.append(('action', name, payload))

    @Slot(str, 'QVariant', result=str)
    def iconUrl(self, name, rev=0):
        return ''

    @Slot(str, result=str)
    def localUrl(self, path):
        return ''


class Messages:
    """Collecte les messages Qt (avertissements QML compris) pendant un test."""

    def __init__(self):
        self.lines = []

    def __enter__(self):
        self.old = qInstallMessageHandler(lambda kind, ctx, msg: self.lines.append(msg))
        return self

    def __exit__(self, *exc):
        qInstallMessageHandler(self.old)

    def problems(self):
        ignored = ('Colours.qml', 'Config.qml', 'Appearance')
        return [m for m in self.lines if not any(i in m for i in ignored)
            and ('qml' in m.lower() or 'TypeError' in m or 'ReferenceError' in m)]


def make_engine(bridge):
    engine = QQmlEngine()
    engine.addImportPath(str(ROOT / 'qml'))
    engine.rootContext().setContextProperty('Bridge', bridge)
    engine.addImageProvider('capture', bridge.capture.provider)
    return engine


def open_capture(bridge, scale=1.0, size=SCREEN, windows=(), region=None):
    """Ouvre une capture sans passer par l'écran réel : image synthétique + éditeur, comme `_grab`."""
    from capture_editor import CaptureEditor
    import capture_native
    from capture_native import FrozenScreen

    ctl = bridge.capture
    frozen = FrozenScreen.__new__(FrozenScreen)
    frozen.screen, frozen.name, frozen.x, frozen.y, frozen.w, frozen.h, frozen.dpr = None, 'test', 0, 0, size[0], size[1], scale
    ctl.frozen = frozen
    capture_native.focus_window = lambda window: None
    ctl.clipboard_api = None  # jamais le vrai presse-papiers Win32 en test
    ctl.watchdog = False  # les tests de veille l'activent eux-mêmes
    ctl._open(CaptureEditor(screen_image(scale, size), size, windows, region, False))
    bridge.modal = ctl._owns_modal = True
    return ctl.editor
