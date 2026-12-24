# Capture coincée : fenêtre fermée par le système, jamais affichée, écran changé, Ctrl+F3 qui doit toujours pouvoir sortir.
import unittest
from types import SimpleNamespace
from unittest import mock

import capture_harness as h
from PySide6.QtCore import QRect
from PySide6.QtGui import QColor, QGuiApplication, QImage
from test_capture_qml import BIG, load_shell, overlay_window, pump

import capture_native
from capture_native import CaptureError

APP = h.app()


class Patched(unittest.TestCase):
    """Remplace les appels natifs du module par des doublures ; tout est restauré à la fin."""

    NAMES = ('focus_window', 'foreground_hwnd', 'foreground_pid', 'release_cursor', 'WATCH_MS', 'RETRY_MS', 'LOST_FOCUS_MS',
        'START_DEADLINE_MS', 'FOCUS_GRACE_S')

    def setUp(self):
        saved = {n: getattr(capture_native, n) for n in self.NAMES}
        self.addCleanup(lambda: [setattr(capture_native, n, v) for n, v in saved.items()])
        self.addCleanup(self.hide_leftovers)
        self.hide_leftovers()
        self.focus_calls, self.clip_calls = [], []
        capture_native.focus_window = lambda window: self.focus_calls.append(window)
        capture_native.release_cursor = lambda: self.clip_calls.append(1)
        capture_native.foreground_hwnd = lambda: 0
        capture_native.foreground_pid = lambda: 4242  # un autre processus

    @staticmethod
    def hide_leftovers():
        """Fenêtres de capture laissées par d'autres tests : elles fausseraient la veille de présence."""
        for window in APP.allWindows():
            if window.objectName() == 'captureWindow':
                window.setVisible(False)

    def shown(self, bridge):
        engine, shell = load_shell(bridge)
        ctl = bridge.capture
        ed = h.open_capture(bridge, size=BIG)
        capture_native.focus_window = lambda window: self.focus_calls.append(window)  # open_capture a posé sa propre doublure
        self.assertTrue(pump(lambda: overlay_window() is not None))
        pump(seconds=0.2)
        self.keep = engine, shell
        return ctl, ed


class WindowLossTests(Patched):
    def test_close_resets_state_and_next_capture_shows_again(self):
        bridge = h.StubBridge()
        with h.Messages():
            ctl, ed = self.shown(bridge)
            ed.enter_edit((100, 80, 400, 300))
            overlay_window().close()
            self.assertTrue(pump(lambda: not ctl.busy))
            self.assertFalse(bridge.modal)
            self.assertFalse(ctl.active or ctl.pending)
            self.assertTrue(ctl.canResume, 'la fermeture système garde le travail reprenable')
            self.assertTrue(pump(lambda: overlay_window() is None))
            h.open_capture(bridge, size=BIG)  # la capture suivante doit réafficher la même fenêtre
            self.assertTrue(pump(lambda: overlay_window() is not None), 'la liaison visible est restée cassée')
            ctl.cancel(False)

    def test_hidden_window_cancels_and_keeps_work(self):
        bridge = h.StubBridge()
        with h.Messages():
            ctl, ed = self.shown(bridge)
            ed.enter_edit((100, 80, 400, 300))
            overlay_window().setVisible(False)
            self.assertTrue(pump(lambda: not ctl.busy))
            self.assertFalse(bridge.modal)
            self.assertTrue(ctl.canResume)
            h.open_capture(bridge, size=BIG)
            self.assertTrue(pump(lambda: overlay_window() is not None))
            ctl.cancel(False)

    def test_windowlost_ignored_when_idle(self):
        bridge = h.StubBridge()
        bridge.capture.windowLost()
        self.assertFalse(bridge.capture.busy)


