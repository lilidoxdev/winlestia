"""Réglages > Dock > Boutons rapides : la réplique du dock écrit le bon rangement."""
import pytest

from test_qml_runtime import FRONT, bridge, messages, pump, qapp  # noqa: F401  (fixtures)
from test_reglages_v25 import aller, appels, avertissements, items, trouver, vue  # noqa: F401

from PySide6.QtCore import QMetaObject, QObject, QPoint, QPointF, Qt, Q_ARG, Q_RETURN_ARG
from PySide6.QtTest import QTest

LANCEURS = ['start', 'recycle', 'files', 'search']
BARRE = LANCEURS + ['volume', 'network', 'settings', 'power', 'tray']
TIROIR = ['wifi', 'bluetooth']


def ranger(qapp, view, bridge, barre=BARRE, tiroir=TIROIR):  # noqa: F811
    bridge._state['settings'] = {**bridge._state.get('settings', {}), 'dockBar': list(barre), 'dockDrawer': list(tiroir)}
    bridge.settingsChanged.emit()
    pump(qapp, 20)
    view.grabWindow()
    pump(qapp, 20)


@pytest.fixture
def dock(qapp, vue, bridge, appels):  # noqa: F811
    avant = dict(bridge._state.get('settings', {}))
    aller(qapp, vue, 'accueil')
    aller(qapp, vue, 'dock')
    ranger(qapp, vue, bridge)
    appels.clear()
    yield vue
    bridge._state['settings'] = avant
    bridge.settingsChanged.emit()


def ecrit(appels):  # noqa: F811
    got = [(a['bar'], a['drawer']) for n, a in appels if n == 'dockLayout']
    appels.clear()
    return got


def choisir(qapp, view, ident, zone):  # noqa: F811
    QMetaObject.invokeMethod(trouver(view, 'dockItem-' + ident), 'activate')
    pump(qapp, 10)
    bouton = trouver(view, 'dockChoice-' + zone)
    QMetaObject.invokeMethod(bouton, 'activate')
    pump(qapp, 10)
    return bouton


def centre(view, nom, fx=0.5):
    item = trouver(view, nom)
    return item.mapToItem(trouver(view, 'dockEditor'), QPointF(item.width() * fx, item.height() / 2))


def lacher(qapp, view, ident, point):  # noqa: F811
    QMetaObject.invokeMethod(trouver(view, 'dockEditor'), 'drop', Q_ARG(str, ident), Q_ARG(float, point.x()), Q_ARG(float, point.y()))
    pump(qapp, 10)


def test_chargement(qapp, dock, messages):  # noqa: F811
    debut = len(messages)
    ranger(qapp, dock, dock.rootContext().contextProperty('Bridge'), BARRE, [])
    assert trouver(dock, 'dockDrawerEmpty').isVisible()
    assert not avertissements(messages, debut), avertissements(messages, debut)[:6]


@pytest.mark.parametrize('ident,zone,attendu', (
    ('volume', 'drawer', (LANCEURS + ['network', 'settings', 'power', 'tray'], TIROIR + ['volume'])),
    ('wifi', 'bar', (BARRE + ['wifi'], ['bluetooth'])),
    ('power', 'hidden', (LANCEURS + ['volume', 'network', 'settings', 'tray'], TIROIR)),
    ('recycle', 'hidden', ([x for x in BARRE if x != 'recycle'], TIROIR)),
    ('settings', 'drawer', (LANCEURS + ['volume', 'network', 'power', 'tray'], TIROIR + ['settings']))))
def test_choix(qapp, dock, appels, ident, zone, attendu):  # noqa: F811
    choisir(qapp, dock, ident, zone)
    assert ecrit(appels) == [attendu]


def test_ajouter(qapp, dock, appels):  # noqa: F811
    QMetaObject.invokeMethod(trouver(dock, 'dockAdd-airplane'), 'activate')
    assert ecrit(appels) == [(BARRE + ['airplane'], TIROIR)]


@pytest.mark.parametrize('ident,zone', (('settings', 'hidden'), ('tray', 'hidden'), ('tray', 'drawer')))
def test_proteges(qapp, dock, appels, ident, zone):  # noqa: F811
    bouton = choisir(qapp, dock, ident, zone)
    assert not bouton.isEnabled() and trouver(dock, 'dockSelectionReason').property('text')
    QTest.keyClick(dock, Qt.Key_Escape)
    lacher(qapp, dock, ident, centre(dock, 'dockAddZone'))
    assert ecrit(appels) == []


