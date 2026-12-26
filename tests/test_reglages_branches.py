"""Fenêtre des réglages telle que l’application la montre (ShellPreferences) : liens profonds, recherche, tailles, audit."""
import re

import pytest

from test_qml_runtime import FRONT, bridge, messages, pump, qapp  # noqa: F401  (fixtures)
from test_reglages_v25 import appels, avertissements, debordements, items, pref  # noqa: F401

from PySide6.QtCore import QMetaObject, QObject, QUrl, Q_ARG, Property, Signal, Slot
from PySide6.QtGui import QGuiApplication
from PySide6.QtQuick import QQuickView
from PySide6.QtTest import QTest

PAGES = ('accueil', 'apparence', 'dock', 'panneaux', 'ia', 'bureau', 'fenetres', 'raccourcis', 'son', 'notifications', 'telephone',
         'verrouillage', 'systeme')
INDEX = (FRONT / 'qml' / 'settings' / 'SettingsIndex.qml').read_text(encoding='utf-8')


class Compagnons(QObject):
    changed = Signal()

    def __init__(self, installed):
        super().__init__()
        self._installed = installed
        self.calls = []

    enabled = Property(bool, lambda s: True, notify=changed)
    pixels = Property(bool, lambda s: True, notify=changed)
    robots = Property(bool, lambda s: True, notify=changed)
    position = Property(float, lambda s: -1.0, notify=changed)
    installed = Property('QVariantList', lambda s: s._installed, notify=changed)
    activeKeys = Property('QVariantList', lambda s: ['claude'], notify=changed)

    @Slot(bool)
    def setEnabled(self, value):
        self.calls.append(('enabled', value))

    @Slot(str, bool)
    def setActive(self, key, value):
        self.calls.append((key, value))


def fenetre(qapp, bridge, compagnons=None):  # noqa: F811
    view = QQuickView()
    view.engine().addImportPath(str(FRONT / 'qml'))
    view.rootContext().setContextProperty('Bridge', bridge)
    if compagnons is not None:
        view.rootContext().setContextProperty('Compagnons', compagnons)
    view.setResizeMode(QQuickView.SizeRootObjectToView)
    view.resize(1360, 880)
    view.setSource(QUrl.fromLocalFile(str(FRONT / 'qml' / 'ShellPreferences.qml')))
    view.show()
    pump(qapp)
    assert view.rootObject() is not None, [e.toString() for e in view.errors()]
    return view


@pytest.fixture(scope='module')
def vue(qapp, bridge, messages):  # noqa: F811
    lien = Compagnons([{'key': 'claude', 'name': 'Claude'}, {'key': 'codex', 'name': 'Codex'}])
    view = fenetre(qapp, bridge, lien)
    view.lien = lien
    yield view
    view.setSource(QUrl())
    view.deleteLater()
    pump(qapp)


def chercher(view, nom):
    return next((i for i in items(view.rootObject()) if i.objectName() == nom), None)


def racine(view):
    return next(i for i in items(view.rootObject()) if i.metaObject().className().startswith('SettingsRoot'))


def attendre(qapp, view):  # noqa: F811
    for _ in range(60):
        view.grabWindow()
        pump(qapp, 5)
        QTest.qWait(20)  # l’amenée à l’écran suit une minuterie de 40 ms
        value = racine(view).property('pending')
        if value is None or (hasattr(value, 'toVariant') and value.toVariant() is None):
            break
    view.grabWindow()
    pump(qapp, 5)


def ouvrir(qapp, view, nom):  # noqa: F811
    racine(view).setProperty('current', 'accueil')
    QMetaObject.invokeMethod(racine(view), 'go', Q_ARG(str, 'accueil'))
    pump(qapp, 20)
    QMetaObject.invokeMethod(view.rootObject(), 'openSection', Q_ARG(str, nom))
    attendre(qapp, view)


def a_l_ecran(view, item):
    y = item.mapToItem(view.rootObject(), item.boundingRect().topLeft()).y()
    return -2 <= y < view.rootObject().height() - 8


