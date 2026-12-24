# Sonde hors écran des réflexes du dock et du lanceur ; pilotée par test_dock_reflexes.py, rapport JSON sur la sortie.
import json
import sys
from pathlib import Path

import _isolate  # noqa: F401

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import frontend as f
from PySide6.QtCore import QCoreApplication, QEvent, QObject, QPointF, Qt, QTimer
from PySide6.QtGui import QKeyEvent
from PySide6.QtTest import QTest

report = {}
load = f.QQmlApplicationEngine.load
SHIFT, CTRL = Qt.ShiftModifier, Qt.ControlModifier


def find(item, name):
    if item.objectName() == name:
        return item
    return next((hit for hit in (find(child, name) for child in item.childItems()) if hit), None)


def wrapped(engine, url):
    load(engine, url)
    b = engine.rootContext().contextProperty('Bridge')
    sent = []
    real = b.action
    b.action = None

    def commands():
        out = [(c.get('command'), c.get('args') or {}) for c in list(b.client.commands.queue)]
        b.client.commands.queue.clear()
        return [(n, a) for n, a in out if n in ('dockApp', 'trayClick')]

    b.action = real

    def app(ident, **more):
        return {'id': ident, 'name': ident.upper(), 'pinned': True, 'active': False, 'hwnd': 0, **more}

    def steps():
        b.update_state({'state': {
            'settings': {'dockWidth': 900, 'reducedEffects': True},
            'taskbarEnabled': True,
            'taskbarApps': [app('a'), app('b', pinned=False)],
            'apps': [{'id': 'zed', 'name': 'Zedapp', 'target': 'C:\\z\\zed.exe', 'category': 'x', 'board': 'apps'}],
        }})
        yield 700
        dock = b.dock
        commands()
        items = {i: find(dock.contentItem(), 'dock-app-' + i) for i in 'ab'}
        centre = {i: v.mapToScene(QPointF(v.width() / 2, v.height() / 2)).toPoint() for i, v in items.items()}
        letter = find(items['a'], 'dockAppLetter')
        report['letterWhenNoIcon'] = bool(letter and letter.isVisible())

        def click(ident, modifiers=Qt.NoModifier):
            QTest.mouseClick(dock, Qt.LeftButton, modifiers, centre[ident])
            return [a['action'] for _, a in commands()]

        report['click'] = click('a') == ['click']
        report['shiftClick'] = click('a', SHIFT) == ['open']
        report['ctrlShiftClick'] = click('a', CTRL | SHIFT) == ['admin']
        for ident in 'ab':
            commands()
            QTest.mousePress(dock, Qt.LeftButton, Qt.NoModifier, centre[ident])
            yield 1100
            QTest.mouseRelease(dock, Qt.LeftButton, Qt.NoModifier, centre[ident])
            report[f'longPressNoClick_{ident}'] = 'click' not in [a['action'] for _, a in commands()]

        # Clavier : le dock a le focus, les flèches avancent d'un bouton à l'autre.
        # Hors écran, le dock refuse le focus comme sur le bureau : on lève le drapeau, comme la révélation Win.
        dock.setFlags(dock.flags() & ~Qt.WindowDoesNotAcceptFocus)
        dock.requestActivate()
        yield 200
        names = []
        for _ in range(14):
            QTest.keyClick(dock, Qt.Key_Right)
            focused = dock.activeFocusItem()
            names.append(focused.objectName() if focused else '')
        report['arrowsReachButtons'] = all(
            n in names for n in ('dockStart', 'dockRecycle', 'dockFiles', 'dockSearch', 'dock-app-a', 'dockClock')
        )
        report['focusOrder'] = names
        items['a'].forceActiveFocus(Qt.TabFocusReason)
        commands()
        QTest.keyClick(dock, Qt.Key_Return)
        report['enterActivates'] = [a['action'] for _, a in commands()] == ['click']
        items['a'].forceActiveFocus(Qt.TabFocusReason)
        menu = next(x for x in dock.findChildren(QObject)
                    if x.metaObject().indexOfMethod('openAt(QVariant,QVariant,QVariant,QVariant)') >= 0)
        QTest.keyClick(dock, Qt.Key_Menu)
        report['menuKey'] = menu.isVisible() and menu.property('kind') == 'app'
        menu.setProperty('visible', False)

        # Horloge : ouvre le panneau date et heure, le second clic referme.
        clock = find(dock.contentItem(), 'dockClock')
        at = clock.mapToScene(QPointF(clock.width() / 2, clock.height() / 2)).toPoint()
        QTest.mouseClick(dock, Qt.LeftButton, Qt.NoModifier, at)
        yield 500
        clock_panel = dock.findChild(QObject, 'dockClockPanel')
        report['clockOpens'] = clock_panel.property('visible') and not b.window.property('panelOpen')
        QTest.mouseClick(dock, Qt.LeftButton, Qt.NoModifier, at)
        yield 500
        report['clockCloses'] = not clock_panel.property('visible')

        # Lanceur : Ctrl+Maj+Entrée puis clic droit.
        def palette():
            b.navigate('palette')
            yield 700
            b.prefillPalette('zedapp')
            yield 700
            b.focusPalette()
            yield 200

        yield from palette()
        commands()
        # La fenêtre du lanceur ne prend pas le focus hors écran : la touche va droit au champ de recherche.
        QCoreApplication.sendEvent(b.palette_field(), QKeyEvent(QEvent.KeyPress, Qt.Key_Return, CTRL | SHIFT))
        got = commands()
        report['launcherAdmin'] = [a.get('action') for _, a in got] == ['admin'] and got[0][1]['id'] == 'zed'
        yield 500
        yield from palette()
        field = b.palette_field()
        root = b.window.contentItem()

        def row(item):
            if item.metaObject().className().startswith('AppItem'):
                data = item.property('modelData')
                data = data.toVariant() if hasattr(data, 'toVariant') else data
                if isinstance(data, dict) and data.get('id') == 'zed':
                    return item
            try:
                children = item.childItems()
            except RuntimeError:  # type QML sans convertisseur Python
                return None
            return next((hit for hit in map(row, children) if hit), None)

        entry = row(root)
        report['launcherRow'] = bool(entry and field)
        if entry:
            at = entry.mapToScene(QPointF(40, entry.height() / 2)).toPoint()
            QTest.mouseClick(b.window, Qt.RightButton, Qt.NoModifier, at)
            yield 500
            shown = menu.property('appItems')
            shown = shown.toVariant() if hasattr(shown, 'toVariant') else shown
            report['launcherMenu'] = menu.isVisible() and [i['id'] for i in shown] == ['open', 'admin', 'pin', 'reveal']

    run = steps()

    def advance():
        try:
            QTimer.singleShot(next(run), advance)
        except StopIteration:
            finish()
        except Exception as error:  # le rapport doit sortir, avec la cause
            report['error'] = repr(error)
            finish()

    def finish():
        report['qmlErrors'] = [x for x in f.QML_ISSUES if 'Dock' in x or 'AppItem' in x or 'Dialog' in x]
        print('REPORT ' + json.dumps(report), flush=True)
        f.QApplication.instance().quit()

    QTimer.singleShot(1600, advance)


f.QQmlApplicationEngine.load = wrapped
sys.argv = ['frontend.py', '--preview', '--pipe', 'WinlestiaReflexesTest', '--exit-after', '30000']
raise SystemExit(f.main())
