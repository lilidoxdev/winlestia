"""Scène de la visite guidée, chargée hors écran avec des surfaces simulées : parcours complet, placement, garde-fous."""
import os
import subprocess
import sys
from pathlib import Path

FRONT = Path(__file__).resolve().parents[1] / 'src' / 'frontend'

SCRIPT = r'''
import sys
from types import SimpleNamespace
front, shots = sys.argv[1], sys.argv[2]
sys.path.insert(0, front)
sys.path.insert(0, front + '/tests')
from PySide6.QtCore import Property, QObject, QPointF, Qt, QUrl, Slot
from PySide6.QtQml import QQmlApplicationEngine, QQmlComponent, QQmlExpression
from PySide6.QtQuick import QQuickItem
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication
import app_state, tempfile
from localization import Translator
import localization
localization.windows_language = lambda: 'fr'
app = QApplication([])
app_state.TRANSLATOR = Translator(tempfile.mkdtemp())
app.installTranslator(app_state.TRANSLATOR)
from frontend import Bridge, ROOT

calls = []
state = {'alt': False, 'quiet': False, 'sides': [], 'origin': 'C:/w/0.jpg', 'provider': 'Windows'}

class Spy(Bridge):
    wallpaperInfo = Property('QVariantMap', lambda s: {'provider': state['provider'], 'source': 'fond.jpg'},
                             notify=Bridge.settingsChanged)
    @Slot(str, result='QVariantList')
    def wallpaperChoices(self, query):
        return [{'path': f'C:/w/{i}.jpg', 'name': f'Fond {i}', 'origin': 'bundled', 'url': ''} for i in range(6)]
    @Slot()
    def refreshWallpapers(self): pass
    @Slot('QVariantList')
    def requestWallpaperThumbs(self, paths): pass
    @Slot(str)
    def setWallpaper(self, path): calls.append(('wallpaper', path))
    @Slot(QObject)
    def activateTutorial(self, window): calls.append(('activate',))
    @Slot(int)
    def openTab(self, index): calls.append(('openTab', index))
    @Slot(str)
    def navigate(self, mode): calls.append(('navigate', mode))
    @Slot()
    def closePanel(self):
        calls.append(('close',))
        for name, value in (('peek', False), ('panelOpen', False), ('extraOpen', False), ('panelHeight', 1), ('visible', False)):
            fakes['panel'].setProperty(name, value)
    @Slot(bool)
    def finishTutorial(self, done): calls.append(('finish', done))
    @Slot()
    def postponeTutorial(self): calls.append(('later',))
    @Slot(result=bool)
    def altPressed(self): return state['alt']
    @Slot(result=bool)
    def tutorialQuiet(self): return state['quiet']
    @Slot(result=str)
    def tutorialWallpaperOrigin(self): return state['origin']
    def tutorial_blocked_sides(self): return state['sides']

bridge = Spy(SimpleNamespace(pipe='WinLestiaTourTest', backend_pid=0, preview=True))
shortcuts = [{'id': 'palette', 'combo': 'Ctrl+F2', 'active': True}, {'id': 'overview', 'combo': 'Win+Alt+Tab', 'active': True},
             {'id': 'dashboard', 'combo': 'Ctrl+F1', 'active': True}]
bridge.update_state({'state': {'settings': {'motionScale': 0, 'winKeyTarget': 'none', 'shortcuts': shortcuts}}})
engine = QQmlApplicationEngine()
engine.addImportPath(str(ROOT / 'qml'))
engine.rootContext().setContextProperty('Bridge', bridge)
warnings = []
engine.warnings.connect(lambda errors: warnings.extend(e.toString() for e in errors))

def make(qml):
    component = QQmlComponent(engine)
    component.setData(b'import QtQuick\n' + qml, QUrl.fromLocalFile(str(ROOT / 'qml/probe.qml')))
    item = component.create()
    assert item is not None, component.errorString()
    item.setParent(app)  # sinon détruit par le ramasse-miettes pendant le test
    return item

fakes = {
    'panel': make(b'QtObject { property real x: 0; property real y: 0; property real width: 900; property real panelWidth: 700;'
                  b'property real panelHeight: 1; property bool visible: false; property bool peek: false; property bool panelOpen: false;'
                  b'property bool extraOpen: false; property string pageMode: "dashboard"; property int dashboardTab: 0;'
                  b'property bool warmRunning: false }'),
    'dock': make(b'QtObject { property real x: 0; property real y: 0; property real width: 600; property real height: 68;'
                 b'property bool visible: false; property bool shown: false; property bool menuOpen: false;'
                 b'property bool pointerInside: false }'),
    'social': make(b'QtObject { property real x: 0; property real y: 200; property real width: 300; property real bumpWidth: 64;'
                   b'property bool visible: false; property bool shown: false }'),
    'bookmarks': make(b'QtObject { property real x: 0; property real y: 200; property real width: 300; property real bumpWidth: 64;'
                      b'property bool visible: false; property bool shown: false }'),
    'overview': make(b'QtObject { property bool active: false }'),
}
component = QQmlComponent(engine, QUrl.fromLocalFile(str(ROOT / 'qml/Tutorial.qml')))
scene = component.createWithInitialProperties(fakes)
assert scene is not None, component.errorString()

def wait(ms=40):
    QTest.qWait(ms)

def prop(name):
    return scene.property(name)

def child(name, root=None):
    stack = [root or scene.contentItem()]
    while stack:
        item = stack.pop()
        if item.objectName() == name:
            return item
        stack.extend(item.childItems())
    return None

def js(code):
    expression = QQmlExpression(engine.rootContext(), scene, code)
    value = expression.evaluate()
    assert not expression.hasError(), expression.error().toString()
    value = value[0] if isinstance(value, tuple) else value
    return value.toVariant() if hasattr(value, 'toVariant') else value

def click(name):
    item = child(name)
    assert item is not None and item.isVisible(), name
    item.clicked.emit()
    wait()

def overlap(label):
    """Le bloc de texte (échelle comprise) ne recouvre ni le panneau ni les bords occupés, et tient dans la scène."""
    block = child('tutorialBlock')
    top = block.mapToScene(QPointF(0, 0))
    end = block.mapToScene(QPointF(block.width(), block.height()))
    box = (top.x(), top.y(), end.x(), end.y())
    w, h = scene.width(), scene.height()
    assert box[0] >= -1 and box[1] >= -1 and box[2] <= w + 1 and box[3] <= h + 1, (label, box, w, h)
    rect = prop('panelRect')
    if rect is not None:
        rect = rect.toRectF() if hasattr(rect, 'toRectF') else rect
        apart = box[2] <= rect.left() + 1 or box[0] >= rect.right() - 1 or box[1] >= rect.bottom() - 1 or box[3] <= rect.top() + 1
        assert apart, (label, box, rect)
    assert block.scale() > 0.5, (label, block.scale())

wait()
assert prop('stepId') == 'welcome' and calls.count(('activate',)) == 1
assert list(js('steps')) == ['welcome', 'dock', 'dashboard', 'bookmarks', 'social', 'search', 'windows', 'wallpaper', 'end']
click('tutorialPrimary')
panel, dock = fakes['panel'], fakes['dock']

assert prop('stepId') == 'dock' and not prop('won')
dock.setProperty('shown', True); dock.setProperty('visible', True); dock.setProperty('y', scene.height() - 80); wait()
assert prop('won') and prop('held') == 'dock'
dock.setProperty('menuOpen', True); wait()
assert prop('tried')
dock.setProperty('menuOpen', False); dock.setProperty('shown', False); dock.setProperty('visible', False)
click('tutorialPrimary')

# Rendu à blanc : aucune félicitation.
assert prop('stepId') == 'dashboard'
panel.setProperty('warmRunning', True); panel.setProperty('peek', True); panel.setProperty('visible', True); wait()
assert not prop('won')
panel.setProperty('peek', False); panel.setProperty('visible', False); panel.setProperty('warmRunning', False); wait()
assert not prop('won')

def open_panel(height, width=700):
    for name, value in (('visible', True), ('panelWidth', width), ('width', width), ('panelHeight', height),
                        ('x', (scene.width() - width) / 2)):
        panel.setProperty(name, value)

SIZES = ((1024, 576, 560, 330), (1280, 720, 700, 420), (1920, 1080, 880, 560), (3440, 1440, 1100, 700))
open_panel(400); panel.setProperty('peek', True); panel.setProperty('panelOpen', True); wait()
assert prop('won') and prop('held') == 'panel'
for w, h, pw, ph in SIZES:
    scene.setProperty('width', w); scene.setProperty('height', h); open_panel(ph, pw); wait(120)
    overlap(f'dashboard {w}x{h}')
    scene.grabWindow().save(f'{shots}/dashboard-{w}.png')
panel.setProperty('dashboardTab', 1); wait()
assert prop('tried')
# Un panneau qui s'ouvre ne déclenche ni nouvelle activation ni raise.
assert calls.count(('activate',)) == 1
scene.setProperty('width', 1280); scene.setProperty('height', 720)
scene.setProperty('appActive', True)
click('tutorialPrimary')
assert ('close',) in calls
assert calls.count(('activate',)) == 2  # reprise une fois, sur ce clic, après la fermeture du panneau

assert prop('stepId') == 'bookmarks'
overlap('bookmarks')
fakes['bookmarks'].setProperty('shown', True); wait()
assert prop('won')
fakes['bookmarks'].setProperty('shown', False)
click('tutorialPrimary')
assert prop('stepId') == 'social'
fakes['social'].setProperty('shown', True); wait()
assert prop('won')
fakes['social'].setProperty('shown', False)
click('tutorialPrimary')

# Recherche : raccourci réel, pas de touche Windows quand elle ouvre autre chose.
assert prop('stepId') == 'search' and list(js('keyNames')) == ['Ctrl', 'F2']
scene.grabWindow().save(f'{shots}/search.png')
panel.setProperty('pageMode', 'palette'); panel.setProperty('extraOpen', True); open_panel(520); wait()
assert prop('won')
bridge.query = 'chr'; bridge.searchChanged.emit(); wait()
assert prop('tried')
for w, h, pw, ph in SIZES:
    scene.setProperty('width', w); scene.setProperty('height', h); open_panel(ph, pw); wait(120)
    overlap(f'search {w}x{h}')
scene.setProperty('width', 1280); scene.setProperty('height', 720)
panel.setProperty('pageMode', 'dashboard')
click('tutorialPrimary')

assert prop('stepId') == 'windows'
fakes['overview'].setProperty('active', True); wait()
assert not prop('won')
fakes['overview'].setProperty('active', False); wait()
assert prop('won')
click('tutorialPrimary')

# Ambiance : le clic sur une vignette sélectionne seulement.
assert prop('stepId') == 'wallpaper'
wait(120)
scene.grabWindow().save(f'{shots}/wallpaper.png')
assert child('tutorialKeep').property('selected')
tile = child('tutorialWallpaper1')
tile.clicked.emit(); wait()
assert tile.property('selected') and not [c for c in calls if c[0] == 'wallpaper']
click('tutorialPrimary')
assert [c for c in calls if c[0] == 'wallpaper'] == [('wallpaper', 'C:/w/1.jpg')] and prop('stepId') == 'wallpaper'
# « Garder le mien » reste là et remet le fond d'origine.
child('tutorialKeep').clicked.emit(); wait()
assert child('tutorialKeep').isVisible()
click('tutorialPrimary')
assert calls[-1] == ('wallpaper', 'C:/w/0.jpg') and prop('stepId') == 'wallpaper'
# Origine impossible à remettre : la tuile disparaît après le changement.
scene.setProperty('origin', ''); wait()
assert not child('tutorialKeep').isVisible()
click('tutorialPrimary')
assert prop('stepId') == 'end'
wait(120)
scene.grabWindow().save(f'{shots}/end.png')

# « Essayer » et « Régler » : la scène s'efface sans terminer la visite, la pastille la ramène sur la même fiche.
from PySide6.QtGui import QGuiApplication
pill = next(w for w in QGuiApplication.allWindows() if w.objectName() == 'tutorialPill')
discover = child('tutorialDiscoverLoader').property('item')
for emit in (lambda: discover.launched.emit(), lambda: discover.settingsRequested.emit('apparence')):
    before = len([c for c in calls if c[0] == 'finish'])
    emit(); wait()
    assert not scene.isVisible() and pill.isVisible() and prop('stepId') == 'end'
    assert len([c for c in calls if c[0] == 'finish']) == before
    click_resume = child('tutorialResume', pill.contentItem())
    click_resume.clicked.emit(); wait()
    assert scene.isVisible() and not pill.isVisible() and prop('stepId') == 'end'
    assert child('tutorialDiscoverLoader').property('item') == discover

# Fonctions désactivées : étapes retirées, progression comprise.
bridge.update_state({'state': {'settings': {'motionScale': 0, 'dockVisible': False, 'bookmarksRailVisible': False,
                                            'socialRailVisible': False, 'shortcuts': shortcuts}}})
wait()
assert list(js('steps')) == ['welcome', 'dashboard', 'search', 'windows', 'wallpaper', 'end']
assert list(js('dots')) == ['dashboard', 'search', 'windows', 'wallpaper']
# Touche Windows réglée sur la recherche : c'est elle qu'on dessine.
js('go("search")'); wait()
assert list(js('keyNames')) == ['Win']

# « Montre-moi » de la vue des fenêtres : le signal est bien émis depuis QML.
events = []
bridge.shellEvent.connect(events.append)
js('go("windows")'); js('showMe()'); wait()
assert events == ['overview'], events

# Application étrangère devant : pastille après 400 ms seulement.
scene.setProperty('appActive', False)
js('if (active) away = false')
wait(100)
assert not prop('away')
QTest.keyClick(scene, Qt.Key_Escape); wait()
assert calls[-1] == ('finish', False)
def fresh():
    other = component.createWithInitialProperties(fakes)
    assert other is not None, component.errorString()
    wait()
    return other

# Bord partagé avec un écran voisin : le rail de ce côté n'est pas proposé.
state['sides'] = ['left']
bridge.update_state({'state': {'settings': {'motionScale': 0, 'shortcuts': shortcuts}}})
bridge.tutorialScreenChanged.emit(); wait()
steps = list(js('steps'))
assert 'bookmarks' not in steps and 'social' in steps, steps
state['sides'] = []

# Diaporama ou fond animé : l'étape Ambiance est retirée.
state['provider'] = 'Slideshow'
bridge.settingsChanged.emit(); wait()
assert 'wallpaper' not in list(js('steps'))
state['provider'] = 'Windows'

# « Plus tard » ne marque rien comme vu.
scene = fresh(); js('go("welcome")'); wait()
calls.clear()
click('tutorialLater')
assert calls[-1] == ('later',) and not [c for c in calls if c[0] == 'finish']

# Reprise automatique : pastille seule, aucune activation.
state['quiet'] = True
calls.clear()
scene = fresh()
assert not scene.isVisible() and ('activate',) not in calls
state['quiet'] = False

# L'application se ferme : la visite laisse fermer sans rien enregistrer. Alt+F4 vaut Passer.
scene = fresh()
calls.clear()
from PySide6.QtCore import QTimer
QTimer.singleShot(0, app.quit)
QTimer.singleShot(3000, lambda: app.exit(3))
assert app.exec() == 0  # fermeture refusée : la boucle ne s'arrêterait qu'au secours (code 3)
assert not [c for c in calls if c[0] in ('finish', 'later')], repr(calls)
scene = fresh(); scene.close(); wait()  # fermeture sans Alt : acceptée, rien d'enregistré
assert not scene.isVisible() and not [c for c in calls if c[0] in ('finish', 'later')], repr(calls)
scene = fresh(); state['alt'] = True; scene.close(); wait()
assert calls[-1] == ('finish', False)

bad = [w for w in warnings if 'Tutorial.qml' in w]
assert not bad, bad
print('OK', flush=True)
from quitter import quitter
quitter(0)
'''


def test_scene_walkthrough(tmp_path):
    env = dict(os.environ, QT_QPA_PLATFORM='offscreen', WINLESTIA_DATA_DIR=str(tmp_path), QT_QUICK_BACKEND='software')
    shots = Path(os.environ.get('WINLESTIA_TOUR_SHOTS') or tmp_path)
    run = subprocess.run([sys.executable, '-c', SCRIPT, str(FRONT), shots.as_posix()], env=env, capture_output=True,
                         text=True, encoding='utf-8', errors='replace', timeout=120)
    assert 'OK' in run.stdout, run.stderr[-3000:]


def test_scene_never_raises_on_its_own():
    source = (FRONT / 'qml' / 'Tutorial.qml').read_text(encoding='utf-8')
    # raise() seulement sur le clic « Reprendre la visite » ; l'activation une fois à l'ouverture et sur ce même clic.
    assert source.count('.raise()') == 1 and source.count('activateTutorial(') == 3
    assert 'requestActivate' not in source and 'WindowStaysOnTopHint' in source.split('id: pill')[1]
    assert 'WindowStaysOnTopHint' not in source.split('id: pill')[0]
