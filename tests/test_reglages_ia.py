"""Page « IA » des réglages : préférences des compagnons, moteur sans robots, place sur le dock."""
import json
import os
import subprocess
import sys
from pathlib import Path

import pytest

from test_qml_runtime import FRONT, bridge, messages, pump, qapp  # noqa: F401  (fixtures)
from test_reglages_v25 import debordements, items

from PySide6.QtCore import QMetaObject, QPoint, QPointF, Qt, QUrl, Q_ARG
from PySide6.QtQml import QQmlComponent, QQmlEngine
from PySide6.QtQuick import QQuickView
from PySide6.QtTest import QTest

from compagnons_link import CompagnonsLink

# Un faux moteur qui ne dit rien et attend la fin de son entrée.
MUET = [sys.executable, '-c', 'import sys; sys.stdin.read()']
CLES = ('codex', 'claude', 'opencode', 'antigravity', 'cursor', 'copilot', 'grok')


def lien(tmp_path, cles=CLES, actifs=None, **prefs):
    data = {'installed': [{'key': k, 'name': k.title(), 'robot': 'R' + k[:2]} for k in cles], **prefs}
    if actifs is not None:
        data['actifs'] = actifs
    (tmp_path / 'compagnons.json').write_text(json.dumps(data), encoding='utf-8')
    return CompagnonsLink(tmp_path, lambda: 'fr', command=MUET)


def lu(tmp_path):
    return json.loads((tmp_path / 'compagnons.json').read_text(encoding='utf-8'))


def test_preferences_par_defaut_et_invalides(qapp, tmp_path):  # noqa: F811
    for prefs in ({}, {'pixels': 'non', 'robots': 0, 'position': 'x'}, {'position': 2}, {'position': True}, {'position': -0.5}):
        made = lien(tmp_path, **prefs)
        assert (made.property('pixels'), made.property('robots'), made.property('position')) == (True, True, -1), prefs
    made = lien(tmp_path, pixels=False, robots=False, position=0.25)
    assert (made.property('pixels'), made.property('robots'), made.property('position')) == (False, False, .25)


def test_preferences_conservees_et_un_seul_enregistrement(qapp, tmp_path):  # noqa: F811
    made = lien(tmp_path, actifs=['claude'])
    avant = lu(tmp_path)
    for p in (.1, .2, .3):
        made.previewPosition(p)
    assert made.property('position') == .3 and lu(tmp_path) == avant
    made.setPosition(.3)
    assert lu(tmp_path)['position'] == .3 and lu(tmp_path)['actifs'] == ['claude']
    made.setPosition(-1)
    assert 'position' not in lu(tmp_path)
    made.setRobots(False)
    assert lu(tmp_path)['robots'] is False and lu(tmp_path)['pixels'] is True and lu(tmp_path)['actifs'] == ['claude']
    made.stop(2000)


def test_processus_arrete_quand_tout_est_coupe(qapp, tmp_path):  # noqa: F811
    made = lien(tmp_path)
    made.start()
    made.setPixels(False)
    assert made.process is not None  # les robots restent
    made.setRobots(False)
    assert made.process is None
    made.setPixels(True)
    assert made.process is not None
    made.setEnabled(False)
    made.setRobots(True)
    assert made.process is None
    made.stop(2000)


MOTEUR = r'''
import json, os, sys
sys.path.insert(0, sys.argv[1])
os.environ['QT_QPA_PLATFORM'] = 'offscreen'
import moteur, sources, win
from PySide6.QtCore import QCoreApplication, QEvent, QTimer
from PySide6.QtGui import QGuiApplication

win.level = lambda *a: None
win.busy = lambda: False
win.foreground = lambda marks: False


class Fausse(sources.Source):
    events = []
    def poll(self):
        out, Fausse.events[:] = list(Fausse.events), []
        return out


class App:
    key, name, robot, appid, marks, installed, source = 'claude', 'Claude', 'Sol', 'x', ['\\rien\\'], True, Fausse


moteur.APPS = [App]
sorties = []
app, troupe, engine = moteur.build('fr', sorties.append)


def vide():
    QCoreApplication.sendPostedEvents(None, QEvent.Type.DeferredDelete)
    app.processEvents()
    return sorted(w.objectName() for w in QGuiApplication.topLevelWindows() if w.objectName())


def etat():
    troupe.dire()
    bot = troupe.bots['claude']
    return {'fenetres': vide(), 'vie': bot.life.isActive(), 'lecture': bot.timer.isActive(), 'guet': troupe.guard.isActive(),
            'status': bot.state()['status'], 'out': bot.state()['out']}


report = {}
troupe.obeir({'ordre': 'robots', 'on': False})
troupe.obeir({'ordre': 'actifs', 'keys': ['claude']})
report['coupes'] = etat()
Fausse.events.append('ask')
troupe.bots['claude'].tick()
troupe.obeir({'ordre': 'promener', 'key': 'claude'})
report['question'] = etat()
report['envoye'] = sorties[-1]['bots'][0]['status']
troupe.obeir({'ordre': 'robots', 'on': True})
report['rendus'] = etat()
troupe.obeir({'ordre': 'robots', 'on': False})
report['recoupes'] = etat()
print('@@' + json.dumps(report), flush=True)
os._exit(0)
'''


