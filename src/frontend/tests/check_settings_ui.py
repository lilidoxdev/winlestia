# Vérification hors écran des réglages (ShellPreferences + qml/settings/v25).
# Charge sans aucun avertissement QML, visite chaque page en 1280x800 et 640x720 en fr/en/es (un PNG par page),
# vérifie que chaque entrée de SettingsIndex a une ligne vivante sur sa page, et qu'une recherche navigue.
# Usage: python check_settings_ui.py [OUT_DIR]
# Données jetables, avant tout import du frontend (-I retire le dossier du script de sys.path).
import os as _os, sys as _sys  # noqa: E401
_sys.path.insert(0, _os.path.dirname(_os.path.abspath(__file__)))
import _isolate  # noqa: E402,F401
import os, sys, json, tempfile, traceback

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
os.environ.setdefault('WINLESTIA_DATA_DIR', tempfile.mkdtemp(prefix='wl-settings-'))
from pathlib import Path
from types import SimpleNamespace

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from PySide6.QtCore import QTimer, QUrl, QObject, QMetaObject, qInstallMessageHandler
from PySide6.QtGui import QFontDatabase
from PySide6.QtWidgets import QApplication
from PySide6.QtQml import QQmlApplicationEngine
from PySide6.QtQuick import QQuickItem
from PySide6.QtTest import QTest
from quitter import quitter  # noqa: E402
from PySide6.QtCore import Qt
import app_state
from frontend import Bridge, ROOT
from localization import Translator
import faulthandler

faulthandler.dump_traceback_later(int(os.environ.get('WL_DUMP', '0')) or 10**6, exit=True)
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else None
app = QApplication([])
app.setQuitOnLastWindowClosed(False)
issues = []
checks = {}
missing = []
qInstallMessageHandler(
    lambda kind, context, message: (
        issues.append(message)
        if int(kind) in (1, 2, 3) and 'QFontDatabase' not in message and 'window masks' not in message
        else None
    )
)
for font in (ROOT / 'assets/fonts').glob('*.ttf'):
    QFontDatabase.addApplicationFont(str(font))
