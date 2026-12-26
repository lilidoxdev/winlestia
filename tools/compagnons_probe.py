# Rendu hors écran des compagnons sur le dock ouvert, avec un moteur simulé : états, bulle, position, repos du dock fermé.
# Piloté par tests/test_dock_compagnons.py ; « --images <dossier> » enregistre aussi les fenêtres rendues.
import json
import os
import sys
import tempfile
import time
from pathlib import Path

root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root / 'src/frontend'))
os.environ['QT_QPA_PLATFORM'] = 'offscreen'
data = Path(os.environ.setdefault('WINLESTIA_DATA_DIR', tempfile.mkdtemp(prefix='winlestia-compagnons-')))
(data / 'Caelestia').mkdir(exist_ok=True)
(data / 'Caelestia' / 'language.json').write_text('{"language": "fr"}', encoding='utf-8')
images = Path(sys.argv[sys.argv.index('--images') + 1]) if '--images' in sys.argv else None
sys.argv = sys.argv[:1]
import frontend as f  # noqa: E402
from PySide6.QtCore import QObject, QPoint, QPointF, Qt, QTimer  # noqa: E402
from PySide6.QtGui import QGuiApplication  # noqa: E402
from PySide6.QtTest import QTest  # noqa: E402

now = int(time.time())


def bot(key, name, robot, status='maison', open=True, five=None, week=None, quotas=True, empty=False, out=False):
    gauge = lambda left, hours: None if left is None else {'left': left, 'reset': now + hours * 3600}  # noqa: E731
    return {
        'key': key, 'name': name, 'robot': robot, 'status': status, 'out': out, 'open': open, 'activity': True,
        'quotas': quotas, 'empty': empty, 'five': gauge(five, 2), 'week': gauge(week, 70), 'stamp': now if quotas else 0,
    }


BOTS = [
    bot('codex', 'Codex', 'Nimbo', 'travail', five=94, week=61, out=True),
    bot('claude', 'Claude', 'Sol', 'question', five=42, week=12),
    {**bot('opencode', 'OpenCode', 'Bloc', quotas=False), 'usage': {'today': [19, 1206435], 'week': [1609, 294836761]}},
]
report = {}
report_keep = []
load = f.QQmlApplicationEngine.load


def wrapped(engine, url):
    load(engine, url)
    bridge = engine.rootContext().contextProperty('Bridge')
    link = engine.rootContext().contextProperty('Compagnons')
    sent = []
    link._send = lambda **order: sent.append(order)
    top = engine.rootObjects()[0]
    dock = top.findChild(QObject, 'bottomDock')
    win = top.findChild(QObject, 'dockCompagnons')

    def shot(window, name):
        if images:
            window.grabWindow().save(str(images / f'{name}.png'))

    def find(item, name):
        if item.objectName() == name:
            return item
        return next((r for r in (find(c, name) for c in item.childItems()) if r), None)

    report_keep.append(top)  # sans référence, PySide invalide aussi les fenêtres trouvées dessous

    def begin():
        report['hiddenWithoutBots'] = not win.isVisible()
        link._bots = BOTS
        link.botsChanged.emit()
        QTimer.singleShot(1500, opened)

    def opened():
        report['shownWithDock'] = win.isVisible()
        report['standsOnDock'] = abs(win.y() + win.height() - dock.y()) <= 4
        pals = [find(win.contentItem(), 'compagnon_' + b['key']) for b in BOTS]
        report['onePerApp'] = all(pals)
        report['places'] = any(o.get('ordre') == 'places' and set(o['places']) == {b['key'] for b in BOTS} for o in sent)
        names = ('dockRecycle', 'dockFiles', 'dockSearch')
        items = [i for i in (find(dock.contentItem(), n) for n in names) if i and i.isVisible()]
        if items:
            left = items[0].mapToScene(QPointF(0, 0)).x()
            right = items[-1].mapToScene(QPointF(items[-1].width(), 0)).x()
            report['aboveIcons'] = abs(win.x() + win.width() / 2 - dock.x() - (left + right) / 2) <= 2
        shot(dock, 'dock')
        shot(win, 'compagnons')
        report['geometry'] = {'dock': [dock.x(), dock.y(), dock.width(), dock.height()],
            'win': [win.x(), win.y(), win.width(), win.height()]}
        hover(0, pals)

    def hover(index, pals):
        if index == len(pals):
            click(pals[1])
            report['clickComesOut'] = win.property('selected') == 'claude' and not any(o.get('ordre') == 'ouvrir' for o in sent)
            QTimer.singleShot(900, lambda: grown(pals))
            return
        pal = pals[index]
        QTest.mouseMove(win, pal.mapToScene(QPointF(pal.width() / 2, pal.height() - 8)).toPoint())

        def look():
            tips = [w for w in QGuiApplication.topLevelWindows() if w.isVisible() and 'Popup' in w.metaObject().className()]
            report.setdefault('bubble', []).append(bool(tips))
            for w in tips:
                shot(w, 'bulle_' + BOTS[index]['key'])
            shot(win, 'survol_' + BOTS[index]['key'])
            hover(index + 1, pals)

        QTimer.singleShot(700, look)

    def click(pal):
        QTest.mouseClick(win, Qt.LeftButton, Qt.NoModifier, pal.mapToScene(QPointF(pal.width() / 2, pal.height() - 8)).toPoint())

    def grown(pals):
        report['fullZoneWhenOut'] = win.mask().boundingRect().height() == win.height()
        shot(win, 'sorti')
        QTest.mouseMove(win, QPoint(1, 1))
        QTimer.singleShot(2300, lambda: back(pals))

    def back(pals):
        report['hidesAgain'] = win.property('selected') == ''
        zone = win.mask().boundingRect()
        report['zone'] = [zone.x(), zone.y(), zone.width(), zone.height()]
        report['smallZoneWhenHidden'] = 0 < zone.height() <= win.property('peekHeight') + 1 and zone.bottom() == win.height() - 1
        click(pals[1])
        click(pals[1])
        report['secondClickOpens'] = {'ordre': 'ouvrir', 'key': 'claude'} in sent
        QTest.mouseMove(win, QPoint(1, 1))
        # le dock s'élargit en douceur : sa boîte glisse sans que ses boutons changent de place dedans
        clip, before = find(dock.contentItem(), 'dockClip'), win.x()
        clip.setX(clip.x() + 120)
        QTest.qWait(60)
        report['followsDock'] = abs(win.x() - before - 120) <= 1
        dock.setProperty('shown', False)
        QTimer.singleShot(900, closed)

    def closed():
        report['hiddenWithDock'] = not win.isVisible()
        report['issues'] = [i for i in f.QML_ISSUES if 'ompagnon' in str(i)]
        print('@@' + json.dumps(report, ensure_ascii=False), flush=True)
        os._exit(0)

    QTimer.singleShot(1500, begin)
    QTimer.singleShot(25000, lambda: os._exit(3))


f.QQmlApplicationEngine.load = wrapped
sys.argv = ['frontend.py', '--pipe', f'CompagnonsProbe{os.getpid()}', '--preview']
f.main()