LIENS = (('social', 'panneaux', 'accounts'), ('bookmarks', 'panneaux', 'bookmarksCard'), ('winjets', 'bureau', None),
         ('docks', 'dock', None), ('shortcuts', 'raccourcis', None), ('media', 'son', None), ('apps', 'panneaux', None),
         ('files', 'systeme', 'filesDefaultHandler'), ('general', 'systeme', None), ('lock', 'verrouillage', None),
         ('link', 'telephone', None), ('personnalisation', 'apparence', None), ('personalisation', 'apparence', None),
         ('appearance', 'apparence', None), ('interface', 'apparence', None), ('dockVisible', 'dock', 'dockVisible'),
         ('frameThickness', 'apparence', 'frameThickness'), ('linkName', 'telephone', 'linkDeviceName'),
         ('clipboardLimit', 'systeme', 'clipboardLimit'), ('sc:lock', 'raccourcis', 'shortcutRow-lock'),
         *((p, p, None) for p in PAGES))


@pytest.mark.parametrize('nom,page,rangee', LIENS)
def test_lien_profond(qapp, vue, nom, page, rangee):  # noqa: F811
    ouvrir(qapp, vue, nom)
    assert racine(vue).property('current') == page
    if rangee:
        item = chercher(vue, rangee)
        assert item is not None and item.isVisible() and a_l_ecran(vue, item), rangee


ENTREES = re.findall(r'\bid: "(\w+)",\s*page: "(\w+)",\s*row: (\[[^\]]*\]|"[^"]*")', INDEX)


def test_chaque_entree_a_une_rangee_vivante(qapp, vue, bridge):  # noqa: F811
    assert len(ENTREES) > 75 and len(ENTREES) == len(re.findall(r'\bid: "\w+",\s*page:', INDEX))
    mortes = []
    for ident, page, rangees in ENTREES:
        ouvrir(qapp, vue, ident)
        noms = re.findall(r'"([^"]+)"', rangees)
        vivantes = [i for n in noms if (i := chercher(vue, n)) is not None and i.isVisible() and i.height() > 0]
        if racine(vue).property('current') != page or not vivantes or not a_l_ecran(vue, vivantes[0]):
            mortes.append(ident)
    assert not mortes, mortes


@pytest.mark.parametrize('saisie,resultat,page', (('THEME', 'theme', 'apparence'), ('epaisseur', 'frameThickness', 'apparence'),
                                                   ('instagram', 'net:instagram', 'panneaux'),
                                                   ('compagnons', 'compagnons', 'ia'),
                                                   ('robot', 'compagnonsRobots', 'ia')))
def test_recherche(qapp, vue, bridge, saisie, resultat, page):  # noqa: F811
    avant = bridge._state.get('social')
    bridge._state['social'] = {'networks': [{'id': 'instagram', 'name': 'Instagram', 'enabled': True}]}
    bridge.socialChanged.emit()
    ouvrir(qapp, vue, 'accueil')
    champ = chercher(vue, 'navSearch')
    champ.setProperty('text', saisie)
    pump(qapp, 20)
    ligne = chercher(vue, 'navResult-' + resultat)
    assert ligne is not None, resultat
    QMetaObject.invokeMethod(ligne, 'activate')
    attendre(qapp, vue)
    assert racine(vue).property('current') == page and champ.property('text') == ''


@pytest.mark.parametrize('largeur,hauteur', ((1280, 720), (1366, 768), (1920, 1080), (3440, 1440)))
@pytest.mark.parametrize('echelle', (60, 100, 200))
def test_tient_dans_l_ecran(qapp, vue, bridge, largeur, hauteur, echelle):  # noqa: F811
    avant = bridge._ui_scale
    bridge._ui_scale = echelle / 100
    bridge.uiScaleChanged.emit()
    px = lambda v: round(v * echelle / 100)
    try:
        # Mêmes bornes que Main.qml (contentWidth puis extraBody) et ShellPreferences (implicitHeight).
        w = min(px(1360), largeur - 80) - 40
        vue.resize(w, 600)
        pump(qapp, 10)
        h = int(vue.rootObject().property('implicitHeight'))
        ecran = bridge.screenHeight
        assert h == min(px(880), ecran - px(100))
        h = min(px(880), hauteur - px(100))
        assert h + 36 <= hauteur and w <= largeur
        vue.resize(w, h)
        for page in PAGES:
            ouvrir(qapp, vue, page)
            flick = chercher(vue, 'v25Scroll')
            assert flick.height() == pytest.approx(h, abs=2), page
            assert not debordements(vue), (page, debordements(vue)[:4])
    finally:
        bridge._ui_scale = avant
        bridge.uiScaleChanged.emit()
        vue.resize(1360, 880)


