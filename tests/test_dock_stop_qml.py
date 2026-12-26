# Confirmation d'arrêt du menu du dock : elle remplace le menu, Annuler par défaut, rien n'est arrêté sans clic sur « Arrêter ».
# Aucun processus réel : Bridge.action est remplacé, rien n'atteint le moteur.
import os

import pytest
from PySide6.QtCore import Q_ARG, QMetaObject, QObject, QPointF, Qt, QUrl
from PySide6.QtQml import QJSValue, QQmlComponent
from PySide6.QtTest import QTest

from test_winjets_qml import FRONT, bridge, messages, moteur, pump, qapp  # noqa: F401

APP = {'id': 'utweb', 'name': 'utweb', 'count': 1, 'hwnd': 42, 'path': 'C:\\utweb.exe', 'canStop': True, 'windows': []}


@pytest.fixture
def menu(qapp, bridge, moteur, monkeypatch, messages):
    sent = []
    monkeypatch.setattr(bridge, 'action', lambda name, args=None: sent.append((name, args.toVariant() if isinstance(args, QJSValue)
                                                                               else args)))
    start = len(messages)
    component = QQmlComponent(moteur, QUrl.fromLocalFile(str(FRONT / 'qml' / 'DockMenu.qml')))
    window = component.create()
    assert window is not None, [e.toString() for e in component.errors()]
    # La souris réelle du poste ne doit pas fermer le menu pendant le test.
    window.findChild(QObject, 'outsideClickTimer').setProperty('interval', 3_600_000)
    QMetaObject.invokeMethod(window, 'openAt', Qt.DirectConnection, Q_ARG('QVariant', 'app'), Q_ARG('QVariant', APP),
                             Q_ARG('QVariant', 400), Q_ARG('QVariant', 700))
    pump(qapp)
    sent.clear()
    yield window, sent
    assert not [m for k, m in messages[start:] if k >= 1 and ('Error' in m or 'Binding loop' in m)], messages[start:]
    window.setProperty('visible', False)
    window.deleteLater()
    pump(qapp)


def find(node, name):
    if node.objectName() == name:
        return node
    for child in node.childItems():
        found = find(child, name)
        if found:
            return found
    return None


def ask(qapp, window):
    QMetaObject.invokeMethod(window, 'appAction', Qt.DirectConnection, Q_ARG('QVariant', 'stop'), Q_ARG('QVariant', None))
    pump(qapp)
    assert window.property('kind') == 'stop'


def shot(window, name):
    if os.environ.get('WL_CAPTURES'):
        QTest.qWait(500)
        window.grabWindow().save(os.path.join(os.environ['WL_CAPTURES'], name + '.png'))


def test_confirmation_replaces_the_menu(qapp, menu):
    window, sent = menu
    full = window.height()
    shot(window, 'menu')
    ask(qapp, window)
    shot(window, 'stop')
    panel = find(window.contentItem(), 'stopPanel')
    shown = [c for c in panel.parentItem().childItems() if c.isVisible() and c.height() > 0]
    assert shown == [panel]
    assert window.height() < full and not sent


def test_enter_and_escape_cancel(qapp, menu):
    window, sent = menu
    for key in (Qt.Key_Return, Qt.Key_Escape):
        ask(qapp, window)
        QTest.keyClick(window, key)
        pump(qapp)
        assert window.property('kind') == 'app' and window.isVisible() and not sent


def test_confirm_sends_the_stop(qapp, menu):
    window, sent = menu
    ask(qapp, window)
    node = find(window.contentItem(), 'stop-confirm')
    QTest.mouseClick(window, Qt.LeftButton, Qt.NoModifier, node.mapToScene(QPointF(node.width() / 2, node.height() / 2)).toPoint())
    pump(qapp)
    assert sent == [('dockApp', {'id': 'utweb', 'hwnd': 42, 'action': 'stop', 'confirmed': True})]
    assert not window.isVisible()
