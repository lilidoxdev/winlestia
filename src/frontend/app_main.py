"""Point d'entrée applicatif : arguments, QApplication, chargement du QML et modes de vérification."""
from __future__ import annotations
import argparse, ctypes, faulthandler, json, os, sys, threading, time
from PySide6.QtCore import QMetaObject, QObject, QTimer, QUrl, Qt, qInstallMessageHandler
from PySide6.QtGui import QFontDatabase
from PySide6.QtWidgets import QApplication
from PySide6.QtQml import QQmlApplicationEngine
from compagnons_link import START_DELAY_MS, CompagnonsLink
from localization import Translator
from native_glass import NativeGlass
from session_watch import SessionWatch
from surface_geometry import SurfaceScene
from win_native import user32
from app_state import ROOT, CONFIG, QML_ISSUES
import app_state
import startup_profile
import idle_profile
from bridge import Bridge
from shock_shot import ShockShot

WARM_WINDOW_DELAY_MS = 250
_CRASH_LOG = None


def install_exception_hooks(log_path=None):
    """Journalise les exceptions non gérées (thread principal et threads) dans frontend.log, puis rend la main aux hooks précédents."""
    import traceback
    path = log_path or (CONFIG / 'frontend.log')
    previous_sys, previous_thread = sys.excepthook, threading.excepthook

    def write(label, exc_type, exc, tb):
        try:
            app_state.append_log(f'{time.strftime("%H:%M:%S")} {label}: ' + ''.join(traceback.format_exception(exc_type, exc, tb)), path)
        except Exception:
            pass

    def sys_hook(exc_type, exc, tb):
        if not issubclass(exc_type, KeyboardInterrupt):
            write('unhandled', exc_type, exc, tb)
        previous_sys(exc_type, exc, tb)

    def thread_hook(args):
        if not issubclass(args.exc_type, KeyboardInterrupt):
            write(f'unhandled in thread {getattr(args.thread, "name", "?")}', args.exc_type, args.exc_value, args.exc_traceback)
        previous_thread(args)

    sys.excepthook = sys_hook
    threading.excepthook = thread_hook
    return previous_sys, previous_thread


def enable_crash_log():
    """Trace native (faulthandler) et ligne de démarrage dans frontend.log ; le fichier reste ouvert pendant toute la vie du processus."""
    global _CRASH_LOG
    try:
        CONFIG.mkdir(parents=True, exist_ok=True)
        app_state.rotate_log(CONFIG / 'frontend.log')
        _CRASH_LOG = open(CONFIG / 'frontend.log', 'a', encoding='utf-8', buffering=1)
        _CRASH_LOG.write(f'{time.strftime("%H:%M:%S")} démarrage frontend pid={os.getpid()} python={sys.version.split()[0]}\n')
        _CRASH_LOG.flush()
        faulthandler.enable(file=_CRASH_LOG, all_threads=True)
    except Exception:
        pass


def log_frontend(message):
    """Ajoute une ligne horodatée à frontend.log (silencieux en cas d'échec)."""
    app_state.append_log(f'{time.strftime("%H:%M:%S")} {message}\n', CONFIG / 'frontend.log')