def test_compagnons_presents(qapp, vue):  # noqa: F811
    ouvrir(qapp, vue, 'compagnonsChoix')
    vue.lien.calls.clear()
    QMetaObject.invokeMethod(chercher(vue, 'compagnonsToggle'), 'toggled', Q_ARG(bool, False))
    QMetaObject.invokeMethod(chercher(vue, 'compagnon_codex'), 'activate')
    assert vue.lien.calls == [('enabled', False), ('codex', True)]


@pytest.mark.parametrize('lien', (None, []))
def test_compagnons_absents(qapp, bridge, messages, lien):  # noqa: F811
    debut = len(messages)
    objet = None if lien is None else Compagnons(lien)
    view = fenetre(qapp, bridge, objet)
    try:
        ouvrir(qapp, view, 'ia')
        assert chercher(view, 'compagnonsChoix').isVisible() is (lien is not None)
        assert chercher(view, 'compagnon_claude') is None
        champ = chercher(view, 'navSearch')
        champ.setProperty('text', 'compagnons')
        pump(qapp, 20)
        assert (chercher(view, 'navResult-compagnons') is not None) is (lien is not None)
        assert not avertissements(messages, debut), avertissements(messages, debut)[:8]
    finally:
        view.setSource(QUrl())
        view.deleteLater()
        pump(qapp)


# Corrections de l’audit des pages ----------------------------------------------------------------------------------------

def test_alerte_reseau_dans_le_corps(qapp, vue, bridge):  # noqa: F811
    avant = bridge._state.get('link')
    bridge._state['link'] = {'enabled': True, 'network': {'publicProfile': True, 'firewallRule': False}}
    bridge.linkChanged.emit()
    try:
        ouvrir(qapp, vue, 'telephone')
        assert chercher(vue, 'linkNetworkNotice').isVisible() and chercher(vue, 'linkNetworkSettings').isVisible()
        assert chercher(vue, 'linkDeviceName') is None
    finally:
        bridge._state['link'] = avant
        bridge.linkChanged.emit()


def test_nom_du_pc(qapp, vue, appels):  # noqa: F811
    ouvrir(qapp, vue, 'linkName')
    champ = chercher(vue, 'linkDeviceName')
    for texte, attendu in (('  Salon ', [pref('link.deviceName', 'Salon')]), ('   ', [])):
        appels.clear()
        champ.setProperty('text', texte)
        champ.setProperty('dirty', True)
        QMetaObject.invokeMethod(champ, 'commit')
        QMetaObject.invokeMethod(champ, 'commit')
        assert appels == attendu
    # Fermeture (changement de page) : la saisie en attente part une fois.
    appels.clear()
    champ.setProperty('text', 'Bureau')
    champ.setProperty('dirty', True)
    ouvrir(qapp, vue, 'son')
    assert appels.count(pref('link.deviceName', 'Bureau')) == 1


def test_delai_de_verrouillage(qapp, vue, bridge, appels):  # noqa: F811
    avant = bridge._state.get('settings', {})
    bridge._state['settings'] = dict(avant, lock={'enabled': True, 'hasPassword': True, 'idleSeconds': 45})
    bridge.settingsChanged.emit()
    try:
        ouvrir(qapp, vue, 'lockIdle')
        champ = chercher(vue, 'lockSeconds')
        appels.clear()
        champ.setProperty('dirty', True)
        chercher(vue, 'lockSecondsField').setProperty('text', '5')
        QMetaObject.invokeMethod(champ, 'commit')
        QMetaObject.invokeMethod(champ, 'commit')
        assert appels == [('lockSettings', {'idleSeconds': 30})]
    finally:
        bridge._state['settings'] = avant
        bridge.settingsChanged.emit()


def test_accessoires(qapp, vue, appels):  # noqa: F811
    ouvrir(qapp, vue, 'accueil')
    appels.clear()
    ouvrir(qapp, vue, 'dockVisible')
    assert ('peripheralsRefresh', {}) in appels
    assert chercher(vue, 'peripheralEmpty').isVisible()


