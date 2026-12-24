# Python 3.12 / capture_native.py / Contrôleur de capture : écran gelé, éditeur, export (copie vérifiée, PNG, épingle, OCR) et reprise.
import ctypes
import os
import time
import traceback
import uuid
from PySide6.QtCore import QCoreApplication, QObject, Property, QStandardPaths, Qt, QTimer, Signal, Slot, qWarning
from PySide6.QtGui import QGuiApplication, QImage
from PySide6.QtQml import qmlRegisterType
from PySide6.QtQuick import QQuickImageProvider
from PySide6.QtWidgets import QFileDialog
import capture_clipboard
import capture_document
import capture_frame
import capture_render
import capture_windows
from capture_editor import CaptureEditor
from capture_errors import CaptureError  # noqa: F401  (réexporté)
from capture_item import CaptureCanvas

qmlRegisterType(CaptureCanvas, 'Winlestia.Capture', 1, 0, 'CaptureCanvas')

MIN_DELAY_MS = 250  # le panneau doit avoir fini de se masquer ; ensuite on attend qu'il soit réellement invisible
POLL_MS, SETTLE_MS, HIDE_TIMEOUT_S = 40, 60, 3
TOAST_MS = 700
RESUME_S = 600
GENERIC_ERROR = 'La capture a échoué. Les détails sont dans frontend.log.'
WATCH_MS, RETRY_MS, START_DEADLINE_MS = 1200, 600, 5000  # fenêtre présente ? ; second contrôle ; délai maximal de `pending`
FOCUS_DELAYS_MS = (0, 80, 200, 400)  # tentatives de focus (bornées) quand un jeu garde le premier plan
FOCUS_GRACE_S = 1.0  # après l'ouverture, un premier plan étranger n'annule qu'à la fin de ce délai (si toujours là)
LOST_FOCUS_MS = 300  # perte d'activation au profit d'un autre processus avant fermeture
DISPLAY_CHANGED = 'L’affichage a changé : capture fermée.'


def _user32():
    user = ctypes.WinDLL('user32')  # instance privée : ne touche pas aux prototypes partagés
    user.GetForegroundWindow.restype = ctypes.c_void_p
    user.GetWindowThreadProcessId.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
    for name in ('BringWindowToTop', 'SetForegroundWindow', 'SetFocus'):
        getattr(user, name).argtypes = [ctypes.c_void_p]
    user.ClipCursor.argtypes = [ctypes.c_void_p]
    return user


def foreground_hwnd():
    """Fenêtre au premier plan (0 si inconnue). Remplaçable en test ; ne lève jamais."""
    try:
        return int(_user32().GetForegroundWindow() or 0)
    except Exception:
        return 0


def foreground_pid():
    """Processus propriétaire de la fenêtre au premier plan (0 si inconnu). Remplaçable en test ; ne lève jamais."""
    try:
        user, pid = _user32(), ctypes.c_uint32(0)
        hwnd = user.GetForegroundWindow()
        if hwnd:
            user.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        return int(pid.value)
    except Exception:
        return 0


def focus_window(window):
    """Remplaçable en test ; ne lève jamais. Jamais d'AttachThreadInput vers le fil d'un jeu (antitriche) : SetForegroundWindow seul."""
    try:
        if window is not None:
            user, hwnd = _user32(), ctypes.c_void_p(int(window.winId()))
            user.BringWindowToTop(hwnd)
            user.SetForegroundWindow(hwnd)
            user.SetFocus(hwnd)
    except Exception as error:
        qWarning(f'capture: focus impossible : {error!r}')


def release_cursor():
    """Libère le confinement du curseur posé par un jeu et s'assure que le curseur est affiché. Remplaçable en test ; ne lève jamais."""
    try:
        user = _user32()
        user.ClipCursor(None)
        for _ in range(20):
            if user.ShowCursor(True) >= 0:
                break
    except Exception as error:
        qWarning(f'capture: curseur non libéré : {error!r}')


def is_black(image):
    """Image uniformément noire (échantillon 32x18) : un jeu qui n'expose pas son image."""
    small = image.scaled(32, 18, Qt.IgnoreAspectRatio, Qt.FastTransformation).convertToFormat(QImage.Format_RGB32)
    return all(max(c.red(), c.green(), c.blue()) <= 2 for c in (small.pixelColor(x, y) for y in range(small.height())
        for x in range(small.width())))


