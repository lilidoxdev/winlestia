"""Réglages 2.5 (qml/settings/v25) : chargement sans avertissement, écriture des préférences, remise par défaut, débordements."""
import json
import re

import pytest

from test_qml_runtime import FRONT, bridge, messages, pump, qapp  # noqa: F401  (fixtures)

from PySide6.QtCore import QMetaObject, QPointF, QTranslator, QUrl, Q_ARG
from PySide6.QtQuick import QQuickView

PAGES = ('accueil', 'apparence', 'dock', 'panneaux', 'ia', 'bureau', 'fenetres', 'raccourcis', 'son', 'notifications', 'telephone',
         'verrouillage', 'systeme')
INTERDIT = ('lockSetPassword', 'linkUnpair', 'socialLogout', 'socialEnable', 'musicClearHistory', 'bookmarksHide',
            'bookmarksDeleteInBrowser', 'bookmarksUnhideAll', 'sensorsRemove', 'explorerRestore')


@pytest.fixture(scope='module')
def vue(qapp, bridge, messages):  # noqa: F811
    view = QQuickView()
    view.engine().addImportPath(str(FRONT / 'qml'))
    view.rootContext().setContextProperty('Bridge', bridge)
    view.setResizeMode(QQuickView.SizeRootObjectToView)
    view.resize(1440, 960)
    view.setSource(QUrl.fromLocalFile(str(FRONT / 'qml' / 'settings' / 'v25' / 'SettingsRoot.qml')))
    view.show()
    pump(qapp)
    assert view.rootObject() is not None, [e.toString() for e in view.errors()]
    yield view
    view.setSource(QUrl())
    view.deleteLater()
    pump(qapp)


@pytest.fixture
def appels(bridge):  # noqa: F811
    journal = []
    original = bridge.action
    bridge.action = lambda name, args=None: journal.append((name, args.toVariant() if hasattr(args, 'toVariant') else args))
    yield journal
    bridge.action = original


def items(item):
    yield item
    for child in item.childItems():
        yield from items(child)


def aller(qapp, view, page):  # noqa: F811
    QMetaObject.invokeMethod(view.rootObject(), 'go', Q_ARG(str, page))
    pump(qapp, 20)


def trouver(view, nom):
    for item in items(view.rootObject()):
        if item.objectName() == nom:
            return item
    raise AssertionError(f'introuvable : {nom}')


def avertissements(messages, depuis):  # noqa: F811
    return [m for k, m in messages[depuis:] if k >= 1]


@pytest.mark.parametrize('page', PAGES)
def test_page_sans_avertissement(qapp, vue, messages, page):  # noqa: F811
    debut = len(messages)
    aller(qapp, vue, page)
    for item in list(items(vue.rootObject())):
        if item.objectName() == 'advancedToggle':
            QMetaObject.invokeMethod(item, 'activate')
    pump(qapp, 20)
    assert not avertissements(messages, debut), avertissements(messages, debut)[:8]


def pref(key, value):
    if value is None:
        return ('preference', {'key': key})
    return ('preference', {'key': key, 'enabled' if isinstance(value, bool) else 'value': value})


INTERRUPTEURS = {
    'panneaux': ('bookmarksRailVisible', 'socialRailVisible', 'hoverTabs', 'autoCloseOnLeave'),
    'bureau': ('desktopLogo', 'desktopIndicator'),
    'fenetres': ('quietFullscreen',),
    'son': ('osd', 'pill', 'lyrics', 'dictationEnabled'),
    'systeme': ('autostart', 'filesDefaultHandler', 'filesPreload', 'explorerTheme', 'clipboardHistory', 'clipboardImages'),
}


@pytest.mark.parametrize('page', INTERRUPTEURS)
def test_interrupteurs(qapp, vue, appels, page):  # noqa: F811
    aller(qapp, vue, page)
    for key in INTERRUPTEURS[page]:
        for value in (True, False):
            appels.clear()
            QMetaObject.invokeMethod(trouver(vue, key), 'toggled', Q_ARG(bool, value))
            assert appels == [pref(key, value)], key


def test_interrupteurs_hors_preference(qapp, vue, appels):  # noqa: F811
    for page, nom, attendu in (('son', 'musicEnabled', pref('music.enabled', True)),
                               ('notifications', 'socialGlobalMute', ('socialGlobalMute', {'muted': True})),
                               ('notifications', 'socialSound', ('socialSound', {'enabled': True})),
                               ('telephone', 'linkEnabled', ('linkSetEnabled', {'enabled': True}))):
        aller(qapp, vue, page)
        appels.clear()
        QMetaObject.invokeMethod(trouver(vue, nom), 'toggled', Q_ARG(bool, True))
        assert appels == [attendu], nom