class WatchdogTests(Patched):
    def test_missing_window_is_closed_with_notice(self):
        capture_native.WATCH_MS = capture_native.RETRY_MS = 30
        bridge = h.StubBridge()
        h.open_capture(bridge, size=BIG)
        ctl = bridge.capture
        ctl.watchdog = True
        ctl._window = lambda: None  # même si d'anciens tests ont laissé des fenêtres
        ctl._open(ctl.editor)  # armé : aucune fenêtre QML n'existe
        self.assertTrue(pump(lambda: not ctl.busy))
        self.assertFalse(bridge.modal)
        self.assertIn('pas pu s’afficher', bridge._notice)

    def test_start_deadline_aborts_pending(self):
        capture_native.START_DEADLINE_MS = 30
        bridge = h.StubBridge()
        ctl = bridge.capture
        ctl.pending, ctl._owns_modal, bridge.modal = True, True, True
        ctl._gen += 1
        ctl.frozen = None
        capture_native.QTimer.singleShot(30, lambda: ctl._start_deadline(ctl._gen))
        self.assertTrue(pump(lambda: not ctl.pending))
        self.assertFalse(bridge.modal)
        self.assertIn('trop de temps', bridge._notice)

    def test_stale_token_does_nothing(self):
        bridge = h.StubBridge()
        h.open_capture(bridge, size=BIG)
        ctl = bridge.capture
        old = ctl._gen
        ctl.cancel(False)
        h.open_capture(bridge, size=BIG)
        ctl._present(old, True)
        ctl._start_deadline(old)
        self.assertTrue(ctl.active)
        ctl.cancel(False)


class ToggleTests(Patched):
    def test_start_while_pending_toggles_off_and_never_grabs(self):
        bridge = h.StubBridge()
        ctl = bridge.capture
        ctl.start('region')
        self.assertTrue(ctl.pending and bridge.modal)
        ctl.start('region')
        self.assertFalse(ctl.busy or bridge.modal)
        pump(seconds=0.6)  # le sondage de masquage déjà lancé ne doit rien ouvrir
        self.assertFalse(ctl.busy)

    def test_start_when_stuck_restarts(self):
        bridge = h.StubBridge()
        ctl = bridge.capture
        h.open_capture(bridge, size=BIG)  # actif mais aucune fenêtre : coincé
        ctl.start('region')
        self.assertTrue(ctl.pending and bridge.modal and ctl._owns_modal)
        ctl.cancel(False)
        self.assertFalse(bridge.modal)

    def test_start_visible_foreground_closes_and_remembers(self):
        bridge = h.StubBridge()
        with h.Messages():
            ctl, ed = self.shown(bridge)
            ed.enter_edit((100, 80, 400, 300))
            capture_native.foreground_hwnd = lambda: int(overlay_window().winId())
            ctl.start('region')
            self.assertFalse(ctl.busy)
            self.assertTrue(ctl.canResume)

    def test_start_visible_background_refocuses(self):
        bridge = h.StubBridge()
        with h.Messages():
            ctl, ed = self.shown(bridge)
            self.focus_calls.clear()
            ctl.start('region')
            self.assertTrue(ctl.active)
            self.assertTrue(self.focus_calls)
            ctl.cancel(False)

    def test_modal_held_by_other_is_untouched(self):
        bridge = h.StubBridge()
        ctl = bridge.capture
        bridge.modal = True
        ctl.start('region')
        self.assertFalse(ctl.busy)
        self.assertTrue(bridge.modal)
        h.open_capture(bridge, size=BIG)
        ctl._owns_modal = False  # le modal appartient à un autre élément
        ctl.cancel(False)
        self.assertTrue(bridge.modal)


