"""Compagnons IA du dock : sonde hors écran (moteur simulé) et lien avec le processus moteur."""
import json
import os
import subprocess
import sys
import time
from pathlib import Path

import pytest

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
pytest.importorskip('PySide6.QtQml')
root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root / 'src' / 'frontend'))
from PySide6.QtWidgets import QApplication  # noqa: E402

app = QApplication.instance() or QApplication([])  # gardée : détruite, elle ferait tomber les tests suivants

FAUX_MOTEUR = '''
import json, sys
print(json.dumps({"installed": [{"key": "a", "name": "A", "robot": "Un"}, {"key": "b", "name": "B", "robot": "Deux"}]}), flush=True)
for line in sys.stdin:
    order = json.loads(line)
    if order["ordre"] == "actifs":
        print(json.dumps({"bots": [{"key": k} for k in order["keys"]]}), flush=True)
'''


def test_personnages_sur_le_dock_ouvert(tmp_path):
    run = subprocess.run([sys.executable, str(root / 'tools' / 'compagnons_probe.py')], capture_output=True, timeout=60)
    line = next((x for x in run.stdout.decode('utf-8', 'replace').splitlines() if x.startswith('@@')), None)
    assert line, run.stderr.decode('utf-8', 'replace')[-2000:]
    report = json.loads(line[2:])
    for key in ('hiddenWithoutBots', 'shownWithDock', 'standsOnDock', 'onePerApp', 'places', 'clickComesOut',
                'fullZoneWhenOut', 'hidesAgain',
                'smallZoneWhenHidden', 'secondClickOpens', 'followsDock', 'hiddenWithDock'):
        assert report[key], key
    assert report.get('aboveIcons', True)
    assert report['bubble'] == [True, True, True]
    assert report['issues'] == []


SONDE = r'''
import json, os, sys, tempfile
os.environ['QT_QPA_PLATFORM'] = 'offscreen'
os.environ['WINLESTIA_DATA_DIR'] = tempfile.mkdtemp(prefix='winlestia-compagnons-')
sys.path.insert(0, sys.argv[1])
import frontend as f
from PySide6.QtCore import QObject, QTimer
load = f.QQmlApplicationEngine.load
keep = []


def wrapped(engine, url):
    load(engine, url)
    bridge, link = (engine.rootContext().contextProperty(n) for n in ('Bridge', 'Compagnons'))
    link.command = [sys.executable, '-c', 'import sys; sys.stdin.read()']
    top = engine.rootObjects()[0]
    keep.append(top)
    report = []

    def look():
        found = top.findChild(QObject, 'dockCompagnons') is not None
        report.append([found, getattr(bridge, 'compagnons_win', None) is not None])

    steps = [look, lambda: link.setPixels(False), look, lambda: link.setPixels(True), look]

    def next_step():
        if not steps:
            link.stop(2000)
            print('@@' + json.dumps(report), flush=True)
            os._exit(0)
        steps.pop(0)()
        QTimer.singleShot(300, next_step)

    QTimer.singleShot(1500, next_step)
    QTimer.singleShot(20000, lambda: os._exit(3))


f.QQmlApplicationEngine.load = wrapped
sys.argv = ['frontend.py', '--pipe', f'CompagnonsCharge{os.getpid()}', '--preview']
f.main()
'''


def test_personnages_coupes_fenetre_dechargee(tmp_path):
    script = tmp_path / 'sonde.py'
    script.write_text(SONDE, encoding='utf-8')
    run = subprocess.run([sys.executable, str(script), str(root / 'src' / 'frontend')], capture_output=True, timeout=60)
    line = next((x for x in run.stdout.decode('utf-8', 'replace').splitlines() if x.startswith('@@')), None)
    assert line, run.stderr.decode('utf-8', 'replace')[-2000:]
    assert json.loads(line[2:]) == [[True, True], [False, False], [True, True]]


@pytest.fixture
def link(tmp_path):
    from compagnons_link import CompagnonsLink
    script = tmp_path / 'moteur.py'
    script.write_text(FAUX_MOTEUR, encoding='utf-8')
    made = CompagnonsLink(tmp_path, lambda: 'fr', command=[sys.executable, str(script)])
    made.spin = lambda done: _spin(done)
    yield made
    made.stop(2000)


def _spin(done):
    end = time.monotonic() + 10
    while not done() and time.monotonic() < end:
        app.processEvents()
        time.sleep(0.01)
    assert done()


def keys(link):
    return [b['key'] for b in link._bots]


def test_lien_choix_et_arret(link, tmp_path):
    link.start()
    link.spin(lambda: keys(link) == ['a', 'b'])
    link.setActive('a', False)
    link.spin(lambda: keys(link) == ['b'])
    assert json.loads((tmp_path / 'compagnons.json').read_text(encoding='utf-8'))['actifs'] == ['b']
    process = link.process
    link.setEnabled(False)
    assert keys(link) == [] and link.process is None
    link.spin(lambda: not _alive(process))
    assert link.failures == 0  # un arrêt demandé n'est pas une panne


def _alive(process):
    try:
        return process.state() != process.ProcessState.NotRunning
    except RuntimeError:
        return False


def test_desactive_ne_lance_rien(link):
    link._enabled = False
    link.start()
    assert link.process is None


def test_fermeture_juste_apres_un_arret(link):
    link.start()
    link.spin(lambda: keys(link) == ['a', 'b'])
    process = link.process
    link.setEnabled(False)  # sans attendre le moteur
    link.stop(2000)
    assert not _alive(process)


def test_fermeture_d_un_moteur_muet(tmp_path):
    from compagnons_link import CompagnonsLink
    script = tmp_path / 'muet.py'
    script.write_text('import time; print("{}", flush=True); time.sleep(60)', encoding='utf-8')
    made = CompagnonsLink(tmp_path, lambda: 'fr', command=[sys.executable, str(script)])
    made.start()
    process = made.process
    assert process.waitForStarted(5000)
    made.stop(200)
    assert not _alive(process)


@pytest.mark.parametrize('contenu', ('{"installed": 1}', '{"installed": {"key": "claude"}}', '[]', '{"position": "x", "actifs": 3}'))
def test_preferences_abimees(tmp_path, contenu):
    QApplication.instance() or QApplication([])
    from compagnons_link import CompagnonsLink
    (tmp_path / 'compagnons.json').write_text(contenu, encoding='utf-8')
    made = CompagnonsLink(tmp_path, lambda: 'fr', command=[sys.executable, '-c', ''])
    assert made.installed == [] and made.position == -1 and made.pixels and made.robots


def test_panne_isolee_apres_une_marche_saine(tmp_path):
    QApplication.instance() or QApplication([])
    from compagnons_link import CompagnonsLink
    made = CompagnonsLink(tmp_path, lambda: 'fr', command=[sys.executable, '-c', ''])
    made.setEnabled(False)  # aucune relance pendant le test
    made.failures = 3
    made._finished(None, time.monotonic() - 1)
    assert made.failures == 4
    made._finished(None, time.monotonic() - 600)
    assert made.failures == 1