def test_moteur_sans_robots(tmp_path):
    script = tmp_path / 'sonde.py'
    script.write_text(MOTEUR, encoding='utf-8')
    env = {**os.environ, 'WINLESTIA_DATA_DIR': str(tmp_path), 'QT_QPA_PLATFORM': 'offscreen'}
    run = subprocess.run([sys.executable, str(script), str(FRONT / 'compagnons')], capture_output=True, timeout=60, env=env)
    line = next((x for x in run.stdout.decode('utf-8', 'replace').splitlines() if x.startswith('@@')), None)
    assert line, run.stderr.decode('utf-8', 'replace')[-2000:]
    report = json.loads(line[2:])
    rien = {'fenetres': [], 'vie': False, 'lecture': True, 'guet': False, 'out': False}
    assert report['coupes'] == {**rien, 'status': 'maison'}
    assert report['question'] == {**rien, 'status': 'question'} and report['envoye'] == 'question'
    rendus = report['rendus']
    assert rendus['fenetres'] == ['guetteur-claude', 'marcheur-claude'] and rendus['vie'] and rendus['guet']
    assert report['recoupes'] == {**rien, 'status': 'question'}


HARNAIS = '''
import QtQuick
import "."
QtObject {
    id: h
    property real k: 1
    property QtObject faux: QtObject {
        property bool visible: true
        property bool shown: true
        property bool pinned: false
        property bool ready: true
        property bool reduced: true
        property bool menuOpen: false
        property real fade: 1
        property real x: 100
        property real y: 900
        property real width: 1600
        property real visualWidth: 900
        function sz(v) { return v * h.k; }
    }
    property var troupe: DockCompagnons { dock: h.faux }
}
'''


@pytest.mark.parametrize('echelle', (.75, 1.5))
def test_place_sur_le_dock_et_zone_cliquable(qapp, bridge, tmp_path, echelle):  # noqa: F811
    made = lien(tmp_path, cles=CLES[:3])
    made._bots = [{'key': k, 'name': k, 'status': 'maison'} for k in CLES[:3]]
    engine = QQmlEngine()
    engine.addImportPath(str(FRONT / 'qml'))
    engine.rootContext().setContextProperty('Bridge', bridge)
    engine.rootContext().setContextProperty('Compagnons', made)
    component = QQmlComponent(engine)
    component.setData(HARNAIS.replace('property real k: 1', f'property real k: {echelle}').encode(),
                      QUrl.fromLocalFile(str(FRONT / 'qml' / 'harnais.qml')))
    root = component.create()
    assert root is not None, component.errorString()
    pump(qapp)
    win = root.property('troupe')
    gauche, marge = 100 + (1600 - 900) / 2, 20 * echelle
    auto = win.x()
    for p in (0, .5, 1):
        made.previewPosition(p)
        pump(qapp)
        zone = win.mask().boundingRect().translated(win.position())
        attendu = marge + zone.width() / 2 + p * (900 - zone.width() - 2 * marge)
        assert abs(zone.center().x() + .5 - gauche - attendu) <= 2, p
        assert zone.left() >= gauche + marge - 2 and zone.right() <= gauche + 900 - marge + 2
        fixe = win.x()
        win.setProperty('selected', 'claude')
        pump(qapp)
        assert win.x() == fixe  # sortir un personnage ne fait pas glisser le groupe
        win.setProperty('selected', '')
        QTest.qWait(350)
    made.previewPosition(-1)
    pump(qapp)
    assert win.x() == auto
    win.setProperty('visible', False)
    root.deleteLater()
    pump(qapp)