class CaptureProvider(QQuickImageProvider):
    def __init__(self):
        super().__init__(QQuickImageProvider.Image)
        self.image = QImage()

    def requestImage(self, name, size, requested):
        size.setWidth(self.image.width())
        size.setHeight(self.image.height())
        return self.image


class FrozenScreen:
    """Écran utilisé pour la capture, figé au lancement : géométrie, ratio et nom ne bougent plus si le curseur change d'écran."""

    def __init__(self, screen):
        geometry = screen.geometry()
        self.screen, self.name = screen, screen.name()
        self.x, self.y, self.w, self.h = geometry.x(), geometry.y(), geometry.width(), geometry.height()
        self.dpr = float(screen.devicePixelRatio())

    def live_screen(self):
        """L'objet QScreen d'origine s'il existe encore (même nom), sinon l'écran principal."""
        found = next((s for s in QGuiApplication.screens() if s.name() == self.name), None)
        return found or QGuiApplication.primaryScreen()


def normalize_region(region):
    """QRectF/QRect, dict (x,y,width,height), QJSValue ou liste de 4 nombres -> (x, y, largeur, hauteur) en flottants."""
    if hasattr(region, 'toVariant'):
        region = region.toVariant()
    if callable(getattr(region, 'width', None)):
        return float(region.x()), float(region.y()), float(region.width()), float(region.height())
    if isinstance(region, dict):
        pick = lambda *keys: float(next(region[k] for k in keys if k in region))  # noqa: E731
        return pick('x'), pick('y'), pick('width', 'w'), pick('height', 'h')
    if isinstance(region, (list, tuple)) and len(region) == 4:
        return tuple(float(v) for v in region)
    raise CaptureError('Sélectionne une zone plus grande.')


def document_from_strokes(strokes):
    """Anciens traits {tool,color,width,points:[{x,y}]} -> document ; garde l'ancien contrat d'export utilisable."""
    if hasattr(strokes, 'toVariant'):
        strokes = strokes.toVariant()
    doc = capture_document.Document()
    for stroke in strokes or []:
        points = tuple((float(p['x']), float(p['y'])) for p in stroke.get('points', []))
        if not points:
            continue
        light = stroke.get('tool') == 'highlight'
        width = float(stroke.get('width', 4))
        doc.add('highlighter' if light else 'pen', {'points': points},
                {'color': str(stroke.get('color', '#9d4d3a')), 'width': width / 4 if light else width})
    return doc


def render_capture(image, region, strokes, logical_size):
    """Image finale pour une zone et des traits donnés (compatibilité) ; lève CaptureError si la capture est vide."""
    if image.isNull():
        raise CaptureError('Aucune capture disponible.')
    return capture_render.render_content(image, document_from_strokes(strokes), normalize_region(region), logical_size)