class DisplayTests(Patched):
    def test_geometry_change_cancels_with_notice_and_disconnects(self):
        bridge = h.StubBridge()
        ctl = bridge.capture
        h.open_capture(bridge, size=BIG)
        screen = QGuiApplication.primaryScreen()
        ctl.frozen.screen = screen
        ctl._watch_display()
        screen.geometryChanged.emit(QRect(0, 0, 10, 10))
        self.assertFalse(ctl.busy or bridge.modal)
        self.assertIn('affichage a changé', bridge._notice)
        self.assertIsNone(ctl._watched)
        h.open_capture(bridge, size=BIG)
        screen.geometryChanged.emit(QRect(0, 0, 10, 10))  # plus connecté : sans effet
        self.assertTrue(ctl.active)
        ctl.cancel(False)

    def test_resume_refused_when_size_changed_and_repositioned_otherwise(self):
        bridge = h.StubBridge()
        ctl = bridge.capture
        ed = h.open_capture(bridge, size=BIG)
        ed.enter_edit((10, 10, 100, 100))
        screen = QGuiApplication.primaryScreen()
        fresh = capture_native.FrozenScreen(screen)
        ctl.frozen.screen, ctl.frozen.name = screen, screen.name()
        ctl.frozen.w, ctl.frozen.h, ctl.frozen.dpr, ctl.frozen.x = fresh.w + 1, fresh.h, fresh.dpr, 999
        ctl.cancel(True)
        ctl.resume()
        self.assertFalse(ctl.busy or bridge.modal)
        self.assertIn('ne peut plus être reprise', bridge._notice)
        ed2 = h.open_capture(bridge, size=BIG)
        ed2.enter_edit((10, 10, 100, 100))
        ctl.frozen.screen, ctl.frozen.name = screen, screen.name()
        ctl.frozen.w, ctl.frozen.h, ctl.frozen.dpr, ctl.frozen.x = fresh.w, fresh.h, fresh.dpr, 999
        ctl.cancel(True)
        ctl.resume()
        self.assertTrue(ctl.active)
        self.assertEqual(ctl.frozen.x, fresh.x, 'la position doit être relue, pas reprise de l’ancienne géométrie')
        ctl.cancel(False)


class AbortAndGrabTests(Patched):
    def test_abort_in_fullscreen_does_not_navigate(self):
        bridge = h.StubBridge()
        ctl = bridge.capture
        h.open_capture(bridge, size=BIG)
        bridge.fullscreen_names = ('test',)
        ctl._abort(CaptureError('boum'))
        self.assertEqual(bridge._notice, 'boum')
        self.assertNotIn(('navigate', 'capture'), bridge.log)
        self.assertFalse(ctl.busy or bridge.modal)
        h.open_capture(bridge, size=BIG)
        bridge.fullscreen_names = ()
        ctl._abort(CaptureError('boum'))
        self.assertIn(('navigate', 'capture'), bridge.log)

    def test_abort_resets_state_even_if_logging_raises(self):
        bridge = h.StubBridge()
        ctl = bridge.capture
        h.open_capture(bridge, size=BIG)

        def boom(error):
            raise RuntimeError('journal')

        ctl._log = boom
        with self.assertRaises(RuntimeError):
            ctl._abort(CaptureError('x'))
        self.assertFalse(ctl.busy or bridge.modal)

    def test_black_grab_in_fullscreen_is_refused(self):
        black = QImage(64, 36, QImage.Format_RGB32)
        black.fill(QColor(0, 0, 0))
        self.assertTrue(capture_native.is_black(black))
        self.assertFalse(capture_native.is_black(h.screen_image()))

        class Fake:
            def grabWindow(self, _):
                return self

            def toImage(self):
                return black

        bridge = h.StubBridge()
        ctl = bridge.capture
        frozen = capture_native.FrozenScreen.__new__(capture_native.FrozenScreen)
        frozen.screen, frozen.name, frozen.x, frozen.y, frozen.w, frozen.h, frozen.dpr = None, 'test', 0, 0, 64, 36, 1.0
        frozen.live_screen = lambda: Fake()
        ctl.frozen = frozen
        old = capture_native.capture_windows.dwm_flush
        capture_native.capture_windows.dwm_flush = lambda: None
        self.addCleanup(lambda: setattr(capture_native.capture_windows, 'dwm_flush', old))
        bridge.fullscreen_names = ('test',)
        with self.assertRaises(CaptureError) as caught:
            ctl._grab('region')
        self.assertIn('plein écran fenêtré', str(caught.exception))