@pytest.fixture
def page(qapp, bridge, messages, tmp_path):  # noqa: F811
    made = lien(tmp_path, actifs=['codex', 'claude'])
    view = QQuickView()
    view.engine().addImportPath(str(FRONT / 'qml'))
    view.rootContext().setContextProperty('Bridge', bridge)
    view.rootContext().setContextProperty('Compagnons', made)
    view.setResizeMode(QQuickView.SizeRootObjectToView)
    view.resize(1360, 880)
    debut = len(messages)
    view.setSource(QUrl.fromLocalFile(str(FRONT / 'qml' / 'settings' / 'v25' / 'SettingsRoot.qml')))
    view.show()
    pump(qapp)
    QMetaObject.invokeMethod(view.rootObject(), 'go', Q_ARG(str, 'ia'))
    pump(qapp, 20)
    view.grabWindow()
    pump(qapp)
    yield view, made
    assert not [m for k, m in messages[debut:] if k >= 1]
    view.setSource(QUrl())
    view.deleteLater()
    pump(qapp)
    made.stop(2000)


def trouver(view, nom):
    return next((i for i in items(view.rootObject()) if i.objectName() == nom), None)


def agir(view, nom, methode='activate', *args):
    QMetaObject.invokeMethod(trouver(view, nom), methode, *args)


def centre(view, item):
    return item.mapToItem(view.rootObject(), QPointF(item.width() / 2, item.height() / 2)).toPoint()


def test_page_interrupteurs_et_remise(qapp, page, tmp_path):  # noqa: F811
    view, made = page
    agir(view, 'compagnonsPixels', 'toggled', Q_ARG(bool, False))
    agir(view, 'compagnonsRobots', 'toggled', Q_ARG(bool, False))
    assert not made.property('pixels') and not made.property('robots') and made.process is None
    pump(qapp)
    assert trouver(view, 'compagnonsPixelsOff').isVisible() and not trouver(view, 'iaPals').isEnabled()
    assert 'coupés' in trouver(view, 'iaPositionHint').property('text')
    agir(view, 'compagnon_grok')
    assert lu(tmp_path)['actifs'] == ['codex', 'claude', 'grok']
    made.setPosition(1)
    agir(view, 'resetButton')
    agir(view, 'resetConfirm')
    assert (made.property('pixels'), made.property('robots'), made.property('position')) == (True, True, -1)
    assert lu(tmp_path)['actifs'] == ['codex', 'claude', 'grok']
    agir(view, 'compagnonsToggle', 'toggled', Q_ARG(bool, False))
    pump(qapp)
    assert not trouver(view, 'iaPlace-0').isEnabled()


def test_page_glisser_et_clavier(qapp, page, tmp_path):  # noqa: F811
    view, made = page
    assert trouver(view, 'iaPlace-0') is not None
    pals, desk = trouver(view, 'iaPals'), trouver(view, 'iaDesk')
    enregistrements = []
    original = made._save
    made._save = lambda: (enregistrements.append(1), original())
    depart = centre(view, pals)
    QTest.mousePress(view, Qt.LeftButton, Qt.NoModifier, depart)
    for i in range(1, 9):
        QTest.mouseMove(view, depart + QPoint(i * 60, 0))
    assert not enregistrements and made.property('position') > .5
    QTest.mouseRelease(view, Qt.LeftButton, Qt.NoModifier, depart + QPoint(480, 0))
    assert len(enregistrements) == 1 and made.property('position') == 1
    pump(qapp)
    # même formule que le vrai dock, et le mini-dock dessiné a bien la largeur supposée
    k, gauche = desk.property('k'), desk.property('dockLeft')
    assert pals.x() + pals.width() == pytest.approx(gauche + desk.property('dockWidth') - 10 * k, abs=1)
    mini = next(i for i in items(desk) if i.metaObject().className().startswith('Pane') and i.isVisible())
    assert mini.width() * mini.scale() == pytest.approx(desk.property('dockWidth'), abs=1)
    pals.forceActiveFocus()
    QTest.keyClick(view, Qt.Key_Left)
    assert made.property('position') == pytest.approx(.95)
    agir(view, 'iaPlace-0.5')
    assert made.property('position') == .5


def test_page_sans_application(qapp, bridge, tmp_path):  # noqa: F811
    made = lien(tmp_path, cles=())
    view = QQuickView()
    view.engine().addImportPath(str(FRONT / 'qml'))
    view.rootContext().setContextProperty('Bridge', bridge)
    view.rootContext().setContextProperty('Compagnons', made)
    view.setResizeMode(QQuickView.SizeRootObjectToView)
    view.resize(900, 600)
    view.setSource(QUrl.fromLocalFile(str(FRONT / 'qml' / 'settings' / 'v25' / 'SettingsRoot.qml')))
    view.show()
    pump(qapp)
    QMetaObject.invokeMethod(view.rootObject(), 'go', Q_ARG(str, 'ia'))
    pump(qapp, 20)
    view.grabWindow()
    pump(qapp)
    assert trouver(view, 'iaNoApp').isVisible() and not debordements(view)
    view.setSource(QUrl())
    view.deleteLater()
    pump(qapp)