app_state.TRANSLATOR = Translator(tempfile.mkdtemp(prefix="wl-lang-"))
# Mirrors ShortcutCatalog.cs (ShortcutManager.List) exactly: same ids, groups, labels, defaults, reasons.
SHORTCUTS = [
    {
        'id': 'dashboard',
        'group': 'Shell',
        'label': 'Ouvrir le tableau de bord',
        'combo': 'Ctrl+F1',
        'defaultCombo': 'Ctrl+F1',
        'configurable': True,
        'reason': '',
        'scope': 'global',
        'active': True,
    },
    {
        'id': 'dashboardFixed',
        'group': 'Shell',
        'label': 'Tableau de bord (secours)',
        'combo': 'Ctrl+Alt+Espace',
        'defaultCombo': 'Ctrl+Alt+Espace',
        'configurable': False,
        'reason': 'Raccourci de secours fixe : il ouvre toujours le tableau de bord, même si l’autre raccourci est réassigné.',
        'scope': 'global',
        'active': True,
    },
    {
        'id': 'settings',
        'group': 'Shell',
        'label': 'Ouvrir les paramètres',
        'combo': 'Win+Alt+S',
        'defaultCombo': 'Win+Alt+S',
        'configurable': True,
        'reason': '',
        'scope': 'global',
        'active': True,
    },
    {
        'id': 'palette',
        'group': 'Shell',
        'label': 'Commande rapide',
        'combo': 'Ctrl+F2',
        'defaultCombo': 'Ctrl+F2',
        'configurable': True,
        'reason': '',
        'scope': 'global',
        'active': True,
    },
    {
        'id': 'wallpaper',
        'group': 'Apparence',
        'label': 'Changer de fond d’écran',
        'combo': 'Win+Alt+W',
        'defaultCombo': 'Win+Alt+W',
        'configurable': True,
        'reason': '',
        'scope': 'global',
        'active': True,
    },
    {
        'id': 'capture',
        'group': 'Outils',
        'label': 'Capturer l’écran',
        'combo': 'Ctrl+F3',
        'defaultCombo': 'Ctrl+F3',
        'configurable': True,
        'reason': '',
        'scope': 'global',
        'active': True,
    },
    {
        'id': 'pin',
        'group': 'Outils',
        'label': 'Épingler au premier plan',
        'combo': 'Ctrl+F8',
        'defaultCombo': 'Ctrl+F8',
        'configurable': True,
        'reason': '',
        'scope': 'global',
        'active': True,
    },
    {
        'id': 'dictation',
        'group': 'Outils',
        'label': 'Dictée (touche maintenue)',
        'combo': 'AltGr',
        'defaultCombo': '',
        'configurable': False,
        'reason': 'Se règle dans Son et médias › Dictée (touche maintenue).',
        'scope': 'global',
        'active': True,
    },
    {
        'id': 'rescue',
        'group': 'Secours',
        'label': 'Restaurer le bureau',
        'combo': 'Ctrl+Alt+Backspace',
        'defaultCombo': 'Ctrl+Alt+Backspace',
        'configurable': False,
        'reason': 'Réservé à la restauration du bureau : il doit fonctionner même si Winlestia ne répond plus.',
        'scope': 'global',
        'active': True,
    },
    {
        'id': 'tileFocus',
        'group': 'Disposition automatique',
        'label': 'Passer le focus à la fenêtre voisine',
        'combo': 'Ctrl+Alt+Flèches',
        'defaultCombo': 'Ctrl+Alt+Flèches',
        'configurable': False,
        'reason': 'Fixe pour l’instant ; actif uniquement quand la disposition automatique est activée.',
        'scope': 'tiling',
        'active': True,
    },
    {
        'id': 'tileSwap',
        'group': 'Disposition automatique',
        'label': 'Échanger avec la fenêtre voisine',
        'combo': 'Ctrl+Alt+Maj+Flèches',
        'defaultCombo': 'Ctrl+Alt+Maj+Flèches',
        'configurable': False,
        'reason': 'Fixe pour l’instant ; actif uniquement quand la disposition automatique est activée.',
        'scope': 'tiling',
        'active': True,
    },
    {
        'id': 'tileFloat',
        'group': 'Disposition automatique',
        'label': 'Basculer la fenêtre en flottant',
        'combo': 'Ctrl+Alt+Maj+F',
        'defaultCombo': 'Ctrl+Alt+Maj+F',
        'configurable': False,
        'reason': 'Fixe pour l’instant ; actif uniquement quand la disposition automatique est activée.',
        'scope': 'tiling',
        'active': True,
    },
    {
        'id': 'tileGrow',
        'group': 'Disposition automatique',
        'label': 'Agrandir la zone de la fenêtre',
        'combo': 'Ctrl+Alt+Maj+Plus',
        'defaultCombo': 'Ctrl+Alt+Maj+Plus',
        'configurable': False,
        'reason': 'Fixe pour l’instant ; actif uniquement quand la disposition automatique est activée.',
        'scope': 'tiling',
        'active': True,
    },
    {
        'id': 'tileShrink',
        'group': 'Disposition automatique',
        'label': 'Réduire la zone de la fenêtre',
        'combo': 'Ctrl+Alt+Maj+Moins',
        'defaultCombo': 'Ctrl+Alt+Maj+Moins',
        'configurable': False,
        'reason': 'Fixe pour l’instant ; actif uniquement quand la disposition automatique est activée.',
        'scope': 'tiling',
        'active': True,
    },
    {
        'id': 'tileExclude',
        'group': 'Disposition automatique',
        'label': 'Exclure l’application de la disposition',
        'combo': 'Ctrl+Alt+Maj+X',
        'defaultCombo': 'Ctrl+Alt+Maj+X',
        'configurable': False,
        'reason': 'Fixe pour l’instant ; actif uniquement quand la disposition automatique est activée.',
        'scope': 'tiling',
        'active': True,
    },
]
NETS = [
    {'id': 'whatsapp', 'name': 'WhatsApp', 'enabled': True, 'connected': True, 'muted': False, 'busy': False},
    {'id': 'discord', 'name': 'Discord', 'enabled': True, 'connected': False, 'muted': True, 'busy': False},
    {'id': 'telegram', 'name': 'Telegram', 'enabled': False, 'connected': False, 'muted': False, 'busy': False},
]
bridge = Bridge(SimpleNamespace(pipe='WinLestiaSettingsUiTest', backend_pid=0, preview=True))
bridge.pointer.stop()
bridge.city = ''
bridge.update_state(
    {
        'state': {
            'settings': {
                'themeMode': 'auto',
                'motionScale': 1,
                'autoTile': True,
                'tileExclusions': ['notepad.exe', 'calc.exe'],
                'clipboardHistory': True,
                'clipboardLimit': 30,
                'dictationEnabled': True,
                'dockVisible': True,
                'iconSize': 56,
                'shortcuts': SHORTCUTS,
                'shortcutStatus': {'nonce': 0, 'id': '', 'ok': True, 'message': '', 'conflictId': ''},
            },
            'social': {'networks': NETS, 'sound': True, 'volume': 60},
            'bookmarks': {
                'browser': 'edge',
                'browsers': [
                    {'id': 'edge', 'name': 'Microsoft Edge', 'installed': True, 'isDefault': True},
                    {'id': 'chrome', 'name': 'Chrome', 'installed': True, 'isDefault': False},
                ],
                'hiddenCount': 2,
            },
        }
    }
)
HARNESS = b'''import QtQuick
import QtQuick.Window
import "settings"
Window{
 property alias prefs:prefs
 property string target:""
 property var entryIds:SettingsIndex.entries.map(e=>({id:e.id,page:e.page,rows:[].concat(e.row)}))
 onTargetChanged:if(target!=="")prefs.openSection(target)
 color:"#222";visible:true
 ShellPreferences{id:prefs;anchors.fill:parent;anchors.margins:16}
}'''
PAGES = ('accueil', 'apparence', 'dock', 'panneaux', 'ia', 'bureau', 'fenetres', 'raccourcis', 'son', 'notifications', 'telephone',
         'verrouillage', 'systeme')


