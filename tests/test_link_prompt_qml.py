# Carte Winlestia Link : « Accepter » reste inactif un court instant à chaque nouvelle demande et répond avec son identifiant.
from PySide6.QtCore import QMetaObject, Qt, QUrl
from PySide6.QtQml import QQmlComponent
from PySide6.QtTest import QTest

from test_winjets_qml import FRONT, bridge, messages, moteur, pump, qapp  # noqa: F401


def _incoming(request_id):
    return {'state': 'request', 'requestId': request_id, 'deviceId': 'd', 'name': 'Pixel', 'deviceType': 'phone', 'fileCount': 1,
            'total': 4, 'fileList': [{'name': 'a.txt', 'size': 4, 'fileType': 'other'}]}


def test_accept_is_ignored_right_after_a_new_request(qapp, bridge, moteur, monkeypatch):
    sent = []
    monkeypatch.setattr(bridge, 'action', lambda name, args=None: sent.append((name, args)))

    def push(request_id):
        bridge._state['link'] = {'enabled': True, 'incoming': _incoming(request_id)}
        bridge.linkChanged.emit()

    def accept():
        QMetaObject.invokeMethod(window, 'accept', Qt.DirectConnection)
        answers = [a for a in sent if a[0] == 'linkPairAccept']
        sent.clear()
        return answers

    push('one')
    component = QQmlComponent(moteur, QUrl.fromLocalFile(str(FRONT / 'qml' / 'LinkPairPrompt.qml')))
    window = component.create()
    assert window is not None, [e.toString() for e in component.errors()]
    try:
        # Sans boucle d'évènements entre les deux, le délai ne peut pas s'écouler : le test ne dépend pas de la charge du PC.
        assert accept() == []
        pump(qapp)
        for _ in range(100):  # l'horloge de QML peut avancer moins vite que celle du PC : attendre l'état, pas une durée
            if window.property('armed'):
                break
            QTest.qWait(100)
        assert [a[1].toVariant() if hasattr(a[1], 'toVariant') else a[1] for a in accept()] == [{'requestId': 'one'}]
        push('two')
        assert accept() == []
    finally:
        window.deleteLater()
