"""Dernière page de la visite (TutorialDiscover.qml) : fiches sans avertissement, signaux, essais."""
import pytest

from test_qml_runtime import FRONT, bridge, messages, pump, qapp  # noqa: F401  (fixtures)

from PySide6.QtCore import QMetaObject, QObject, Qt, QUrl, Slot
from PySide6.QtGui import QDesktopServices, QKeyEvent
from PySide6.QtCore import QEvent
from PySide6.QtQml import QQmlComponent, QQmlEngine
from PySide6.QtQuick import QQuickWindow

FICHES = ('dictee', 'musique', 'capture', 'telephone', 'ia', 'verrouillage', 'fichiers', 'bureau')


@pytest.fixture(scope='module')
def page(qapp, bridge, messages):  # noqa: F811
    engine = QQmlEngine()
    engine.addImportPath(str(FRONT / 'qml'))
    engine.rootContext().setContextProperty('Bridge', bridge)
    component = QQmlComponent(engine, QUrl.fromLocalFile(str(FRONT / 'qml' / 'TutorialDiscover.qml')))
    root = component.create()
    assert root is not None, [e.toString() for e in component.errors()]
    window = QQuickWindow()
    window.resize(1280, 720)
    root.setParentItem(window.contentItem())
    root.setSize(window.size().toSizeF())
    window.show()
    pump(qapp, 30)
    yield window, root
    window.close()
    root.setParentItem(None)
    root.deleteLater()
    pump(qapp)


def items(item):
    yield item
    for child in item.childItems():
        yield from items(child)


def trouver(root, nom):
    return next(i for i in items(root) if i.objectName() == nom)


def cliquer(qapp, root, nom):  # noqa: F811
    QMetaObject.invokeMethod(trouver(root, nom), 'activate')
    pump(qapp)


def touche(qapp, window, key):  # noqa: F811
    for kind in (QEvent.KeyPress, QEvent.KeyRelease):
        qapp.sendEvent(window, QKeyEvent(kind, key, Qt.NoModifier))
    pump(qapp)


def test_fiches(qapp, page, messages):  # noqa: F811
    window, root = page
    debut = len(messages)
    for index, fiche in enumerate(FICHES):
        QMetaObject.invokeMethod(trouver(root, f'discoverTile-{fiche}'), 'opened')
        pump(qapp, 20)
        assert root.property('current') == index
        essai = trouver(root, 'sheetTry')
        if fiche in ('verrouillage', 'dictee'):
            assert not essai.isVisible(), fiche
        if fiche in ('capture', 'fichiers', 'bureau'):
            assert essai.isVisible(), fiche
        cliquer(qapp, root, 'sheetBack')
        assert root.property('current') == -1
    assert not [m for k, m in messages[debut:] if k >= 1], messages[debut:][:8]


def test_clavier(qapp, page):  # noqa: F811
    window, root = page
    QMetaObject.invokeMethod(trouver(root, 'discoverTile-dictee'), 'forceActiveFocus')
    touche(qapp, window, Qt.Key_Return)
    assert root.property('current') == 0
    touche(qapp, window, Qt.Key_Left)
    assert root.property('current') == len(FICHES) - 1
    touche(qapp, window, Qt.Key_Right)
    assert root.property('current') == 0
    touche(qapp, window, Qt.Key_Escape)
    assert root.property('current') == -1
    touche(qapp, window, Qt.Key_Right)
    assert trouver(root, 'discoverTile-musique').hasActiveFocus()


def test_signaux_et_essais(qapp, page, bridge):  # noqa: F811
    window, root = page
    recus, actions = [], []
    root.finished.connect(lambda: recus.append('finished'))
    root.replay.connect(lambda: recus.append('replay'))
    root.launched.connect(lambda: recus.append('launched'))
    root.settingsRequested.connect(lambda s: recus.append(s))
    for nom in ('discoverFinish', 'discoverPersonalize', 'discoverShortcuts', 'discoverReplay'):
        cliquer(qapp, root, nom)
    original = bridge.action
    bridge.action = lambda name, args=None: actions.append(name)
    try:
        for fiche in ('capture', 'fichiers'):
            QMetaObject.invokeMethod(trouver(root, f'discoverTile-{fiche}'), 'opened')
            pump(qapp)
            cliquer(qapp, root, 'sheetTry')
        cliquer(qapp, root, 'sheetSettings')
    finally:
        bridge.action = original
        cliquer(qapp, root, 'sheetBack')
    assert actions == ['capture', 'openFiles']
    assert recus == ['finished', 'apparence', 'raccourcis', 'replay', 'launched', 'launched', 'filesDefaultHandler']


class Navigateur(QObject):
    """Reçoit les adresses à la place du vrai navigateur."""

    def __init__(self):
        super().__init__()
        self.recues = []

    @Slot(QUrl)
    def ouvrir(self, url):
        self.recues.append(url.toString())


def test_invitation_discord(qapp, page):  # noqa: F811
    window, root = page
    bouton = trouver(root, 'discoverDiscord')
    assert bouton.isVisible() and bouton.property('text') == 'Rejoindre le Discord'
    navigateur = Navigateur()
    QDesktopServices.setUrlHandler('https', navigateur, 'ouvrir')
    try:
        cliquer(qapp, root, 'discoverDiscord')
    finally:
        QDesktopServices.unsetUrlHandler('https')
    assert navigateur.recues == ['https://discord.gg/5jXv7NRj3Q']


@pytest.mark.parametrize('taille', [(1024, 600), (1280, 720), (1920, 1080), (3440, 1440)])
def test_boutons_du_bas_dans_l_ecran(qapp, page, taille):  # noqa: F811
    window, root = page
    window.resize(*taille)
    root.setSize(window.size().toSizeF())
    pump(qapp)
    for nom in ('discoverFinish', 'discoverDiscord', 'discoverPersonalize', 'discoverShortcuts', 'discoverReplay'):
        bouton = trouver(root, nom)
        gauche = bouton.mapToItem(root, 0, 0)
        assert gauche.x() >= 0 and gauche.x() + bouton.width() <= taille[0], (nom, taille)
        assert gauche.y() + bouton.height() <= taille[1], (nom, taille)