def items(item):
    yield item
    for c in item.childItems():
        yield from items(c)


def build(w, h):
    e = QQmlApplicationEngine()
    e.addImportPath(str(ROOT / 'qml'))
    e.rootContext().setContextProperty('Bridge', bridge)
    bridge.engine = e
    e.loadData(
        HARNESS.replace(b'color:"#222"', b'width:%d;height:%d;color:"#222"' % (w, h)),
        QUrl.fromLocalFile(str(ROOT / 'qml' / 'SettingsHarness.qml')),
    )
    return e


def find(root, name):
    return next((i for i in items(root.contentItem()) if i.objectName() == name), None)


def settings(root):
    return next(i for i in items(root.contentItem()) if i.metaObject().className().startswith('SettingsRoot'))


def go(root, name):
    # Repart d'une page neuve (réglages avancés fermés), puis suit le lien.
    root.setProperty('target', '')
    root.setProperty('target', 'accueil')
    root.setProperty('target', name)


def texts(item):
    return [str(i.property('text')) for i in items(item) if i.isVisible() and i.property('text')]


def on_screen(root, name):
    row = find(root, name)
    if row is None or not row.isVisible() or row.height() <= 0:
        return False
    y = row.mapToScene(row.boundingRect().topLeft()).y()
    return -2 <= y < root.height() - 8


