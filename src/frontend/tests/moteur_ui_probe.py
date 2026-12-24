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
from PySide6.QtWidgets import QApplication

report = {}
sys.argv_out = sys.argv[1] if len(sys.argv) > 1 else ''
load = f.QQmlApplicationEngine.load
SHIFT, CTRL = Qt.ShiftModifier, Qt.ControlModifier


def find(item, name):
    if item.objectName() == name:
        return item
    return next((hit for hit in (find(child, name) for child in item.childItems()) if hit), None)


def wrapped(engine, url):
    load(engine, url)
    b = engine.rootContext().contextProperty('Bridge')
    out = Path(sys.argv_out) if sys.argv_out else None

    def commands():
        sent = [(c.get('command'), c.get('args') or {}) for c in list(b.client.commands.queue)]
        b.client.commands.queue.clear()
        return sent

    def grab(window, name):
        if out:
            window.grabWindow().save(str(out / name))

    def desktop():
        return [a for n, a in commands() if n == 'systemAction' and a.get('id') == 'desktop']

    def steps():
        b.update_state({'state': {
            'settings': {'dockWidth': 900, 'reducedEffects': True, 'dockBar': ['nightLight', 'focus', 'wifi']},
            'taskbarEnabled': True,
            'taskbarApps': [{'id': 'a', 'name': 'A', 'pinned': True, 'active': False, 'hwnd': 0}],
        }})
        yield 900
        dock = b.dock
        strip = find(dock.contentItem(), 'dockShowDesktop')
        commands()
        at = strip.mapToScene(QPointF(strip.width() / 2, strip.height() / 2)).toPoint()
        QTest.mouseClick(dock, Qt.LeftButton, Qt.NoModifier, at)
        report['desktopClick'] = len(desktop()) == 1
        dock.setFlags(dock.flags() & ~Qt.WindowDoesNotAcceptFocus)
        dock.requestActivate()
        yield 200
        strip.forceActiveFocus(Qt.TabFocusReason)
        QTest.keyClick(dock, Qt.Key_Return)
        report['desktopKey'] = len(desktop()) == 1
        def marks(item):
            own = [item] if item.objectName() == 'dockShortcutMark' and item.isVisible() else []
            return own + [hit for child in item.childItems() for hit in marks(child)]

        mark = marks(dock.contentItem())
        report['shortcutMarked'] = len(mark) == 2
        grab(dock, 'dock.png')

        b.navigate('close')
        yield 600
        report['panelClosed'] = not b.window.property('panelOpen')
        b.update_state({'notice': 'Impossible d’ouvrir ces fichiers avec cette application.'})
        yield 400
        notice = b.window.findChild(QObject, 'noticeOsd')
        if notice is None:
            notice = next((w for w in QApplication.allWindows() if w.objectName() == 'noticeOsd'), None)
        report['noticeShownClosed'] = bool(notice and notice.isVisible())
        if notice:
            grab(notice, 'avis.png')
            b.update_state({'notice': 'Windows a refusé le raccourci « %1 » (%2). Change-le dans les Réglages.\u001fPalette\u001fCtrl+F1'})
            yield 400
            message = notice.property('message')
            report['noticeFilled'] = 'Palette' in message and 'Ctrl+F1' in message and '%' not in message
            grab(notice, 'avis-raccourci.png')

        def quiet(on):
            b.quiet_on = on
            b.frameChanged.emit()

        def shown():
            return bool(notice and notice.isVisible())

        def send(text):
            b.update_state({'notice': text})

        send('Impossible d’ouvrir ce fichier.')
        yield 300
        before = shown()
        quiet(True)
        yield 300
        report['fullscreenHides'] = before and not shown()
        # L'avis coupé par l'arrivée du plein écran revient à la sortie.
        quiet(False)
        yield 300
        report['cutNoticeBack'] = shown() and 'ce fichier' in notice.property('message')
        quiet(True)
        yield 300
        send('Impossible d’ouvrir cet élément.')
        send('Archive ZIP créée.')
        yield 300
        report['fullscreenSilent'] = not shown()
        quiet(False)
        yield 300
        report['heldShownAfter'] = shown() and 'élément' in notice.property('message')
        quiet(True)
        send('Arrêt refusé pour ce processus.')
        b.window.setProperty('heldAt', 1)
        quiet(False)
        yield 300
        report['oldDropped'] = not shown()
        b.fullscreen_names = (b._screen.name(),)
        b.frameChanged.emit()
        # Sans attendre : le sondage du pointeur recalcule la liste au tour suivant.
        send('Cette application n’est plus disponible.')
        report['gameSilent'] = not shown()
        b.fullscreen_names = ()
        b.frameChanged.emit()
        yield 300

        b._dict_area = {'x': 0, 'y': 0, 'width': 1280, 'height': 720}
        b.dictation_update({'state': 'loading', 'download': 0.42, 'downloadMb': 547})
        yield 1200
        overlay = next((w for w in QApplication.allWindows() if w.objectName() == 'dictationOverlay'), None)
        report['downloadShown'] = bool(overlay and overlay.isVisible() and b.dictationDownload == 0.42)
        if overlay:
            grab(overlay, 'dictee.png')
        b.dictation_update({'state': 'error', 'error': 'Accès au micro refusé dans les paramètres Windows.'})
        yield 900
        if overlay:
            grab(overlay, 'dictee-erreur.png')

        # L'OSD se range à côté du dock social déployé, pastilles comprises, sans le toucher.
        def rail_left(rail):
            def badges(item):
                own = [item] if item.objectName().startswith('badge-') and item.isVisible() else []
                return own + [hit for child in item.childItems() for hit in badges(child)]
            found = badges(rail.contentItem())
            report['railBadges'] = len(found)
            report['railWidth'] = report.get('railWidth', []) + [rail.width()]
            return min([rail.x() + rail.property('edgeX')] + [rail.x() + i.mapToScene(QPointF(0, 0)).x() for i in found])

        report['osdGaps'] = []
        for percent in (100, 150):
            b.update_state({'state': {
                'settings': {'uiScalePercent': percent, 'dockScale': percent, 'pill': False, 'reducedEffects': True},
                'social': {'networks': [{'id': 'discord', 'name': 'Discord', 'enabled': True, 'count': 3,
                    'connected': True, 'muted': False}]},
            }})
            yield 400
            b.shellEvent.emit('socialPeek')
            yield 500
            b.shellEvent.emit('osd:volume:72:0')
            yield 300
            windows = {w.objectName(): w for w in QApplication.allWindows()}
            osd, rail = windows.get('osd'), windows.get('socialRail')
            if osd and rail and osd.isVisible() and rail.isVisible():
                report['osdGaps'].append(round(rail_left(rail) - osd.x() - osd.width(), 1))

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
        report['qmlErrors'] = [x for x in f.QML_ISSUES if 'Dock' in x or 'Notice' in x or 'Main.qml' in x]
        print('REPORT ' + json.dumps(report), flush=True)
        QApplication.instance().quit()

    QTimer.singleShot(1600, advance)


f.QQmlApplicationEngine.load = wrapped
sys.argv = ['frontend.py', '--preview', '--pipe', 'WinlestiaMoteurTest', '--exit-after', '30000']
raise SystemExit(f.main())
