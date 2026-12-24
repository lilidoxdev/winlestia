"""Contrôles au clavier : Tab, Entrée/Espace, flèches, contour visible au clavier seulement."""
import os
import sys
import tempfile
import time
from pathlib import Path

import pytest

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
os.environ.setdefault('WINLESTIA_DATA_DIR', tempfile.mkdtemp(prefix='wl-kb-'))
pytest.importorskip('PySide6.QtQml')

FRONT = Path(__file__).resolve().parent.parent / 'src' / 'frontend'
QML = FRONT / 'qml'

from PySide6.QtCore import QCoreApplication, QObject, QPoint, QPointF, Qt, QUrl, Property, Signal, Slot  # noqa: E402
from PySide6.QtQml import QQmlApplicationEngine, QQmlPropertyMap  # noqa: E402
from PySide6.QtQuick import QQuickView  # noqa: E402
from PySide6.QtTest import QTest  # noqa: E402
from PySide6.QtWidgets import QApplication  # noqa: E402

HARNESS = """
import QtQuick
import qs.components.controls
import "%s"
Item {
    id: top
    width: 420
    height: 600
    property var log: []
    function note(n) { log = log.concat([n]) }
    Column {
        spacing: 8
        TextInput { objectName: "field"; width: 100; height: 20; focus: true }
        IconButton { objectName: "icon"; icon: "add"; accessibleName: "Ajouter"; onClicked: top.note("icon") }
        TextButton { objectName: "text"; text: "Valider"; onClicked: top.note("text") }
        IconTextButton { objectName: "both"; icon: "add"; text: "Créer"; onClicked: top.note("both") }
        IconButton { objectName: "off"; icon: "add"; disabled: true; onClicked: top.note("off") }
        StyledSwitch { objectName: "switch"; onToggled: top.note("switch") }
        StyledRadioButton { objectName: "radio"; text: "Choix"; onClicked: top.note("radio") }
        StyledSlider { objectName: "slider"; width: 200; implicitHeight: 20; from: 0; to: 100; stepSize: 1; value: 50 }
        FilledSlider { objectName: "filled"; width: 30; height: 100; icon: "add"; from: 0; to: 1; value: 0.5 }
        CcSlider { objectName: "cc"; width: 200; source: 50; onMoved: top.note("cc:" + value) }
        CcTile { objectName: "tile"; width: 200; title: "Wi-Fi"; chevron: true; onToggled: top.note("tile"); onOpened: top.note("open") }
    }
}
"""

ORDER = ['icon', 'text', 'both', 'switch', 'radio', 'slider', 'filled', 'cc', 'tileBody', 'tileOpen']


class Bridge(QObject):
    changed = Signal()

    def __init__(self):
        super().__init__()
        self._map = QQmlPropertyMap(self)

    @Property(QObject, constant=True)
    def settings(self):
        return self._map

    @Property(str, constant=True)
    def themeMode(self):
        return 'dark'

    @Slot(str, 'QVariant')
    def action(self, *args):
        pass


def items(item):
    yield item
    for child in item.childItems():
        yield from items(child)


@pytest.fixture(scope='module')
def qapp():
    return QApplication.instance() or QApplication([])


@pytest.fixture
def ui(qapp):
    engine = QQmlApplicationEngine()
    engine.addImportPath(str(QML))
    bridge = Bridge()
    engine.rootContext().setContextProperty('Bridge', bridge)
    tmp = Path(tempfile.mkdtemp()) / 'Harness.qml'
    tmp.write_text(HARNESS % QML.as_uri(), encoding='utf-8')
    view = QQuickView(engine, None)
    view.setSource(QUrl.fromLocalFile(str(tmp)))
    assert view.status() == QQuickView.Ready, view.errors()
    view.show()
    view.requestActivate()
    wait(0.2)
    yield Ui(view)
    view.close()
    engine.deleteLater()


def wait(seconds=0.05):
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        QCoreApplication.processEvents()
        time.sleep(0.005)