def test_lanceur_sans_tiroir(qapp, dock, appels):  # noqa: F811
    QMetaObject.invokeMethod(trouver(dock, 'dockItem-files'), 'activate')
    pump(qapp, 10)
    assert not [i for i in items(dock.rootObject()) if i.objectName() == 'dockChoice-drawer']
    lacher(qapp, dock, 'files', centre(dock, 'dockDrawerZone'))
    lacher(qapp, dock, 'files', centre(dock, 'dockItem-power'))
    lacher(qapp, dock, 'volume', centre(dock, 'dockItem-start'))
    assert ecrit(appels) == []


@pytest.mark.parametrize('ident', ('volume', 'power', 'bluetooth', 'files'))
def test_depot_sur_soi(qapp, dock, appels, ident):  # noqa: F811
    for fx in (0.2, 0.8):
        lacher(qapp, dock, ident, centre(dock, 'dockItem-' + ident, fx))
    assert ecrit(appels) == []


def test_insertion_au_bon_rang(qapp, dock, appels):  # noqa: F811
    lacher(qapp, dock, 'power', centre(dock, 'dockItem-volume', 0.2))
    assert ecrit(appels) == [(LANCEURS + ['power', 'volume', 'network', 'settings', 'tray'], TIROIR)]
    lacher(qapp, dock, 'volume', centre(dock, 'dockItem-bluetooth', 0.2))
    assert ecrit(appels) == [(LANCEURS + ['network', 'settings', 'power', 'tray'], ['wifi', 'volume', 'bluetooth'])]
    lacher(qapp, dock, 'airplane', centre(dock, 'dockItem-network', 0.8))
    assert ecrit(appels) == [(LANCEURS + ['volume', 'network', 'airplane', 'settings', 'power', 'tray'], TIROIR)]


def test_glisser_a_la_souris(qapp, dock, appels):  # noqa: F811
    editeur = trouver(dock, 'dockEditor')
    page = editeur.mapToItem(dock.rootObject(), QPointF(0, 0))
    flick = trouver(dock, 'v25Scroll')
    flick.setProperty('contentY', flick.property('contentY') + page.y() - 40)
    pump(qapp, 10)
    point = lambda nom, fx: trouver(dock, nom).mapToScene(QPointF(trouver(dock, nom).width() * fx, 20)).toPoint()
    depart, arrivee = point('dockItem-power', 0.5), point('dockItem-volume', 0.2)
    QTest.mousePress(dock, Qt.LeftButton, Qt.NoModifier, depart)
    QTest.mouseMove(dock, depart + QPoint(-20, 0))
    QTest.mouseMove(dock, arrivee)
    pump(qapp, 10)
    assert trouver(dock, 'dockInsertMark').isVisible()
    QTest.mouseRelease(dock, Qt.LeftButton, Qt.NoModifier, arrivee)
    pump(qapp, 10)
    assert ecrit(appels) == [(LANCEURS + ['power', 'volume', 'network', 'settings', 'tray'], TIROIR)]


def test_cadre_stable(qapp, dock):  # noqa: F811
    cadre = trouver(dock, 'dockSelection')
    hauteurs = {cadre.height()}
    for ident in ('settings', 'tray', 'files', 'volume', 'wifi'):
        QMetaObject.invokeMethod(trouver(dock, 'dockItem-' + ident), 'activate')
        pump(qapp, 10)
        dock.grabWindow()
        pump(qapp, 10)
        hauteurs.add(cadre.height())
    assert len(hauteurs) == 1, hauteurs


def test_clavier(qapp, dock, appels):  # noqa: F811
    def touche(ident, cle):
        trouver(dock, 'dockItem-' + ident).forceActiveFocus(Qt.TabFocusReason)
        QTest.keyClick(dock, cle)
        pump(qapp, 10)
        return ecrit(appels)

    assert touche('network', Qt.Key_Left) == [(LANCEURS + ['network', 'volume', 'settings', 'power', 'tray'], TIROIR)]
    assert touche('wifi', Qt.Key_Right) == [(BARRE, ['bluetooth', 'wifi'])]
    assert touche('files', Qt.Key_Left) == [] and touche('volume', Qt.Key_Left) == []
    assert touche('power', Qt.Key_Delete) == [(LANCEURS + ['volume', 'network', 'settings', 'tray'], TIROIR)]
    assert touche('settings', Qt.Key_Delete) == []
    assert touche('volume', Qt.Key_Return) == []
    assert dock.activeFocusItem().objectName() == 'dockChoice-bar'
    QTest.keyClick(dock, Qt.Key_Tab)
    QTest.keyClick(dock, Qt.Key_Space)
    pump(qapp, 10)
    assert ecrit(appels) == [(LANCEURS + ['network', 'settings', 'power', 'tray'], TIROIR + ['volume'])]