CHOIX = (
    ('apparence', 'glass-givre', [pref('glassStyle', 'givre')]),
    ('dock', 'dock-hide', [pref('dockAutoHide', True)]),
    ('dock', 'dock-float', [pref('dockAutoHide', False), pref('dockFloating', True)]),
    ('dock', 'dock-set', [pref('dockAutoHide', False), pref('dockFloating', False)]),
    ('fenetres', 'place-tiled', [pref('autoTile', True)]),
    ('fenetres', 'outline-none', [pref('accentBorders', False)]),
    ('fenetres', 'outline-active', [pref('accentBorders', True), pref('activeBorderOnly', True)]),
    ('raccourcis', 'winKey-dock', [pref('winKeyTarget', 'dock')]),
    ('son', 'musicService-audd', [pref('music.service', 'audd')]),
    ('systeme', 'taskbar-visible', [pref('replaceTaskbar', False)]),
)


@pytest.mark.parametrize('page,nom,attendu', CHOIX)
def test_choix(qapp, vue, appels, page, nom, attendu):  # noqa: F811
    aller(qapp, vue, page)
    appels.clear()
    QMetaObject.invokeMethod(trouver(vue, nom), 'activate')
    assert appels == attendu


CURSEURS = (
    ('dock', 'dockScale', 125, pref('dockScale', 125)),
    ('panneaux', 'topActivationMargin', 6, pref('topActivationMargin', 6)),
    ('panneaux', 'bookmarksIconSize', 56, pref('bookmarksIconSize', 56)),
    ('fenetres', 'iconSize', 64, pref('iconSize', 64)),
    ('systeme', 'clipboardLimit', 40, pref('clipboardLimit', 40)),
    ('notifications', 'socialVolume', 35, ('socialVolume', {'value': 35})),
)


@pytest.mark.parametrize('page,nom,valeur,attendu', CURSEURS)
def test_curseurs(qapp, vue, appels, page, nom, valeur, attendu):  # noqa: F811
    aller(qapp, vue, page)
    appels.clear()
    QMetaObject.invokeMethod(trouver(vue, nom), 'moved', Q_ARG('double', valeur))
    assert appels == [attendu]


# Valeurs de src/backend/Core/Preferences.cs.
DEFAUTS = {
    'apparence': dict(uiScalePercent=100, glassStyle='profond', glassOpacity=.95, customGlassOpacity=.12, motion=1, screenFrame=True,
                      frameThickness=16, reducedEffects=None),
    'dock': dict(dockVisible=True, replaceTaskbar=True, dockAutoHide=True, dockFloating=False, dockScale=100, peripheralBattery=True),
    'panneaux': dict(bookmarksRailVisible=True, socialRailVisible=True, topActivationMargin=2, hoverTabs=True,
                     autoCloseOnLeave=True, bookmarksIconSize=48, socialBackground=True),
    'bureau': dict(desktopLogo=False, desktopIndicator=True),
    'fenetres': dict(autoTile=False, accentBorders=True, activeBorderOnly=False, quietFullscreen=True, iconSize=56),
    'raccourcis': dict(winKeyTarget='palette', altTab=True),
    'son': {'osd': True, 'pill': True, 'lyrics': True, 'music.enabled': True, 'music.service': 'shazam',
            'dictationEnabled': False, 'dictationKey': 165},
    'telephone': {},
    'notifications': {}, 'verrouillage': {},
}


@pytest.mark.parametrize('page', DEFAUTS)
def test_remise_par_defaut(qapp, vue, appels, page):  # noqa: F811
    aller(qapp, vue, page)
    appels.clear()
    QMetaObject.invokeMethod(trouver(vue, 'resetButton'), 'activate')
    QMetaObject.invokeMethod(trouver(vue, 'resetCancel'), 'activate')
    assert appels == []
    QMetaObject.invokeMethod(trouver(vue, 'resetButton'), 'activate')
    QMetaObject.invokeMethod(trouver(vue, 'resetConfirm'), 'activate')
    prefs = {a['key']: a.get('enabled', a.get('value')) for n, a in appels if n == 'preference'}
    assert prefs == DEFAUTS[page]
    assert not [n for n, _ in appels if n in INTERDIT or n.startswith('winjet')]
    assert not [a for n, a in appels if n == 'preference' and a['key'] in ('music.auddKey', 'tileExclusionRemove')]