class FocusTests(Patched):
    def test_focus_retries_are_bounded_and_release_the_cursor(self):
        bridge = h.StubBridge()
        with h.Messages():
            ctl, ed = self.shown(bridge)
            pump(seconds=1.0)  # laisse finir les tentatives déclenchées par l'affichage
            self.focus_calls.clear()
            self.clip_calls.clear()
            ctl.focusWindow()
            pump(seconds=1.0)
            self.assertEqual(len(self.focus_calls), len(capture_native.FOCUS_DELAYS_MS))
            self.assertEqual(len(self.clip_calls), len(capture_native.FOCUS_DELAYS_MS))
            self.focus_calls.clear()
            capture_native.foreground_hwnd = lambda: int(overlay_window().winId())
            ctl.focusWindow()
            pump(seconds=1.0)
            self.assertEqual(len(self.focus_calls), 1, 'on s’arrête dès que la fenêtre est au premier plan')
            ctl.cancel(False)

    def test_focus_never_attaches_threads(self):
        import inspect
        self.assertNotIn('AttachThreadInput', inspect.getsource(capture_native.focus_window))


class AltTabTests(Patched):
    def setUp(self):
        super().setUp()
        capture_native.LOST_FOCUS_MS = 20

    def opened(self, bridge, obj=False):
        ctl = bridge.capture
        ed = h.open_capture(bridge, size=BIG)
        if obj:
            ed.add('rect', {'rect': (10, 10, 50, 50)})
        ctl._focus_is_ours = lambda: False
        ctl._opened_at = 0.0  # hors du délai de grâce suivant l'ouverture
        return ctl, ed

    def test_losing_focus_cancels_and_remembers_edit(self):
        bridge = h.StubBridge()
        ctl, ed = self.opened(bridge)
        ed.enter_edit((100, 80, 400, 300))
        ctl._had_focus = True
        ctl._focus_changed(None)
        self.assertTrue(pump(lambda: not ctl.busy))
        self.assertFalse(bridge.modal)
        self.assertTrue(ctl.canResume)

    def test_document_without_crop_is_remembered(self):
        bridge = h.StubBridge()
        ctl, ed = self.opened(bridge)
        ed.doc.objects.append({'id': 1, 'type': 'rect'})
        ctl._had_focus = True
        ctl._focus_changed(None)
        self.assertTrue(pump(lambda: not ctl.busy))
        self.assertTrue(ctl.canResume)

    def test_empty_work_is_not_remembered(self):
        bridge = h.StubBridge()
        ctl, ed = self.opened(bridge)
        ctl.drop_last()
        ctl._had_focus = True
        ctl._focus_changed(None)
        self.assertTrue(pump(lambda: not ctl.busy))
        self.assertFalse(ctl.canResume)

    def test_never_focused_exporting_or_own_window_keeps_open(self):
        bridge = h.StubBridge()
        ctl, ed = self.opened(bridge)
        ctl._focus_changed(None)  # n'a jamais eu le focus
        pump(seconds=0.2)
        self.assertTrue(ctl.active)
        ctl._had_focus, ctl.exporting = True, True
        ctl._focus_changed(None)
        pump(seconds=0.2)
        self.assertTrue(ctl.active)
        ctl.exporting = False
        ctl._focus_is_ours = lambda: True  # boîte d'enregistrement ou autre fenêtre du shell
        ctl._focus_changed(None)
        pump(seconds=0.2)
        self.assertTrue(ctl.active)
        ctl.cancel(False)