def test_aller_au_raccourci(qapp, vue):  # noqa: F811
    QMetaObject.invokeMethod(vue.rootObject(), 'openShortcutDialog', Q_ARG(str, 'panel'), Q_ARG(str, 'x'))
    pump(qapp)
    dialogue = next(w for w in QGuiApplication.allWindows() if w.metaObject().indexOfSignal('gotoShortcut(QString)') >= 0)
    QMetaObject.invokeMethod(dialogue, 'finish')
    dialogue.gotoShortcut.emit('lock')
    attendre(qapp, vue)
    assert racine(vue).property('current') == 'raccourcis' and a_l_ecran(vue, chercher(vue, 'shortcutRow-lock'))


def test_winjet_demande(qapp, vue, bridge):  # noqa: F811
    winjets = bridge.winjets
    liste = list(winjets.property('instances') or [])
    if not liste:
        pytest.skip('aucun Winjet dans le pont de test')
    cible = liste[-1]['id']
    winjets._pending = cible
    try:
        ouvrir(qapp, vue, 'winjets')
        ligne = next(i for i in items(vue.rootObject()) if i.property('instanceId') == cible)
        assert racine(vue).property('current') == 'bureau' and a_l_ecran(vue, ligne)
    finally:
        winjets._pending = ''


def test_libelles_de_l_audit():
    lire = lambda nom: (FRONT / 'qml' / 'settings' / 'v25' / nom).read_text(encoding='utf-8')
    assert 'qsTr("Chargement…")' in lire('PagePanneaux.qml')
    assert 'hint: page.about(modelData)' in lire('PageBureau.qml')
    assert 'livePreviewLabel' in lire('PageDock.qml') and 'Qt.alpha("black"' not in lire('Nav.qml')
    assert 'qsTr("vendredi' not in lire('PageVerrouillage.qml')


@pytest.mark.parametrize('nom', ('dockScale', 'uiScalePercent', 'iconSize', 'clipboardLimit', 'bookmarksIconSize', 'socialVolume',
                                 'frameThickness'))
def test_curseur_sans_valeur(qapp, vue, bridge, nom):  # noqa: F811
    ouvrir(qapp, vue, nom)
    textes = [str(i.property('text')) for i in items(vue.rootObject()) if i.isVisible() and i.property('text')]
    assert not [t for t in textes if re.match(r'(?i)nan\b|undefined', t)], textes


def test_bouton_de_dictee_a_la_taille_des_autres(qapp, vue, bridge):  # noqa: F811
    ouvrir(qapp, vue, 'son')
    assert chercher(vue, 'dictationKey').height() == pytest.approx(38 * bridge.uiScale, abs=2)


def activer(vue, nom):
    QMetaObject.invokeMethod(chercher(vue, nom), 'activate')


def test_navigateur_par_defaut_accepte(qapp, vue, appels):  # noqa: F811
    source = (FRONT.parent / 'backend' / 'Web' / 'BookmarksService.cs').read_text(encoding='utf-8')
    assert 'id.Length > 0 && !browsers.Any' in source
    ouvrir(qapp, vue, 'panneaux')
    appels.clear()
    activer(vue, 'resetButton')
    activer(vue, 'resetConfirm')
    assert ('bookmarksBrowser', {'id': ''}) in appels


def test_remise_telephone_garde_nom_et_dossier(qapp, vue, appels):  # noqa: F811
    ouvrir(qapp, vue, 'telephone')
    appels.clear()
    activer(vue, 'resetButton')
    activer(vue, 'resetConfirm')
    assert appels == [('linkSetEnabled', {'enabled': False})]


def test_annuler_le_style(qapp, vue, appels):  # noqa: F811
    ouvrir(qapp, vue, 'accueil')
    page = racine(vue).property('page')
    page.setProperty('styles', True)
    pump(qapp, 20)
    appels.clear()
    activer(vue, 'style-nuit')
    avant = racine(vue).property('styleBefore').toVariant()
    activer(vue, 'style-jour')
    assert racine(vue).property('styleBefore').toVariant() == avant
    QMetaObject.invokeMethod(racine(vue), 'go', Q_ARG(str, 'dock'))
    QMetaObject.invokeMethod(racine(vue), 'go', Q_ARG(str, 'accueil'))
    pump(qapp, 20)
    appels.clear()
    activer(vue, 'styleUndo')
    assert ('preference', {'key': 'glassStyle', 'value': avant['glass']}) in appels
    assert not chercher(vue, 'styleUndo').isVisible()