def main():
    enable_crash_log()
    parser = argparse.ArgumentParser()
    parser.add_argument('--pipe', default='PanneauxCaelestia')
    parser.add_argument('--backend-pid', type=int, default=0)
    parser.add_argument('--preview', action='store_true')
    parser.add_argument('--verify', action='store_true')
    parser.add_argument('--page', type=int, default=0)
    parser.add_argument('--capture')
    parser.add_argument('--exit-after', type=int, default=0)
    args = parser.parse_args()
    if args.verify:
        args.preview = True
    os.environ.setdefault('QSG_RHI_BACKEND', 'd3d11')
    # Cache disque QML (bytecode compilé) dans le dossier de cache déjà utilisé par le frontend ; jamais désactivé ici.
    qml_cache = CONFIG / 'cache' / 'qml'
    try:
        qml_cache.mkdir(parents=True, exist_ok=True)
        os.environ.setdefault('QML_DISK_CACHE_PATH', str(qml_cache))
    except OSError:
        pass
    app = QApplication(sys.argv)
    startup_profile.mark('qapp')
    app_state.TRANSLATOR = Translator(CONFIG)
    app.installTranslator(app_state.TRANSLATOR)
    app.setApplicationName('Winlestia')
    app.setQuitOnLastWindowClosed(False)
    qInstallMessageHandler(app_state.message_handler)
    install_exception_hooks()
    if args.backend_pid:

        def watch_backend():
            k32 = ctypes.WinDLL('kernel32', use_last_error=True)
            k32.OpenProcess.argtypes = [ctypes.c_ulong, ctypes.c_bool, ctypes.c_ulong]
            k32.OpenProcess.restype = ctypes.c_void_p
            k32.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
            k32.WaitForSingleObject.restype = ctypes.c_ulong
            handle = k32.OpenProcess(0x00100000, False, args.backend_pid)
            if handle:
                k32.WaitForSingleObject(handle, 0xFFFFFFFF)
            QMetaObject.invokeMethod(app, 'quit', Qt.QueuedConnection)
            time.sleep(3)
            log_frontend(f'os._exit(0) : processus backend {args.backend_pid} terminé, arrêt du frontend')
            os._exit(0)

        threading.Thread(target=watch_backend, name='backend-watch', daemon=True).start()
    for font in (ROOT / 'assets/fonts').glob('*.ttf'):
        QFontDatabase.addApplicationFont(str(font))
    startup_profile.mark('fonts')
    bridge = Bridge(args)
    startup_profile.mark('bridge')
    engine =QQmlApplicationEngine()
    bridge.engine = engine
    engine.addImportPath(str(ROOT / 'qml'))
    engine.addImageProvider('capture', bridge.capture.provider)
    engine.addImageProvider('lockshot', bridge.lockshots)
    shock = ShockShot()
    engine.addImageProvider('shockshot', shock.provider)
    engine.rootContext().setContextProperty('ShockShot', shock)
    engine.rootContext().setContextProperty('Bridge', bridge)
    compagnons = CompagnonsLink(CONFIG, lambda: app_state.TRANSLATOR.language, bridge)
    engine.rootContext().setContextProperty('Compagnons', compagnons)
    bridge.settingsChanged.connect(compagnons.refreshLanguage)

    def companion_frame():
        compagnons.set_frame(bridge.frameThickness if bridge.frameEnabled else 0, bridge.fullscreen_names, bridge.uiScale)

    for signal in (bridge.settingsChanged, bridge.frameChanged, bridge.uiScaleChanged):
        signal.connect(companion_frame)
    companion_frame()
    bridge.changed.connect(bridge.theme_inputs_changed)
    QTimer.singleShot(0, bridge.theme_inputs_changed)
    engine.load(QUrl.fromLocalFile(str(ROOT / 'qml/Main.qml')))
    startup_profile.mark('qml_load')
    if not engine.rootObjects():
        bridge.stop()
        return 1
    root = engine.rootObjects()[0]
    startup_profile.hook_window(root)
    idle_profile.install(app, engine, bridge)
    bridge.top = root
    # Un panneau masqué sans changement de mode (aperçu de bord) doit dégeler l'échelle automatique.
    root.visibleChanged.connect(lambda _visible: bridge.refresh_ui_scale())
    bridge._window = root
    # Fenêtre native du shell créée (sans être affichée) pendant le préchargement : la première ouverture ne paie plus la création du HWND.
    QTimer.singleShot(WARM_WINDOW_DELAY_MS, lambda: root.create() if not root.isVisible() else None)
    bridge.dock = root.findChild(QObject, 'bottomDock')
    # La fenêtre des personnages n'existe que s'ils sont allumés : la référence suit sa création et sa suppression.
    pals = root.findChild(QObject, 'dockCompagnonsLoader')

    def pals_changed():
        bridge.compagnons_win = pals.property('object') if pals else None

    if pals:
        pals.objectChanged.connect(pals_changed)
    pals_changed()
    if not args.preview or os.environ.get('WINLESTIA_COMPAGNONS'):
        QTimer.singleShot(START_DELAY_MS, compagnons.start)
    bridge.social_win = root.findChild(QObject, 'socialRail')
    bridge.bookmarks_win = root.findChild(QObject, 'bookmarksRail')
    bridge.dictation_win = root.findChild(QObject, 'dictationOverlay')
    bridge.windowChanged.emit()
    bridge.pill_win = None
    pill_loader = root.findChild(QObject, 'livePillLoader')
    if pill_loader:

        def pill_changed():
            bridge.pill_win = pill_loader.property('item')
            scene = getattr(bridge, 'surface_scene', None)
            if scene:
                scene.request()

        pill_loader.itemChanged.connect(pill_changed)
        bridge.pill_win = pill_loader.property('item')
    bridge.surface_scene = SurfaceScene(bridge)
    bridge.changed.connect(bridge.apply_surface_visibility)
    bridge.apply_surface_visibility()
    bridge.glass = NativeGlass(bridge)
    bridge.session = SessionWatch(bridge.top, bridge)
    bridge.session.lockedChanged.connect(bridge.glass.set_session_locked)
    bridge.session.lockedChanged.connect(bridge.set_session_locked)
    if os.environ.get('PANNEAUX_PROOF91') == '1':

        def proof91():
            native = bridge.glass
            rectangles = []
            for handle in native.windows:
                for index in range(256):
                    part = native.dll.BackdropPart(handle, index)
                    if not part:
                        break
                    rect = (ctypes.c_long * 4)()
                    user32.GetWindowRect(part, ctypes.byref(rect))
                    rectangles.append(list(rect))
            report = {
                'mode': bridge.themeMode,
                'opacity': bridge.glassOpacity,
                'tintOpacity': bridge.glassTintOpacity,
                'frameThickness': bridge.frameThickness,
                'surfaceRevision': bridge.surface_scene.revision,
                'nativeErrors': native.errors,
                'qmlIssues': QML_ISSUES,
                'helpers': rectangles,
                'wallpaper': bridge.current_theme().get('source', ''),
                'favorites': len(bridge.favorites),
                'dockEnabled': bridge.taskbarEnabled,
            }
            report['allPassed'] = (
                not native.errors
                and not QML_ISSUES
                and bool(rectangles)
                and all(r[2] - r[0] <= 592 and r[3] - r[1] <= 592 for r in rectangles)
            )
            (ROOT / 'validation-9.1/live-startup-report.json').write_text(
                json.dumps(report, indent=2), encoding='utf-8'
            )

        QTimer.singleShot(6500, proof91)
    if args.preview:
        QTimer.singleShot(1200, lambda: bridge.openTab(args.page))
    if args.capture:

        def capture():
            root.grabWindow().save(args.capture)

        QTimer.singleShot(3500, capture)
    if args.exit_after:
        QTimer.singleShot(args.exit_after, app.quit)
    if args.verify:
        report = {'started': time.time(), 'views': [], 'frames': []}
        proof = ROOT / 'validation-8.1'
        proof.mkdir(exist_ok=True)
        sequence = [
            ('dashboard', None),
            ('media', None),
            ('performance', None),
            ('access', None),
            ('workspace:apps', None),
            ('workspace:games', None),
            ('workspace:projects', None),
            ('workspace:documents', None),
            ('palette', ''),
            ('palette', 'chrome'),
            ('palette', '24*7'),
            ('palette', '> volume'),
            ('controls', None),
            ('settings', None),
            ('clipboard', None),
        ]

        def check(mode, query, index):
            bridge.navigate(mode)
            if query is not None:
                QTimer.singleShot(250, lambda: bridge.prefillPalette(query))

            def save():
                root.grabWindow().save(str(proof / f'{index:02}-{mode.replace(":", "-")}.png'))
                report['views'].append(
                    {
                        'mode': mode,
                        'actualMode': root.property('pageMode'),
                        'visible': root.isVisible(),
                        'width': root.width(),
                        'height': root.height(),
                        'favorites': len(bridge._state.get('favorites', [])),
                        'results': [{k: v for k, v in r.items() if k in ('name', 'kind')} for r in bridge._results],
                        'performance': bridge._state.get('performance', {}),
                        'diagnostics': bridge._state.get('diagnostics', {}),
                    }
                )

            QTimer.singleShot(2200, save)

        for i, (mode, query) in enumerate(sequence):
            QTimer.singleShot(2000 + i * 3000, lambda m=mode, q=query, i=i: check(m, q, i))
        QTimer.singleShot(43300, lambda: bridge.shellEvent.emit('verifyRecorder'))

        def recorder_proof():
            root.grabWindow().save(str(proof / 'shortcut-recorder.png'))
            report['shortcutRecorder'] = bridge._state.get('diagnostics', {})

        QTimer.singleShot(43800, recorder_proof)
        QTimer.singleShot(43900, lambda: bridge.shellEvent.emit('verifyRecorderClose'))
        QTimer.singleShot(47500, bridge.closePanel)

        def idle_start():
            report['idleStart'] = {
                'qtCpu': time.process_time(),
                'time': time.perf_counter(),
                'backend': bridge._state.get('diagnostics', {}),
            }

        QTimer.singleShot(49500, idle_start)
        root.frameSwapped.connect(lambda: report['frames'].append(time.perf_counter()))
        QTimer.singleShot(46000, lambda: bridge.dock.grabWindow().save(str(proof / 'dock.png')))

        def finish():
            report['idleEnd'] = {
                'qtCpu': time.process_time(),
                'time': time.perf_counter(),
                'backend': bridge._state.get('diagnostics', {}),
            }
            report['closed'] = {'visible': root.isVisible(), 'performance': bridge._state.get('performance', {})}
            report['qmlIssues'] = list(dict.fromkeys(QML_ISSUES))
            (proof / 'report.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
            app.quit()

        QTimer.singleShot(55500, finish)

    def shutting_down():
        app_state.mark_shutting_down()
        compagnons.stop(1500)
        bridge.stop()

    app.aboutToQuit.connect(shutting_down)
    return app.exec()
