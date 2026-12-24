# Réglages > Général : version disponible. Versions non signées : le bouton le dit et n'ouvre pas la confirmation de téléchargement.
import pytest
from PySide6.QtCore import QMetaObject, QObject, Qt, QUrl
from PySide6.QtQml import QJSValue, QQmlComponent

from test_winjets_qml import FRONT, bridge, messages, moteur, pump, qapp  # noqa: F401


@pytest.mark.parametrize('signed', [False, True])
def test_update_button(qapp, bridge, moteur, monkeypatch, signed):
    sent = []
    monkeypatch.setattr(bridge, 'action', lambda name, args=None: sent.append(name))
    state = {'status': 'available', 'version': '2.0.1', 'installing': False, 'reason': '', 'signedReleases': signed}
    bridge._state.setdefault('settings', {})['update'] = state
    bridge.settingsChanged.emit()
    component = QQmlComponent(moteur, QUrl.fromLocalFile(str(FRONT / 'qml' / 'settings' / 'PageGeneral.qml')))
    page = component.create()
    assert page is not None, [e.toString() for e in component.errors()]
    try:
        pump(qapp)
        button = page.findChild(QObject, 'updateCheckButton')
        assert button.property('text').endswith('Télécharger et installer' if signed else 'Ouvrir la page officielle')
        sent.clear()
        QMetaObject.invokeMethod(button, 'clicked', Qt.DirectConnection)
        pump(qapp)
        assert page.property('updateConfirming') is signed
        assert sent == ([] if signed else ['installUpdate'])
    finally:
        page.deleteLater()
        bridge._state['settings'].pop('update', None)
        pump(qapp)