def test_taille_en_attente_envoyee_au_depart(qapp, vue, appels):  # noqa: F811
    ouvrir(qapp, vue, 'apparence')
    appels.clear()
    QMetaObject.invokeMethod(racine(vue), 'go', Q_ARG(str, 'dock'))
    pump(qapp, 20)
    assert not [a for a in appels if a[1].get('key') == 'uiScalePercent']
    ouvrir(qapp, vue, 'apparence')
    appels.clear()
    QMetaObject.invokeMethod(chercher(vue, 'uiScalePercentSlider'), 'moved', Q_ARG(float, 120.0))
    QMetaObject.invokeMethod(racine(vue), 'go', Q_ARG(str, 'dock'))
    pump(qapp, 20)
    assert appels.count(pref('uiScalePercent', 120)) == 1


def test_favoris_avec_leur_icone(qapp, vue, bridge):  # noqa: F811
    avant = getattr(bridge, '_bm_items', [])
    icone = QUrl.fromLocalFile(str(FRONT / 'assets' / 'winlestia-mark.png')).toString()
    bridge._bm_items = [{'id': '1', 'title': 'Site', 'url': 'https://a.fr', 'icon': icone},
                         {'id': '2', 'title': '', 'url': 'https://www.bleu.fr', 'icon': ''},
                         {'id': '3', 'title': 'Dossier', 'folder': True}]
    bridge.bookmarksChanged.emit()
    try:
        ouvrir(qapp, vue, 'panneaux')
        pump(qapp, 60)
        carte = chercher(vue, 'bookmarksCard')
        images = [i for i in items(carte) if i.objectName() == 'tileImage']
        lettres = [i for i in items(carte) if i.objectName() == 'tileLetter']
        assert [i.isVisible() for i in images] == [True, False, False]
        assert [i.isVisible() for i in lettres] == [False, True, False]
        assert lettres[1].property('text') == 'B'
    finally:
        bridge._bm_items = avant
        bridge.bookmarksChanged.emit()


def test_clic_juste_apres_la_molette(qapp, vue):  # noqa: F811
    from PySide6.QtCore import QPoint, QPointF, Qt
    from PySide6.QtGui import QWheelEvent

    vue.resize(1100, 380)
    ouvrir(qapp, vue, 'systeme')
    flick, tete = chercher(vue, 'v25Scroll'), chercher(vue, 'advancedToggle')
    assert flick.property('contentHeight') > flick.height()
    milieu = QPointF(vue.width() * 0.7, vue.height() / 2)
    for _ in range(12):
        QGuiApplication.sendEvent(vue, QWheelEvent(milieu, milieu, QPoint(), QPoint(0, -120), Qt.NoButton, Qt.NoModifier,
                                                   Qt.NoScrollPhase, False))
    QTest.qWait(30)
    assert flick.property('moving') is False
    for _ in range(20):
        QTest.qWait(20)
    assert flick.property('contentY') > 0
    # Un dernier cran, puis le clic aussitôt : avec l’élan de Flickable il était perdu.
    QGuiApplication.sendEvent(vue, QWheelEvent(milieu, milieu, QPoint(), QPoint(0, -120), Qt.NoButton, Qt.NoModifier,
                                               Qt.NoScrollPhase, False))
    ouvert = tete.parentItem().property('open')
    centre = tete.mapToScene(QPointF(tete.width() / 2, tete.height() / 2)).toPoint()
    QTest.mouseClick(vue, Qt.LeftButton, Qt.NoModifier, centre)
    assert tete.parentItem().property('open') is not ouvert
    # Ce qui vient de s’ouvrir monte à l’écran au lieu de rester sous le bord.
    for _ in range(20):
        vue.grabWindow()
        pump(qapp, 5)
        QTest.qWait(20)
    bas = tete.parentItem().mapToScene(QPointF(0, tete.parentItem().height())).y()
    haut = tete.mapToScene(QPointF(0, 0)).y()
    assert haut < 60 or bas <= vue.height()
    tete.parentItem().setProperty('open', False)
    vue.resize(1360, 880)
    pump(qapp, 5)