class ReviewTests(Patched):
    opened = AltTabTests.opened
    def test_resume_wires_editor_once(self):
        bridge = h.StubBridge()
        ctl = bridge.capture
        ed = h.open_capture(bridge, size=BIG)
        ed.enter_edit((10, 10, 100, 100))
        toasts = []
        ctl.toastChanged.connect(lambda text, arg: toasts.append(arg))
        ctl.cancel(True)
        ctl.resume()
        self.assertTrue(ctl.active)
        ed.hexCopied.emit('#112233')
        self.assertEqual(toasts, ['#112233'])
        ctl.cancel(False)

    def test_save_timer_ignored_after_cancel(self):
        bridge = h.StubBridge()
        ctl = bridge.capture
        h.open_capture(bridge, size=BIG)
        saved = []
        ctl._save = lambda output, gen=None: saved.append(1)
        ctl._deliver('save', QImage())
        ctl.cancel(False)
        pump(seconds=0.2)
        self.assertEqual(saved, [])
        self.assertFalse(ctl.busy or ctl.exporting or bridge.modal)

    def test_focus_loss_inside_grace_waits_then_cancels_if_still_foreign(self):
        capture_native.FOCUS_GRACE_S, capture_native.LOST_FOCUS_MS = 0.4, 20
        bridge = h.StubBridge()
        ctl, ed = self.opened(bridge)
        ctl._opened_at = capture_native.time.monotonic()
        ctl._had_focus = True
        ctl._focus_changed(None)
        pump(seconds=0.2)
        self.assertTrue(ctl.active, 'pas d’annulation pendant le délai de grâce')
        self.assertTrue(pump(lambda: not ctl.busy), 'toujours étranger à la fin du délai : fermeture')

    def test_foreign_foreground_returned_before_grace_end_keeps_open(self):
        capture_native.FOCUS_GRACE_S, capture_native.LOST_FOCUS_MS = 0.3, 20
        bridge = h.StubBridge()
        ctl, ed = self.opened(bridge)
        ctl._opened_at = capture_native.time.monotonic()
        ctl._had_focus = True
        answers = iter([False, True])
        ctl._focus_is_ours = lambda: next(answers, True)
        ctl._focus_changed(None)
        pump(seconds=0.6)
        self.assertTrue(ctl.active)
        ctl.cancel(False)

    def test_pending_focus_retries_defer_the_check(self):
        capture_native.LOST_FOCUS_MS = 20
        bridge = h.StubBridge()
        ctl, ed = self.opened(bridge)
        ctl._focus_until = capture_native.time.monotonic() + 0.3
        ctl._had_focus = True
        ctl._focus_changed(None)
        pump(seconds=0.15)
        self.assertTrue(ctl.active)
        self.assertTrue(pump(lambda: not ctl.busy))

    def test_backend_process_counts_as_ours(self):
        bridge = h.StubBridge()
        bridge.args = SimpleNamespace(backend_pid=4242)
        ctl = bridge.capture
        with mock.patch.object(capture_native, 'QGuiApplication') as app:
            app.focusWindow.return_value = None
            self.assertTrue(ctl._focus_is_ours())
            capture_native.foreground_pid = lambda: 777
            self.assertFalse(ctl._focus_is_ours())

    def rearmed(self, path):
        capture_native.WATCH_MS = capture_native.RETRY_MS = 30
        bridge = h.StubBridge()
        ctl = bridge.capture
        h.open_capture(bridge, size=BIG)
        ctl.watchdog = True
        ctl._window = lambda: None
        with mock.patch.object(capture_native.QFileDialog, 'getSaveFileName', return_value=(path, '')):
            ctl._deliver('save', QImage())
            self.assertTrue(pump(lambda: ctl.active))
            self.assertTrue(pump(lambda: not ctl.busy), 'le contrôle de présence doit être réarmé après la boîte d’enregistrement')
        self.assertFalse(bridge.modal)

    def test_save_cancelled_dialog_rearms_watchdog(self):
        self.rearmed('')

    def test_save_failure_rearms_watchdog(self):
        self.rearmed('Z:/dossier/inexistant/x.png')

    def test_unwatch_survives_destroyed_screen(self):
        bridge = h.StubBridge()
        ctl = bridge.capture

        class Dead:
            @property
            def geometryChanged(self):
                raise RuntimeError('Internal C++ object already deleted')

        ctl._watched = (Dead(),)
        ctl._unwatch_display()
        self.assertIsNone(ctl._watched)


if __name__ == '__main__':
    unittest.main()