def run():
    for lang in ('fr', 'en', 'es'):
        app_state.TRANSLATOR.select(lang)
        for w, h in ((1280, 800), (640, 720)):
            e = build(w, h)
            root = e.rootObjects()[0] if e.rootObjects() else None
            checks[f'{lang}:{w}:loads'] = root is not None
            if root is None:
                continue
            root.resize(w, h)
            yield 700
            # PySide se bloque quand un QTranslator Python est appelé depuis les threads du chargeur QML pendant que loadData bloque :
            # compiler d'abord chaque page sans traducteur, puis installer le traducteur et retraduire sur le thread principal.
            for page in PAGES:
                go(root, page)
                yield 350
            app.installTranslator(app_state.TRANSLATOR)
            e.retranslate()
            go(root, 'accueil')
            yield 300
            for page in PAGES:
                go(root, page)
                yield 700
                checks[f'{lang}:{w}:{page}'] = settings(root).property('current') == page
                if OUT:
                    OUT.mkdir(parents=True, exist_ok=True)
                    root.grabWindow().save(str(OUT / f'settings-{lang}-{w}x{h}-{page}.png'))
            if lang == 'fr' and w == 1280:
                entries = root.property('entryIds')
                entries = entries.toVariant() if hasattr(entries, 'toVariant') else entries
                # Sans « Compagnons » dans ce banc, sa carte est masquée : présents/absents
                # sont vérifiés par tests/test_reglages_branches.py.
                for entry in (x for x in entries if not x['id'].startswith('compagnons')):
                    go(root, entry['id'])
                    yield 900
                    if settings(root).property('current') != entry['page'] or not any(on_screen(root, n) for n in entry['rows']):
                        missing.append(entry['id'])
                checks['everyIndexEntryHasRow'] = len(entries) > 75 and not missing
                # Recherche : saisir, Entrée sur le premier résultat, la page doit changer.
                go(root, 'accueil')
                yield 600
                search = find(root, 'navSearch')
                QMetaObject.invokeMethod(search, 'forceActiveFocus')
                yield 200
                search.setProperty('text', 'taskbar')
                yield 500
                results = [i for i in items(root.contentItem()) if i.objectName().startswith('navResult-')]
                checks['search:hasResults'] = bool(results)
                QTest.keyClick(root, Qt.Key_Return)
                yield 900
                checks['search:navigatedToDock'] = settings(root).property('current') == 'dock'
                search.setProperty('text', 'zzzzqq')
                yield 400
                checks['search:noHitsEmpty'] = not any(
                    i.objectName().startswith(('navResult-', 'nav-')) and i.isVisible() for i in items(root.contentItem()))
                search.setProperty('text', '')
                yield 300
                # Mise à jour refusée : chaque raison a son message et un bouton vers la page des versions.
                go(root, 'systeme')
                yield 600
                base = bridge.settings
                base = dict(base.toVariant() if hasattr(base, 'toVariant') else base)
                for reason, words in (
                    ('unsigned', 'non signé'),
                    ('signature', 'Signature'),
                    ('digest', 'différent'),
                    ('download', 'Téléchargement'),
                    ('', 'connexion'),
                ):
                    state = {'status': 'error', 'version': '9.9.9', 'installing': False, 'reason': reason}
                    bridge.update_state({'state': {'settings': dict(base, update=state)}})
                    yield 250
                    button = find(root, 'releasePage')
                    checks[f'update:{reason or "check"}:message'] = any(words in t for t in texts(root.contentItem()))
                    checks[f'update:{reason or "check"}:releaseButton'] = button is not None and button.isVisible() == bool(reason)
                bridge.update_state({'state': {'settings': base}})
                yield 250
                # Chaque raccourci a sa rangée : bouton actif s'il est modifiable, sinon la raison est affichée.
                go(root, 'raccourcis')
                yield 600
                find(root, 'advancedToggle').parentItem().setProperty('open', True)
                yield 900
                rows = 0
                for x in SHORTCUTS:
                    row = find(root, 'shortcutRow-' + x['id']) or find(root, 'extra-' + x['id'])
                    rows += row is not None and row.isVisible()
                    button = find(root, 'edit-' + x['id'])
                    if x['configurable']:
                        checks[f"shortcuts:{x['id']}:hasModifier"] = button is not None and button.isEnabled()
                    else:
                        checks[f"shortcuts:{x['id']}:noModifierShowsReason"] = (
                            (button is None or not button.isEnabled()) and row is not None and x['reason'] in texts(row))
                checks['shortcuts:settingsCombo'] = any(
                    x['id'] == 'settings' and x['combo'] == 'Win+Alt+S' for x in SHORTCUTS
                )
                checks['shortcuts:all15Rows'] = rows == len(SHORTCUTS) == 15
            root.close()
            app.removeTranslator(app_state.TRANSLATOR)
            e.deleteLater()
            yield 200
    checks['noQmlWarnings'] = not issues
    ok = all(checks.values())
    print(json.dumps({'checks': {k: v for k, v in checks.items() if not v}, 'count': len(checks), 'missing': missing[:12],
                      'issues': issues[:10], 'allPassed': ok}), flush=True)
    bridge.stop()
    quitter(0 if ok else 1)


gen = run()


def drive():
    try:
        d = next(gen)
    except StopIteration:
        return
    except Exception:
        # Sans cela la boucle Qt continuerait sans fin après une erreur.
        traceback.print_exc()
        app.exit(1)
        return
    QTimer.singleShot(d, drive)


QTimer.singleShot(300, drive)
sys.exit(app.exec())