class Ui:
    def __init__(self, view):
        self.view = view
        self.root = view.rootObject()

    def get(self, name):
        return next(i for i in items(self.root) if i.objectName() == name)

    def key(self, key):
        QTest.keyClick(self.view, key)
        wait()

    def focused(self):
        item = self.view.activeFocusItem()
        return item.objectName() if item else ''

    def tab_to(self, name):
        for _ in range(len(ORDER) + 3):
            if self.focused() == name:
                return
            self.key(Qt.Key_Tab)
        raise AssertionError(f'Tab n’atteint pas {name}')

    def log(self):
        value = self.root.property('log')
        return value.toVariant() if hasattr(value, 'toVariant') else value

    def ring(self):
        item = self.view.activeFocusItem()
        return any(i.metaObject().className().startswith('FocusRing') and i.isVisible() and i.opacity() == 1
                   for i in items(item))

    def click(self, name):
        item = self.get(name)
        point = item.mapToScene(QPointF(min(item.width() / 2, 40), item.height() / 2)).toPoint()
        QTest.mouseClick(self.view, Qt.LeftButton, Qt.NoModifier, QPoint(point))
        wait()


def test_tab_reaches_every_enabled_control_and_skips_disabled(ui):
    seen = []
    for _ in ORDER:
        ui.key(Qt.Key_Tab)
        seen.append(ui.focused())
    assert seen == ORDER
    assert 'off' not in seen


@pytest.mark.parametrize('name', ['icon', 'text', 'both', 'switch', 'radio', 'tileBody', 'tileOpen'])
def test_enter_and_space_activate_once(ui, name):
    note = {'tileBody': 'tile', 'tileOpen': 'open'}.get(name, name)
    ui.tab_to(name)
    for count, key in enumerate((Qt.Key_Return, Qt.Key_Space, Qt.Key_Enter), 1):
        if name == 'radio' and count > 1:
            ui.get('radio').setProperty('checked', False)
        ui.key(key)
        assert ui.log() == [note] * count


@pytest.mark.parametrize('name,start,step,page', [('slider', 50, 1, 10), ('filled', .5, .05, .1), ('cc', 50, 1, 10)])
def test_slider_keys(ui, name, start, step, page):
    ui.tab_to(name)
    slider = ui.get(name)
    for key, expected in ((Qt.Key_Right, start + step), (Qt.Key_Up, start + step), (Qt.Key_Left, start - step),
                          (Qt.Key_PageUp, start + page), (Qt.Key_PageDown, start - page),
                          (Qt.Key_Home, slider.property('from')), (Qt.Key_End, slider.property('to'))):
        slider.setProperty('value', start)
        QTest.keyPress(ui.view, key)
        wait(.01)
        assert slider.property('value') == pytest.approx(expected, abs=1e-6 if name != 'filled' else .2), key
        QTest.keyRelease(ui.view, key)
        wait(.01)
        assert slider.property('pressed') is False


@pytest.mark.parametrize('name', ORDER)
def test_ring_for_keyboard_only(ui, name):
    ui.tab_to(name)
    assert ui.ring()
    ui.click(name)
    assert not ui.ring() or ui.focused() != name


def test_click_keeps_text_input_focus(ui):
    ui.get('field').forceActiveFocus()
    for name in ('icon', 'text', 'both', 'tileBody'):
        ui.click(name)
        assert ui.focused() == 'field'


def test_disabled_ignores_input(ui):
    ui.click('off')
    ui.get('off').forceActiveFocus()
    ui.key(Qt.Key_Space)
    ui.key(Qt.Key_Return)
    slider = ui.get('cc')
    slider.setProperty('enabled', False)
    slider.forceActiveFocus()
    ui.key(Qt.Key_Right)
    assert slider.property('value') == 50
    assert ui.log() == []


def test_accessible_names(ui):
    from PySide6.QtGui import QAccessible
    for name, expected in (('icon', 'Ajouter'), ('text', 'Valider'), ('both', 'Créer'), ('tileBody', 'Wi-Fi')):
        interface = QAccessible.queryAccessibleInterface(ui.get(name))
        assert interface.text(QAccessible.Name) == expected
