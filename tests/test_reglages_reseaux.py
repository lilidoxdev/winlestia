"""Carte « Réseaux connectés » des réglages 2.5 : états des tuiles, actions envoyées, déconnexion en deux temps."""
import pytest

from test_qml_runtime import FRONT, bridge, messages, pump, qapp  # noqa: F401  (fixtures)
from test_reglages_v25 import aller, appels, avertissements, items, trouver, vue  # noqa: F401

from PySide6.QtCore import QMetaObject, QObject, Q_ARG

RESEAUX = [
    {'id': 'whatsapp', 'name': 'WhatsApp', 'enabled': True, 'connected': True, 'muted': False, 'count': 3},
    {'id': 'discord', 'name': 'Discord', 'enabled': True, 'connected': True, 'muted': True},
    {'id': 'telegram', 'name': 'Telegram', 'enabled': False, 'connected': True, 'muted': True},
    {'id': 'instagram', 'name': 'Instagram', 'enabled': True, 'connected': False},
    {'id': 'gmail', 'name': 'Gmail', 'enabled': True, 'connected': False, 'busy': True},
    {'id': 'snapchat', 'name': 'Snapchat', 'enabled': True, 'connected': True},
]


def poser(qapp, bridge, reseaux):  # noqa: F811
    bridge._state['social'] = {'networks': [dict(n) for n in reseaux]}
    bridge.socialChanged.emit()
    pump(qapp, 20)


@pytest.fixture
def page(qapp, vue, bridge):  # noqa: F811
    avant = bridge._state.get('social')
    aller(qapp, vue, 'accueil')
    poser(qapp, bridge, RESEAUX)
    aller(qapp, vue, 'panneaux')
    yield vue
    bridge._state['social'] = avant
    bridge.socialChanged.emit()


def activer(vue, nom):  # noqa: F811
    QMetaObject.invokeMethod(trouver(vue, nom), 'activate')


def test_etats(page, messages):  # noqa: F811
    debut = len(messages)
    etats = {n['id']: trouver(page, 'socialState-' + n['id']).property('text') for n in RESEAUX}
    assert etats == {'whatsapp': '3 messages non lus', 'discord': 'Connecté', 'telegram': 'Retiré du panneau',
                     'instagram': 'Non connecté', 'gmail': 'Connexion…', 'snapchat': 'Connecté'}
    assert trouver(page, 'socialSummary').property('text') == '4 connectés sur 6'
    visibles = {i.objectName() for i in items(page.rootObject()) if i.objectName().startswith('social') and i.isVisible()}
    for ident, attendus in (('whatsapp', {'Open', 'Mute', 'Logout'}), ('discord', {'Open', 'Mute', 'Logout', 'MutedBadge'}),
                            ('telegram', {'Logout'}), ('instagram', {'Login'}), ('gmail', {'Login'})):
        for bouton in ('Login', 'Open', 'Mute', 'Logout', 'MutedBadge'):
            assert (f'social{bouton}-{ident}' in visibles) == (bouton in attendus), (ident, bouton)
    assert not trouver(page, 'socialLogin-gmail').isEnabled()
    assert trouver(page, 'socialMute-discord').property('alarm') is True
    assert trouver(page, 'socialMute-discord').property('text') == 'Coupées'
    assert trouver(page, 'socialMute-whatsapp').property('alarm') is False
    assert trouver(page, 'socialLogo-telegram').opacity() == pytest.approx(.45)
    assert trouver(page, 'socialEnable-telegram').property('checked') is False
    assert not avertissements(messages, debut)


def test_actions(page, appels):  # noqa: F811
    for nom in ('socialOpen-whatsapp', 'socialMute-whatsapp', 'socialMute-discord', 'socialLogin-instagram'):
        activer(page, nom)
    inter = trouver(page, 'socialEnable-telegram')
    inter.setProperty('checked', True)
    QMetaObject.invokeMethod(inter, 'toggled')
    assert appels == [('socialOpen', {'id': 'whatsapp'}), ('socialMute', {'id': 'whatsapp', 'muted': True}),
                      ('socialMute', {'id': 'discord', 'muted': False}), ('socialLogin', {'id': 'instagram'}),
                      ('socialEnable', {'id': 'telegram', 'enabled': True})]


def test_deconnexion_en_deux_temps(qapp, page, appels, bridge):  # noqa: F811
    bouton = trouver(page, 'socialLogout-whatsapp')
    minuteur = page.rootObject().findChild(QObject, 'socialDisarm-whatsapp') or next(
        c for i in items(page.rootObject()) for c in i.children() if c.objectName() == 'socialDisarm-whatsapp')
    assert minuteur.property('running') is False
    activer(page, 'socialLogout-whatsapp')
    assert appels == [] and bouton.property('text') == 'Confirmer ?' and minuteur.property('running') is True
    # Une mise à jour en direct garde la même tuile, son focus et son état armé.
    poser(qapp, bridge, [dict(n, count=0) for n in RESEAUX])
    assert trouver(page, 'socialLogout-whatsapp') == bouton and bouton.property('text') == 'Confirmer ?'
    assert trouver(page, 'socialState-whatsapp').property('text') == 'Connecté'
    # Un double clic ne confirme pas.
    activer(page, 'socialLogout-whatsapp')
    assert appels == [] and bouton.property('text') == 'Confirmer ?'
    bouton.setProperty('armedAt', 0)
    activer(page, 'socialLogout-whatsapp')
    assert appels == [('socialLogout', {'id': 'whatsapp'})] and bouton.property('text') == ''
    appels.clear()
    # Perte de focus puis délai écoulé : désarmé sans rien envoyer.
    activer(page, 'socialLogout-whatsapp')
    trouver(page, 'socialOpen-whatsapp').forceActiveFocus()
    assert bouton.property('text') == ''
    activer(page, 'socialLogout-whatsapp')
    minuteur.setProperty('interval', 1)
    from PySide6.QtTest import QTest
    for _ in range(100):
        if not minuteur.property('running'):
            break
        QTest.qWait(20)
    assert bouton.property('text') == '' and minuteur.property('running') is False and appels == []