class Long(QTranslator):
    """Pseudo-traduction : chaque texte est allongé de 40 %, comme le russe par rapport au français."""

    def translate(self, context, source, disambiguation=None, n=-1):
        return source + ' ' + 'ж' * max(2, int(len(source) * .4))


def debordements(view):
    root = view.rootObject()
    fautes_ = []

    def visiter(item):
        if not item.isVisible() or item.opacity() == 0:
            return
        gauche = item.mapToItem(root, QPointF(0, 0)).x()
        droite = item.mapToItem(root, QPointF(item.width(), 0)).x()
        if item.width() > 0 and (droite > root.width() + 1.5 or gauche < -1.5):
            fautes_.append((item.metaObject().className(), item.objectName(), item.property('text'), round(gauche), round(droite)))
            return
        # Un aperçu rogné (`clip`) peut dessiner hors de son cadre ; son contenu n'est pas examiné.
        if item.clip() and item.objectName() != 'v25Scroll':
            return
        for child in item.childItems():
            visiter(child)

    visiter(root)
    return fautes_


def coupes(view):
    """Textes visibles tronqués (« … ») : aucun bouton ni libellé ne doit l'être."""
    return [('coupé', i.property('text')) for i in items(view.rootObject())
            if i.isVisible() and i.property('truncated') is True and 'ж' in str(i.property('text'))]


@pytest.mark.parametrize('largeur,hauteur,echelle', ((900, 600, 60), (900, 600, 100), (900, 600, 200), (1440, 960, 60),
                                                     (1440, 960, 100),
                                                     (1440, 960, 200)))
def test_rien_ne_depasse(qapp, vue, bridge, largeur, hauteur, echelle):  # noqa: F811
    long = Long()
    qapp.installTranslator(long)
    vue.engine().retranslate()
    # Échelle imposée directement (l'application la borne elle-même) pour couvrir toute la plage demandée, 0,6 à 2.
    avant = bridge._ui_scale
    bridge._ui_scale = echelle / 100
    bridge.uiScaleChanged.emit()
    vue.resize(largeur, hauteur)
    try:
        aller(qapp, vue, 'fenetres')
        assert bridge.uiScale == pytest.approx(echelle / 100, rel=.05)
        assert any('ж' in str(i.property('text') or '') for i in items(vue.rootObject()))
        trouve = {}
        for page in PAGES:
            aller(qapp, vue, page)
            for item in list(items(vue.rootObject())):
                if item.objectName() == 'advancedToggle':
                    QMetaObject.invokeMethod(item, 'activate')
            pump(qapp, 20)
            # Sans image rendue, les mises en page rendues visibles ne sont pas recalculées hors écran.
            vue.grabWindow()
            pump(qapp, 20)
            fautes_ = debordements(vue) + coupes(vue)
            if fautes_:
                trouve[page] = fautes_[:4]
        assert not trouve, trouve
    finally:
        qapp.removeTranslator(long)
        bridge._ui_scale = avant
        bridge.uiScaleChanged.emit()
        vue.resize(1440, 960)
        vue.engine().retranslate()


RACINE = FRONT.parents[1]


def test_chaque_reglage_a_une_place():
    index = (FRONT / 'qml' / 'settings' / 'SettingsIndex.qml').read_text(encoding='utf-8')
    ids = re.findall(r'\bid: "(\w+)",\s*page:', index)
    lignes = (RACINE / 'docs' / 'reglages-2.5.md').read_text(encoding='utf-8').splitlines()
    places = {mot for ligne in lignes if ligne.startswith('| ') for mot in re.findall(r'\w+', ligne.split('|')[1])}
    assert len(ids) > 50
    assert not [i for i in ids if i not in places]


def test_textes_traduits_en_quatre_langues():
    litteral = r'"(?:[^"\\]|\\.)*"'
    textes = set()
    dossier = FRONT / 'qml' / 'settings' / 'v25'
    for fichier in (*dossier.glob('*.qml'), *dossier.glob('*.js')):
        source = fichier.read_text(encoding='utf-8')
        for m in re.finditer(rf'qsTr\(\s*({litteral}(?:\s*\+\s*{litteral})*)\s*[,)]', source):
            textes.add(''.join(json.loads(x.replace("\\'", "'")) for x in re.findall(litteral, m.group(1))))
    langues = json.loads((RACINE / 'docs' / 'reglages-2.5-i18n.json').read_text(encoding='utf-8'))
    assert len(textes) > 200
    for langue in ('fr', 'en', 'es', 'ru'):
        assert not sorted(t for t in textes if not langues[langue].get(t)), langue