class CaptureController(QObject):
    changed = Signal()
    toastChanged = Signal(str, str)
    resumeChanged = Signal()

    def __init__(self, bridge):
        super().__init__(bridge)
        self.bridge = bridge
        self.provider = CaptureProvider()
        self.active = self.pending = self.exporting = self.quick = self.ocr = False
        self.revision = 0
        self.error = ''
        self.frozen = self.editor = None
        self._last = self._last_region = None
        self.clipboard_api = capture_clipboard.default_api()
        self._drop_timer = None
        self._owns_modal = False  # le modal n'est relâché que s'il a été posé par la capture
        self._gen = 0  # jetons des minuteurs : une capture plus récente invalide les anciens
        self._had_focus = self._focus_connected = False
        self._opened_at = self._focus_until = 0.0
        self._watched = None
        self.watchdog = True

    logical = property(lambda s: (s.frozen.w, s.frozen.h) if s.frozen else (max(1, s.provider.image.width()),
        max(1, s.provider.image.height())))
    visible = Property(bool, lambda s: s.active, notify=changed)
    busy = Property(bool, lambda s: s.active or s.pending, notify=changed)
    source = Property(str, lambda s: f'image://capture/{s.revision}', notify=changed)
    textOnly = Property(bool, lambda s: s.ocr, notify=changed)
    quickMode = Property(bool, lambda s: s.quick, notify=changed)
    errorText = Property(str, lambda s: s.error, notify=changed)
    screenX = Property(int, lambda s: s.frozen.x if s.frozen else 0, notify=changed)
    screenY = Property(int, lambda s: s.frozen.y if s.frozen else 0, notify=changed)
    screenWidth = Property(int, lambda s: s.frozen.w if s.frozen else 1, notify=changed)
    screenHeight = Property(int, lambda s: s.frozen.h if s.frozen else 1, notify=changed)
    screenName = Property(str, lambda s: s.frozen.name if s.frozen else '', notify=changed)
    editorObject = Property(QObject, lambda s: s.editor, notify=changed)
    canResume = Property(bool, lambda s: bool(s._last) and time.monotonic() - s._last[2] < RESUME_S, notify=resumeChanged)

    # --- journal et messages ---------------------------------------------------------------------------------------------
    def _log(self, error):
        qWarning('capture: ' + ''.join(traceback.format_exception(type(error), error, error.__traceback__)))

    def _fail(self, error):
        """Garde la capture ouverte et le travail intact, affiche le message et journalise (frontend.log)."""
        self._log(error)
        self.error = str(error) if isinstance(error, CaptureError) else GENERIC_ERROR
        self.exporting = False
        self.quick = False
        self.active = self.editor is not None or self.active
        self.changed.emit()

    def _notice(self, text):
        self.bridge._notice = text
        self.bridge.noticeChanged.emit()

    def _toast(self, text, arg=''):
        self.toastChanged.emit(text, arg)

    @Slot()
    def dismissError(self):
        if self.error:
            self.error = ''
            self.changed.emit()

    # --- démarrage ---------------------------------------------------------------------------------------------------------
    @Slot(str)
    def start(self, mode):
        if self.active or self.pending:
            return self._toggle(mode)
        if self.bridge.modal:
            return  # un autre élément (enregistrement de raccourci…) détient le modal
        self.error = ''
        self.pending = True
        self._gen += 1
        gen = self._gen
        try:
            self.frozen = FrozenScreen(self.bridge._screen or QGuiApplication.primaryScreen())
        except Exception as error:
            self.pending = False
            return self._abort(error)
        qWarning(f'capture: start mode={mode} screen={self.frozen.name}')
        self.changed.emit()
        self.bridge.closePanel()
        self.bridge.force_dock = 0
        self.bridge.modal = self._owns_modal = True
        self._watch_display()
        self.bridge.shellEvent.emit('dockHide')
        QTimer.singleShot(START_DEADLINE_MS, lambda: self._start_deadline(gen))
        deadline = time.monotonic() + HIDE_TIMEOUT_S

        def hidden():
            return not ((self.bridge.top and self.bridge.top.isVisible()) or (self.bridge.dock and self.bridge.dock.isVisible()))

        def poll():
            if gen != self._gen:
                return  # capture fermée ou relancée entre-temps
            try:
                if not hidden():
                    if time.monotonic() >= deadline:
                        raise CaptureError('Le panneau ne s’est pas masqué. Relance la capture.')
                    QTimer.singleShot(POLL_MS, poll)
                else:
                    QTimer.singleShot(SETTLE_MS, lambda: gen == self._gen and self._guarded(self._grab, mode))
            except Exception as error:
                self._abort(error)

        QTimer.singleShot(MIN_DELAY_MS, poll)

    def _start_deadline(self, gen):
        """`pending` ne survit jamais à son délai : sinon le shell resterait bloqué en mode modal."""
        if gen == self._gen and self.pending:
            self._abort(CaptureError('La capture a pris trop de temps. Relance-la.'))

    def _toggle(self, mode):
        """Ctrl+F3 pendant une capture : ferme, ramène la fenêtre, ou repart de zéro si la capture est coincée."""
        window = self._window()
        if self.active and window is not None:
            if self._is_foreground(window):
                return self.cancel(True, 'toggle')
            return self.focusWindow()
        if self.pending and not self.active:
            return self.cancel(False, 'toggle')
        self.cancel(True, 'stuck')
        self.start(mode)

    def _window(self):
        return next((w for w in QGuiApplication.topLevelWindows() if w.objectName() == 'captureWindow' and w.isVisible()), None)

    @staticmethod
    def _is_foreground(window):
        return int(window.winId()) == foreground_hwnd()

    def _guarded(self, step, *args):
        try:
            step(*args)
        except Exception as error:
            self._abort(error)

    def _abort(self, error):
        name = self.frozen.name if self.frozen else ''
        self.cancel(False, 'error')  # d'abord : modal, active et pending sont remis à zéro quoi qu'il arrive ensuite
        self._log(error)
        self._notice(str(error) if isinstance(error, CaptureError) else GENERIC_ERROR)
        if name not in getattr(self.bridge, 'fullscreen_names', ()):  # pas de panneau par-dessus un jeu : l'avis suffit
            self.bridge.navigate('capture')

    def _grab(self, mode):
        frozen = self.frozen
        capture_windows.dwm_flush()
        image = frozen.live_screen().grabWindow(0).toImage()
        if image.isNull():
            raise CaptureError('Windows ne permet pas cette capture.')
        image = image.convertToFormat(QImage.Format_RGB32)
        image.setDevicePixelRatio(1)
        if frozen.name in getattr(self.bridge, 'fullscreen_names', ()) and is_black(image):
            raise CaptureError('Ce jeu n’expose pas son image à la capture (écran noir).'
                               ' Passe-le en plein écran fenêtré (sans bordure), puis relance.')
        backend = getattr(getattr(self.bridge, 'args', None), 'backend_pid', 0)
        found = capture_windows.collect(frozen.name, (frozen.x, frozen.y, frozen.w, frozen.h), frozen.dpr, {backend} if backend else ())
        last = self._last_region
        region = last[0] if last and last[1:] == (frozen.name, frozen.w, frozen.h) else None
        self.quick = mode == 'screen'
        self._open(CaptureEditor(image, (frozen.w, frozen.h), found, region, mode == 'text'))
        if self.quick:
            self.editor.take_all()
            self.act('copy')

    def _open(self, editor):
        self.editor = editor
        if not getattr(editor, '_capture_wired', False):  # la reprise réutilise l'éditeur : un seul branchement
            editor._capture_wired = True
            editor.action.connect(self.act)
            editor.hexCopied.connect(lambda hex_code: self._toast('Couleur copiée', hex_code))
        self.provider.image = editor.image
        self.ocr = editor.ocr
        self.revision += 1
        self.pending = False
        self.active = True
        self._had_focus = False
        self._opened_at = time.monotonic()
        if not self._focus_connected:
            self._focus_connected = True
            QGuiApplication.instance().focusWindowChanged.connect(self._focus_changed)
        qWarning('capture: opened')
        self.changed.emit()
        self._arm_watchdog()

    def _arm_watchdog(self):
        if self.watchdog:
            gen = self._gen
            QTimer.singleShot(WATCH_MS, lambda: self._present(gen, False))

    def _present(self, gen, retried):
        """La fenêtre de capture doit exister : sinon un second essai, puis fermeture propre (jamais d'état modal sans fenêtre)."""
        if gen != self._gen or not self.active:
            return
        window = self._window()
        if window is not None and window.isExposed():
            return
        if retried:
            qWarning('capture: fenêtre absente')
            self._notice('La capture n’a pas pu s’afficher. Relance-la.')
            return self.cancel(False, 'window-missing')
        for candidate in QGuiApplication.topLevelWindows():
            if candidate.objectName() == 'captureWindow':
                candidate.show()
        QTimer.singleShot(RETRY_MS, lambda: self._present(gen, True))

    @Slot()
    def windowLost(self):
        """La fenêtre s'est cachée alors que la capture est ouverte (fermeture système, changement de mode d'affichage)."""
        if self.active:
            self.cancel(True, 'window-lost')

    # --- perte d'activation et changement d'affichage --------------------------------------------------------------------
    def _focus_changed(self, window):
        if window is not None and window.objectName() == 'captureWindow':
            self._had_focus = True
        elif self._had_focus and self.active and not self.exporting:
            gen = self._gen
            QTimer.singleShot(LOST_FOCUS_MS, lambda: self._focus_check(gen))

    def _focus_check(self, gen, final=False):
        if gen != self._gen or not self.active or self.exporting or self._focus_is_ours():
            return
        # Ouverture ou tentatives de focus en cours : le jeu peut encore rendre le premier plan, on revérifie une fois à la fin.
        wait = max(self._opened_at + FOCUS_GRACE_S, self._focus_until) - time.monotonic()
        if wait > 0 and not final:
            return QTimer.singleShot(int(wait * 1000) + 1, lambda: self._focus_check(gen, True))
        self.cancel(True, 'focus-lost')

    def _focus_is_ours(self):
        """Une fenêtre à nous (boîte d'enregistrement…), le backend ou un premier plan inconnu : on ne ferme pas."""
        backend = getattr(getattr(self.bridge, 'args', None), 'backend_pid', 0)
        return QGuiApplication.focusWindow() is not None or foreground_pid() in (0, os.getpid(), backend)

    def _watch_display(self):
        self._unwatch_display()
        app = QGuiApplication.instance()
        screen = self.frozen.screen if self.frozen else None
        app.screenRemoved.connect(self._display_changed)
        app.primaryScreenChanged.connect(self._display_changed)
        if screen is not None:
            screen.geometryChanged.connect(self._display_changed)
        self._watched = (screen,)

    def _unwatch_display(self):
        if not self._watched:
            return
        screen, self._watched = self._watched[0], None
        app = QGuiApplication.instance()
        for source in (lambda: app.screenRemoved, lambda: app.primaryScreenChanged,
            lambda: screen.geometryChanged if screen is not None else None):
            try:  # l'écran peut déjà être détruit : même l'accès au signal peut lever
                signal = source()
                if signal is not None:
                    signal.disconnect(self._display_changed)
            except (RuntimeError, TypeError):
                pass

    def _display_changed(self, *args):
        if self.active or self.pending:
            self._notice(DISPLAY_CHANGED)
            self.cancel(True, 'display-changed')

    # --- reprise de la dernière capture --------------------------------------------------------------------------------
    def _remember(self):
        ed = self.editor
        if ed is None or (ed.crop is None and not ed.doc.objects):
            return
        ed.pick = ed.help = False
        self._last = (ed, self.frozen, time.monotonic())
        if ed.crop is not None:
            self._last_region = (ed.crop, self.frozen.name, self.frozen.w, self.frozen.h)
        if self._drop_timer is None:
            self._drop_timer = QTimer(self)
            self._drop_timer.setSingleShot(True)
            self._drop_timer.timeout.connect(self.drop_last)
        self._drop_timer.start(RESUME_S * 1000)
        self.resumeChanged.emit()

    @Slot()
    def focusWindow(self):
        """Donne le focus clavier à la fenêtre de capture (le shell n'est pas au premier plan quand Ctrl+F3 arrive du backend)."""
        self._focus_until = time.monotonic() + FOCUS_DELAYS_MS[-1] / 1000 + 0.1
        self._focus_try(self._gen, 0)

    def _focus_try(self, gen, attempt):
        """Quelques tentatives bornées : un jeu plein écran garde parfois le premier plan. Sinon un clic dans la fenêtre l'active."""
        if gen != self._gen or not self.active:
            return
        window = self._window()
        if window is None:
            return
        release_cursor()
        focus_window(window)
        if attempt + 1 < len(FOCUS_DELAYS_MS) and not self._is_foreground(window):
            delay = FOCUS_DELAYS_MS[attempt + 1] - FOCUS_DELAYS_MS[attempt]
            QTimer.singleShot(delay, lambda: self._focus_try(gen, attempt + 1))

    @Slot()
    def drop_last(self):
        """Libère la dernière capture (image comprise) : appelé après 10 minutes ou à la reprise."""
        if self._drop_timer:
            self._drop_timer.stop()
        if self._last:
            self._last = None
            self.resumeChanged.emit()

    @Slot()
    def resume(self):
        if self.active or self.pending or self.bridge.modal or not self.canResume:
            return
        editor, frozen = self._last[0], self._last[1]
        self.drop_last()
        self.error = ''
        self.quick = False
        self.frozen = self._current_frozen(frozen)
        if self.frozen is None:
            return self._notice('L’affichage a changé : la capture ne peut plus être reprise.')
        self._gen += 1
        self.bridge.closePanel()
        self.bridge.force_dock = 0
        self.bridge.modal = self._owns_modal = True
        self._watch_display()
        self.bridge.shellEvent.emit('dockHide')
        editor.editing, editor.drag = None, None
        self._open(editor)

    @staticmethod
    def _current_frozen(frozen):
        """Écran de la capture reprise relu maintenant (position à jour) ; None si sa taille ou son ratio ont changé."""
        if frozen.screen is None:
            return frozen  # écran inconnu (tests)
        fresh = FrozenScreen(frozen.live_screen())
        return fresh if (fresh.w, fresh.h, fresh.dpr) == (frozen.w, frozen.h, frozen.dpr) else None

    # --- fermeture ---------------------------------------------------------------------------------------------------------
    @Slot()
    def cancel(self, remember=True, reason='close'):
        busy = self.active or self.pending
        # D'abord les états qui bloquent le shell : rien de ce qui suit ne doit pouvoir les laisser en place.
        self.active = self.pending = self.exporting = self.quick = False
        if self._owns_modal:
            self.bridge.modal = self._owns_modal = False
        self._gen += 1
        try:
            if busy:
                qWarning(f'capture: cancelled reason={reason} remember={bool(remember)}')
            if remember:
                self._remember()
            self._unwatch_display()
            if self._focus_connected:
                self._focus_connected = False
                QGuiApplication.instance().focusWindowChanged.disconnect(self._focus_changed)
        finally:
            self.provider.image = QImage()
            self.editor = None
            self.revision += 1
            self.error = ''
            self.changed.emit()

    # --- export ------------------------------------------------------------------------------------------------------------
    def _render(self):
        ed = self.editor
        if ed.crop is None:
            raise CaptureError('Sélectionne une zone plus grande.')
        output = capture_render.render_content(ed.image, ed.doc, ed.crop, ed.size)
        return capture_frame.compose_frame(output, ed.frame_colors, ed.scale[0]) if ed.frame else output

    @Slot(str)
    def act(self, action):
        if action == 'close':
            return self.cancel()
        if self.editor is None or self.exporting:
            return
        self.error = ''
        try:
            self._deliver(action, self._render())
        except Exception as error:
            self._fail(error)

    @Slot(str, 'QVariant', 'QVariant')
    def export(self, action, region, strokes):
        """Contrat historique (zone + traits) : même chaîne de rendu et de livraison que l'éditeur."""
        try:
            self._deliver(action, render_capture(self.provider.image, region, strokes, self.logical))
        except Exception as error:
            self._fail(error)

    def _deliver(self, action, output):
        if action == 'save':
            self.active = False
            self.changed.emit()
            gen = self._gen
            QTimer.singleShot(30, lambda: gen == self._gen and self._guarded(self._save, output, gen))
        elif action in ('pin', 'ocr'):
            folder = self.bridge.config_path / 'captures'
            folder.mkdir(parents=True, exist_ok=True)
            path = folder / (uuid.uuid4().hex + '.png')
            if not output.save(str(path), 'PNG'):
                raise CaptureError('Impossible de préparer la capture.')
            self.bridge.action('captureExport', {'path': str(path), 'action': action})
            self.cancel()
        else:
            self.exporting = True
            token = self.revision
            capture_clipboard.copy_with_retry(QGuiApplication.clipboard(), output, lambda ok: self._copied(ok, token),
                api=self.clipboard_api)

    def _copied(self, ok, token):
        if token != self.revision:
            return
        if not ok:
            return self._fail(CaptureError('Impossible de copier l’image : le presse-papiers est occupé. Réessaie.'))
        self.exporting = False
        self._notice('Capture copiée')
        self._toast('Capture copiée')
        QTimer.singleShot(TOAST_MS, lambda: token == self.revision and self.cancel())

    def _save(self, output, gen=None):
        folder = QStandardPaths.writableLocation(QStandardPaths.PicturesLocation)
        name = f'{folder}/Capture {time.strftime("%Y-%m-%d %H-%M-%S")}.png'
        path, _ = QFileDialog.getSaveFileName(None, QCoreApplication.translate('', 'Enregistrer la capture'), name,
            QCoreApplication.translate('', 'Image PNG (*.png)'))
        if gen is not None and gen != self._gen:
            return  # fermée pendant la boîte de dialogue : cancel() a déjà tout remis à zéro
        if not path:
            self.active = self.editor is not None
            self.changed.emit()
            return self._arm_watchdog() if self.active else None
        if not path.lower().endswith('.png'):
            path += '.png'
        if not output.save(path, 'PNG'):
            self.active = True
            self._fail(CaptureError('Impossible d’enregistrer la capture.'))
            return self._arm_watchdog()
        self._notice('Capture enregistrée')
        self.cancel()
