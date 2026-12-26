"""Bridge QML : état de l'interface, actions et slots exposés au QML.

Les signaux et toutes les Property à notification restent ici : PySide ne relie un signal de
notification que s'il est défini dans la même classe. Les slots et la logique par domaine vivent
dans les mixins bridge_*.py.
"""
from __future__ import annotations
import ctypes
import json
import os
from PySide6.QtCore import Property, QEvent, QObject, QPointF, QTimer, Signal, Slot
from PySide6.QtGui import QCursor
from PySide6.QtWidgets import QApplication
import app_state
import panel_profile
import warm_render
from ui_scale import clamp_multiplier, final_scale, ui_scale_for_screen
from app_state import CONFIG, ROOT
from bridge_actions import ActionMixin
from bridge_assets import AssetMixin
from bridge_client import PipeClient
from bridge_dictation import DictationMixin
from bridge_link import LinkBridge, link_state
from bridge_lyrics import LyricsMixin
from bridge_palette import PaletteMixin
from bridge_pointer import PointerMixin
from bridge_shortcuts import ShortcutMixin
from bridge_state import StateMixin
from bridge_theme import ThemeMixin
from bridge_tutorial import TutorialMixin
from bridge_glass import GlassMixin, clarity
from bridge_wallpaper import WallpaperMixin
from bridge_weather import WeatherMixin
from bridge_winjets import WinjetsBridge
from capture_native import CaptureController
from lock_shot import LockShotProvider
from overview_native import OverviewController
from alttab_native import AltTabController
from custom_palette import make_palette
from foreground_memory import ForegroundMemory
from interaction import EdgePolicy
from live_model import LiveListModel
from wallpaper_theme import WallpaperTheme
from win_native import user32
from windows_player import WindowsPlayer


class Bridge(
    QObject,
    ThemeMixin,
    PaletteMixin,
    WallpaperMixin,
    GlassMixin,
    ShortcutMixin,
    ActionMixin,
    AssetMixin,
    WeatherMixin,
    DictationMixin,
    LyricsMixin,
    StateMixin,
    PointerMixin,
    TutorialMixin,
):
    colorPicked = Signal(str)
    appMenuRequested = Signal('QVariant', float, float)  # lanceur -> menu d'application du dock

    lockActivity = Signal()
    LOCK_ACTIVITY = frozenset({QEvent.MouseMove, QEvent.MouseButtonPress, QEvent.TouchBegin, QEvent.KeyPress,
                               QEvent.Wheel})

    surfaceChanged = Signal()

    panelAnimatingChanged = Signal()

    # `changed` : « une section de l'état a changé », pour les abonnés Python (verre, masques, winjets, thème, visite).
    # Aucune propriété QML ne s'y lie : chacune notifie le signal de sa section (voir SECTION_SIGNALS, bridge_state.py).
    changed = Signal()

    settingsChanged = Signal()  # réglages et tout ce qui en découle (thème, palette, langue)
    controlsChanged = Signal()
    quickChanged = Signal()
    lockChanged = Signal()
    socialChanged = Signal()
    bookmarksChanged = Signal()
    linkChanged = Signal()
    musicChanged = Signal()
    peripheralsChanged = Signal()
    desktopsChanged = Signal()
    trayMenuChanged = Signal()
    iconsChanged = Signal()
    weatherChanged = Signal()
    pickChanged = Signal()

    perfChanged = Signal()

    frameChanged = Signal()

    screensChanged = Signal()

    spectrumChanged = Signal()

    audioBarsChanged = Signal()

    catalogChanged = Signal()

    dockChanged = Signal()
    statsChanged = Signal()

    dockReadyChanged = Signal()

    clipboardChanged = Signal()

    noticeChanged = Signal()
    engineNotice = Signal(str)

    sessionRequested = Signal(str)

    searchChanged = Signal()

    navigationRequested = Signal(str)

    weatherResult = Signal(dict)

    windowChanged = Signal()

    geometryChanged = Signal()

    uiScaleChanged = Signal()

    shellEvent = Signal(str)

    tabRequested = Signal(int)

    dictationChanged = Signal()

    tutorialPendingChanged = Signal()

    tutorialRequested = Signal()
    tutorialScreenChanged = Signal()
    tutorialAborted = Signal()

    dictationKeyCaptured = Signal(int)

    wallpapersReady = Signal()
    glassChanged = Signal()
    glassBuilt = Signal(str, object)
    glassSettingChanged = Signal()

    wallpaperPickerChanged = Signal()

    wallpaperThumbReady = Signal(str, str)

    # Sources de la palette : fenêtres ouvertes (demandées à l'ouverture, oubliées à la fermeture) et index de
    # fichiers (temporisé, la requête la plus récente gagne grâce au numéro de génération).
    fileChanged = Signal()

    _windows = []

    _panel_animating = False
    _warm_running = False

    _file_gen = 0

    _file_term = ''

    _file_items = []

    _file_status = 'idle'

    _file_sent = False

    _file_timer = None

    def __init__(self, args):
        super().__init__()
        self.surface_scene = None
        self.surface_live = False
        self.lock_windows = []
        self.lockshots = LockShotProvider()
        self.args = args
        self._window = None
        self._state = {}
        self._pending_controls = {}
        self._pending_displays = {}
        self._pending_audio = {}
        self._icon_requests = {}
        self._dark = False
        self._player = WindowsPlayer(self)
        self.top = None
        self.dock = None
        self.social_win = None
        self.away_social = 0
        self.bookmarks_win = None
        self.away_bookmarks = 0
        self.last_reply = 0
        self.peek_until = 0
        self.away_top = 0
        self.away_dock = 0
        self.force_dock = 0
        self.top_seen = False
        self.foreground = ForegroundMemory((os.getpid(), args.backend_pid))
        self._activation = 0
        self._palette_fresh = False
        self._screen = QApplication.primaryScreen()
        self.client = PipeClient(args.pipe)
        self.client.received.connect(self.update_state)
        self.client.start()
        self._dict = {'state': 'idle', 'level': 0.0, 'levels': [0.0] * 32, 'lang': '', 'text': '', 'error': ''}
        self._dict_stopped = False
        self._dict_until = 0
        self._dict_area = {'x': 0, 'y': 0, 'width': 0, 'height': 0}
        self.dictation_timer = QTimer(self)
        self.dictation_timer.setInterval(33)
        self.dictation_timer.timeout.connect(self.dictation_tick)
        self.pointer = QTimer(self)
        self.pointer.setInterval(90)
        self.pointer.timeout.connect(self.poll_pointer)
        self.pointer.start()
        self._weather = {}
        self.weather_busy = False
        self.weather_at = 0
        self.modal = False
        self.weatherResult.connect(self.weather_ready)
        self.edge_policy = EdgePolicy()
        self._results = []
        self.query = ''
        self.opening_until = 0
        self.mode = 'dashboard'
        self.workspace_board = 'apps'
        self.health_at = 0
        self._notice = ''
        self.navigation_epoch = 0
        self.recording_kind = None
        self.walltheme = WallpaperTheme(self)
        self.walltheme.changed.connect(self.theme_ready)
        self.init_glass()
        self.fullscreen_names = ()
        self.maximized_names = ()
        self.quiet_on = False
        self.quiet_forced = 'auto'
        self._bars_want = False
        self._bars_refs = 0
        self._media_refs = 0
        self._theme_revision = 0
        self._auto_scale = self.measure_ui_scale()
        self._ui_scale = final_scale(self._auto_scale, self.ui_scale_percent())
        self._surface_scale = self._ui_scale
        # Changement d'écran (bridge_pointer, écran retiré) : le thème suivant le fond d'écran dépend de _screen.
        self.geometryChanged.connect(self.settingsChanged)
        self.geometryChanged.connect(self.refresh_ui_scale)
        self.screensChanged.connect(self.refresh_ui_scale)
        self.changed.connect(self.refresh_ui_scale)
        QApplication.instance().primaryScreenChanged.connect(lambda _screen: self.refresh_ui_scale())
        QApplication.instance().screenAdded.connect(self.screen_list_changed)
        QApplication.instance().screenRemoved.connect(self.screen_list_changed)
        self._watched_screens = set()
        for display in QApplication.screens():
            self.watch_display(display)
        try:
            self.city = json.loads((CONFIG / 'weather.json').read_text(encoding='utf-8')).get('city', '')
        except (OSError, ValueError):
            self.city = ''
        self._winjets = WinjetsBridge(self)
        self._link_tools = LinkBridge(self)
        self.init_tutorial()
        self.tutorial_ready = False
        self.geometryChanged.connect(self.tutorialScreenChanged)
        self.screensChanged.connect(self.tutorialScreenChanged)
        self.changed.connect(self.tutorial_check)
        self.frameChanged.connect(self.tutorial_check)

    # Winjets : géométrie, expressions et actions (bridge_winjets.py), lues par qml/winjets/ et la page Réglages.
    winjets = Property(QObject, lambda s: s._winjets, constant=True)

    # Winlestia Link : état poussé `link` normalisé (bridge_link.link_state) et actions locales (sélecteurs, envoi).
    link = Property('QVariantMap', lambda s: link_state(s._state.get('link')), notify=linkChanged)
    linkTools = Property(QObject, lambda s: s._link_tools, constant=True)
    # Reconnaissance musicale : état poussé `music` (écoute, résultat, historique), lu par la carte Média du tableau de bord.
    music = Property('QVariantMap', lambda s: s._state.get('music') or {}, notify=musicChanged)

    languageMode = Property(str, lambda s: app_state.TRANSLATOR.mode, notify=settingsChanged)

    language = Property(str, lambda s: app_state.TRANSLATOR.language, notify=settingsChanged)

    @Slot(QObject)
    def registerLockWindow(self, window):
        if window is not None and window not in self.lock_windows:
            self.lock_windows.append(window)
            if isinstance(window, QObject):
                window.installEventFilter(self)
            if getattr(self, 'glass', None):
                self.glass.request_sync()  # passe devant sans attendre le filet lent

    @Slot(QObject)
    def unregisterLockWindow(self, window):
        if window in self.lock_windows:
            self.lock_windows.remove(window)

    def eventFilter(self, watched, event):
        """Activité sur une fenêtre de verrouillage : signalée, jamais consommée."""
        if event.type() in self.LOCK_ACTIVITY:
            self.lockActivity.emit()
        return False

    def live_lock_windows(self):
        """Fenêtres de verrouillage encore visibles (le verrou est engagé tant qu'il en existe)."""
        live = []
        for window in self.lock_windows:
            try:
                if window.isVisible():
                    live.append(window)
            except RuntimeError:
                pass
        return live

    @Slot(QObject)
    def focusLockWindow(self, window):
        try:
            from native_glass import focus_native_window

            focus_native_window(int(window.winId()))
        except Exception:
            pass

    @Slot(str)
    def setLanguage(self, mode):
        app_state.TRANSLATOR.select(mode)
        self.notify_all()
        self.engine.retranslate()

    @Property(bool, constant=True)
    def hibernateAvailable(self):
        try:
            caps = ctypes.create_string_buffer(
                76
            )  # SYSTEM_POWER_CAPABILITIES; byte 6 = SystemS4, byte 8 = HiberFilePresent
            return bool(ctypes.windll.powrprof.GetPwrCapabilities(caps)) and caps.raw[8] != 0 and caps.raw[6] != 0
        except Exception:
            return False

    themeRevision = Property(int, lambda s: s._theme_revision, notify=frameChanged)

    fullscreenScreens = Property('QVariantList', lambda s: list(s.fullscreen_names), notify=frameChanged)

    _theme_pending = None

    themeMode = Property(
        str,
        lambda s: s._theme_pending or s._state.get('settings', {}).get('themeMode', 'dark' if s._dark else 'light'),
        notify=settingsChanged,
    )

    adaptivePalette = Property(
        'QVariantMap',
        lambda s: (
            make_palette(s.settings.get('customPalette'))['palette']
            if s.themeMode == 'custom'
            else s.current_theme().get('palette', {})
            if s.themeMode == 'auto'
            else {}
        ),
        notify=settingsChanged,
    )

    wallpaperInfo = Property('QVariantMap', lambda s: s.current_theme(), notify=settingsChanged)

    _wpicker = {}

    wallpaperPicker = Property('QVariantMap', lambda s: s._wpicker, notify=wallpaperPickerChanged)

    glassClarity = Property(
        float, lambda s: clarity(s.glassOpacity, 0.12 if s.themeMode == 'custom' else 0.95), notify=settingsChanged
    )
    glassOpacity = Property(
        float,
        lambda s: max(
            0.02,
            min(
                0.95,
                float(
                    s.settings.get('customGlassOpacity', 0.12)
                    if s.themeMode == 'custom'
                    else s.settings.get('glassOpacity', 0.95)
                ),
            ),
        ),
        notify=settingsChanged,
    )

    # Thème auto, schéma sombre sur un fond clair : le texte pâle demande une teinte plus dense pour rester lisible.
    # Les fonds à L* 40 ou moins s'affichent comme avant.
    glassTintOpacity = Property(
        float,
        lambda s: min(
            0.95,
            s.glassOpacity * 0.75 / (1 - s.glassOpacity * 0.25)
            + (
                max(0.0, float(s.current_theme().get('luminance', 0)) - 0.4) * 3
                if s.themeMode == 'auto' and s.dark
                else 0.0
            ),
        ),
        notify=settingsChanged,
    )

    lockShotSeq = Property(int, lambda s: s.lockshots.seq, notify=lockChanged)

    glassStyle = Property(str, lambda s: s._glass_style, notify=glassChanged)
    glassBackdrops = Property('QVariantMap', lambda s: s._glass_backdrops, notify=glassChanged)

    surfaceRevision = Property(int, lambda s: s.surface_scene.revision if s.surface_scene else 0, notify=surfaceChanged)

    fileDragChanged = Signal()
    panelProfiling = Property(bool, lambda s: panel_profile.ENABLED, constant=True)
    warmRenderEnabled = Property(bool, lambda s: warm_render.ENABLED, constant=True)
    panelAnimating = Property(bool, lambda s: s._panel_animating, notify=panelAnimatingChanged)
    fileDragActive = Property(bool, lambda s: getattr(s, '_file_drag_active', False), notify=fileDragChanged)
    fileDragNearTop = Property(bool, lambda s: getattr(s, '_file_drag_near', False), notify=fileDragChanged)

    frameThickness = Property(int, lambda s: max(4, min(40, int(s.settings.get('frameThickness', 16)))), notify=settingsChanged)

    frameEnabled = Property(bool, lambda s: bool(s._state.get('settings', {}).get('screenFrame', True)), notify=settingsChanged)
    frameScreens = Property('QVariantList', lambda s: s.frame_screens(), notify=screensChanged)

    @Property(QObject, constant=True)
    def capture(self):
        if not hasattr(self, '_capture'):
            self._capture = CaptureController(self)
            self.config_path = CONFIG
        return self._capture

    @Property(QObject, constant=True)
    def overview(self):
        if not hasattr(self, '_overview'):
            self._overview = OverviewController(self)
        return self._overview

    @Property(QObject, constant=True)
    def altTab(self):
        if not hasattr(self, '_alt_tab'):
            self._alt_tab = AltTabController(self)
        return self._alt_tab

    @Property(QObject, constant=True)
    def audioApplications(self):
        if not hasattr(self, '_audio_apps'):
            self._audio_apps = LiveListModel(self)
        return self._audio_apps

    @Property(QObject, constant=True)
    def audioOutputs(self):
        if not hasattr(self, '_audio_outputs'):
            self._audio_outputs = LiveListModel(self)
        return self._audio_outputs

    @Property(QObject, constant=True)
    def audioInputs(self):
        if not hasattr(self, '_audio_inputs'):
            self._audio_inputs = LiveListModel(self)
        return self._audio_inputs

    player = Property(QObject, lambda s: s._player, constant=True)

    dark = Property(
        bool,
        lambda s: (
            make_palette(s.settings.get("customPalette"))["dark"]
            if s.themeMode == "custom"
            else bool(s.current_theme().get("dark", True))
            if s.themeMode == "auto"
            else s._dark
        ),
        notify=settingsChanged,
    )

    performance = Property('QVariantMap', lambda s: s._state.get('performance', {}), notify=perfChanged)

    sysInfo = Property('QVariantMap', lambda s: s._state.get('sysInfo', {}), notify=perfChanged)

    weather = Property('QVariantMap', lambda s: s._weather, notify=weatherChanged)

    audioReady = Property(bool, lambda s: bool(s._state.get('audioMixer', {}).get('ready', True)), notify=controlsChanged)

    controls = Property('QVariantMap', lambda s: s._state.get('controls', {}), notify=controlsChanged)

    quick = Property('QVariantMap', lambda s: s._state.get('quick') or {}, notify=quickChanged)
    lock = Property('QVariantMap', lambda s: s._state.get('lock') or {}, notify=lockChanged)

    apps = Property('QVariantList', lambda s: s._state.get('apps', []), notify=catalogChanged)

    favorites = Property('QVariantList', lambda s: s._state.get('favorites', []), notify=catalogChanged)

    recent = Property('QVariantList', lambda s: s._state.get('recent', []), notify=catalogChanged)

    websites = Property('QVariantList', lambda s: s._state.get('websites', []), notify=catalogChanged)

    profiles = Property('QVariantList', lambda s: s._state.get('profiles', []), notify=catalogChanged)

    runningApps = Property('QVariantList', lambda s: s._state.get('runningApps', []), notify=dockChanged)
    trayIcons = Property('QVariantList', lambda s: s._state.get('trayIcons', []), notify=dockChanged)
    # Menu natif d'une icône de notification en cours : {active, ends} (ends augmente à la fin du menu).
    trayMenu = Property('QVariantMap', lambda s: s._state.get('trayMenu') or {}, notify=trayMenuChanged)

    taskbarApps = Property('QVariantList', lambda s: s._state.get('taskbarApps', []), notify=dockChanged)
    # CPU / mémoire par id d'app (signal propre : change à chaque sondage, ne doit pas toucher au dock).
    taskbarStats = Property('QVariantMap', lambda s: s._state.get('taskbarStats', {}), notify=statsChanged)

    # Vrai dès le premier état complet reçu (dock : pas d'animation de mise en place avant).
    _dock_ready = False
    dockReady = Property(bool, lambda s: s._dock_ready, notify=dockReadyChanged)

    clipboardItems = Property('QVariantList', lambda s: s._state.get('clipboard', []), notify=clipboardChanged)

    settings = Property('QVariantMap', lambda s: s._state.get('settings', {}), notify=settingsChanged)

    lyricsChanged = Signal()
    lyrics = Property('QVariantMap', lambda s: s.lyrics_current(), notify=lyricsChanged)

    paletteResults = Property('QVariantList', lambda s: s._results, notify=searchChanged)

    fileResults = Property('QVariantList', lambda s: s._file_items, notify=fileChanged)

    fileStatus = Property(str, lambda s: s._file_status, notify=fileChanged)

    paletteQuery = Property(str, lambda s: s.query, notify=searchChanged)

    workspaceBoard = Property(str, lambda s: s.workspace_board, notify=searchChanged)

    notice = Property(str, lambda s: s._notice, notify=noticeChanged)

    networkKind = Property(
        str,
        lambda s: (
            s._state.get('networkKind') if s._state.get('networkKind') in ('ethernet', 'wifi', 'none') else 'wifi'
        ),
        notify=controlsChanged,
    )

    virtualDesktops = Property(
        'QVariantMap',
        lambda s: s._state.get('virtualDesktops') if isinstance(s._state.get('virtualDesktops'), dict) else {},
        notify=desktopsChanged,
    )

    # Batterie des périphériques (pastille du dock + réglages) : {enabled, devices, paired}, vide tant que le backend n'envoie rien.
    peripherals = Property(
        'QVariantMap',
        lambda s: s._state.get('peripherals') if isinstance(s._state.get('peripherals'), dict) else {},
        notify=peripheralsChanged,
    )

    taskbarEnabled = Property(bool, lambda s: bool(s._state.get('taskbarEnabled', s.args.preview)), notify=settingsChanged)

    # Visibilité des surfaces : un dock ou un rail masqué n'est ni sondé, ni affiché, et ne garde aucun masque de
    # saisie.
    # Barre fixe pleine largeur (dockAutoHide désactivé) : le dock ne se masque jamais et réserve le bord bas.
    dockStatic = Property(
        bool,
        lambda s: bool(s._state.get('settings', {}).get('dockVisible', True))
        and bool(s._state.get('taskbarEnabled', s.args.preview))
        and not bool(s._state.get('settings', {}).get('dockAutoHide', True)),
        notify=settingsChanged,
    )
    # Barre fixe en dock arrondi flottant (dockFloating) : largeur de contenu, centré, marge basse, toujours visible.
    dockFloating = Property(
        bool, lambda s: s.dockStatic and bool(s._state.get('settings', {}).get('dockFloating', False)), notify=settingsChanged
    )
    dockVisible = Property(bool, lambda s: bool(s._state.get('settings', {}).get('dockVisible', True)), notify=settingsChanged)

    bookmarksRailVisible = Property(
        bool, lambda s: bool(s._state.get('settings', {}).get('bookmarksRailVisible', True)), notify=settingsChanged
    )

    socialRailVisible = Property(
        bool, lambda s: bool(s._state.get('settings', {}).get('socialRailVisible', True)), notify=settingsChanged
    )

    dictationState = Property(str, lambda s: s._dict['state'], notify=dictationChanged)

    dictationLevel = Property(float, lambda s: s._dict['level'], notify=dictationChanged)

    dictationLevels = Property('QVariantList', lambda s: s._dict['levels'], notify=dictationChanged)

    dictationLang = Property(str, lambda s: s._dict['lang'], notify=dictationChanged)

    dictationText = Property(str, lambda s: s._dict['text'], notify=dictationChanged)

    dictationError = Property(str, lambda s: s._dict['error'], notify=dictationChanged)
    dictationDownload = Property(float, lambda s: s._dict.get('download', -1.0), notify=dictationChanged)
    dictationDownloadMb = Property(int, lambda s: s._dict.get('downloadMb', 0), notify=dictationChanged)

    dictationArea = Property('QVariantMap', lambda s: s._dict_area, notify=dictationChanged)

    audioBars = Property('QVariantList', lambda s: getattr(s, '_audio_bars', []), notify=audioBarsChanged)

    spectrum = Property('QVariantList', lambda s: getattr(s, '_spectrum', [0.0] * 48), notify=spectrumChanged)

    iconRevision = Property(int, lambda s: int(s._state.get('iconRevision', 0)), notify=iconsChanged)

    assetRoot = Property(str, lambda s: (ROOT / 'assets').as_posix(), constant=True)

    configRoot = Property(str, lambda s: CONFIG.as_posix(), constant=True)

    window = Property(QObject, lambda s: s._window, notify=windowChanged)

    screenX = Property(int, lambda s: s._screen.geometry().x(), notify=geometryChanged)

    screenY = Property(int, lambda s: s._screen.geometry().y(), notify=geometryChanged)

    screenWidth = Property(int, lambda s: s._screen.geometry().width(), notify=geometryChanged)

    screenHeight = Property(int, lambda s: s._screen.geometry().height(), notify=geometryChanged)

    # Zone réservée par d'autres barres (barre Windows visible, appbars) : écart entre geometry et availableGeometry du bord haut
    # ou bas de _screen. 0 quand la barre Windows est masquée par Winlestia (taskbarEnabled) : le shell couvre alors l'écran voulu.
    def work_inset(self, top):
        if self._state.get('taskbarEnabled', self.args.preview):
            return 0
        full, work = self._screen.geometry(), self._screen.availableGeometry()
        return max(0, work.top() - full.top()) if top else max(0, full.bottom() - work.bottom())

    workInsetTop = Property(int, lambda s: s.work_inset(True), notify=geometryChanged)
    workInsetBottom = Property(int, lambda s: s.work_inset(False), notify=geometryChanged)

    # Échelle finale = automatique (voir ui_scale.py, 1.0 sur l'écran de référence) x réglage « Taille de l'interface ».
    # L'échelle automatique suit l'écran du curseur (_screen) mais n'est remesurée que lorsqu'aucun panneau n'est affiché
    # (et à l'ouverture, avant l'affichage) : rien ne se redimensionne en direct sous l'utilisateur au passage d'un moniteur.
    uiScale = Property(float, lambda s: s._ui_scale, notify=uiScaleChanged)
    # Échelle de l'écran où se trouvent réellement les surfaces persistantes (dock) : suit toujours _screen, même pendant qu'un
    # panneau fige uiScale. Égale à uiScale quand aucun panneau n'est affiché.
    surfaceScale = Property(float, lambda s: s._surface_scale, notify=uiScaleChanged)

    @Slot(int, int, result=float)
    def scaleForSize(self, width, height):
        # Échelle finale d'un écran de taille logique donnée (fenêtres de verrouillage : une par écran).
        return final_scale(ui_scale_for_screen(width, height), self.ui_scale_percent())

    def watch_display(self, display):
        # Un seul branchement par écran (au démarrage et au branchement à chaud) ; lambda sans référence à self->display.
        if display in self._watched_screens:
            return
        self._watched_screens.add(display)
        display.geometryChanged.connect(lambda rect: self.screensChanged.emit())
        display.availableGeometryChanged.connect(lambda rect: self.geometryChanged.emit())
        display.logicalDotsPerInchChanged.connect(lambda dpi: self.screensChanged.emit())

    def ui_scale_percent(self):
        return clamp_multiplier(self._state.get('settings', {}).get('uiScalePercent', 100))

    def scale_frozen(self):
        return self.mode != 'close' and self.top_shown()

    def measure_ui_scale(self):
        screen = self._screen or QApplication.primaryScreen()
        size = screen.geometry()
        return ui_scale_for_screen(size.width(), size.height())

    def adopt_cursor_screen(self):
        # À l'ouverture d'un panneau (avant son affichage) : l'écran du curseur devient l'écran de travail et l'échelle le suit.
        if self.scale_frozen():
            return
        screen = QApplication.screenAt(QCursor.pos()) or QApplication.primaryScreen()
        if screen is not None and screen != self._screen:
            self._screen = screen
            self.geometryChanged.emit()
            self.frameChanged.emit()
            self.notify_all()
        self.refresh_ui_scale(True)

    def refresh_ui_scale(self, force=False):
        # Une seule mesure par appel ; rien n'est recalculé ni émis tant que ni l'écran ni le réglage n'ont changé.
        measured = self.measure_ui_scale()
        percent = self.ui_scale_percent()
        if force is True or not self.scale_frozen():
            self._auto_scale = measured
        value = final_scale(self._auto_scale, percent)
        live = final_scale(measured, percent)
        if value != self._ui_scale or live != self._surface_scale:
            self._ui_scale = value
            self._surface_scale = live
            self.uiScaleChanged.emit()

    glassEnabled = Property(
        bool,
        lambda s: s.themeMode == 'auto' or (s.themeMode == 'custom' and bool(s.settings.get('customGlass', False))),
        notify=settingsChanged,
    )

    picking = Property(bool, lambda s: getattr(s, '_picking', False), notify=pickChanged)

    pickColor = Property(str, lambda s: getattr(s, '_pick_color', '#ffffff'), notify=pickChanged)

    pickX = Property(int, lambda s: QCursor.pos().x() + 20, notify=pickChanged)

    pickY = Property(int, lambda s: QCursor.pos().y() + 22, notify=pickChanged)

    bookmarks = Property(
        'QVariantMap',
        lambda s: {
            'browser': '',
            'browsers': [],
            'items': [],
            'hiddenCount': 0,
            'canDeleteInBrowser': False,
            'busy': False,
            'error': '',
            **(s._state.get('bookmarks') or {}),
            'items': getattr(s, '_bm_items', []),
        },
        notify=bookmarksChanged,
    )

    social = Property(
        'QVariantMap',
        lambda s: {
            'muted': False,
            'sound': True,
            'volume': 70,
            'networks': [],
            'history': [],
            **(s._state.get('social') or {}),
        },
        notify=socialChanged,
    )

    reducedEffects = Property(
        bool, lambda s: bool(s._state.get('settings', {}).get('reducedEffects', False)), notify=settingsChanged
    )

    preview = Property(bool, lambda s: s.args.preview, constant=True)

    tutorialPending = Property(bool, lambda s: s.tutorial_pending(), notify=tutorialPendingChanged)

    @Slot(float, float, float, float, result=bool)
    def menuOutsideClick(self, x, y, w, h):
        down = bool(user32.GetAsyncKeyState(1) & 0x8000 or user32.GetAsyncKeyState(2) & 0x8000)
        was = getattr(self, '_menu_down', False)
        self._menu_down = down
        p = QCursor.pos()
        return down and not was and not (x <= p.x() < x + w and y <= p.y() < y + h)

    @Slot(result=QPointF)
    def cursorPos(self):
        # Position globale du curseur : le glissement de la Pilule ne dépend pas des coordonnées locales d'une fenêtre qui bouge.
        return QPointF(QCursor.pos())

    @Slot(result='QVariantList')
    def pillObstacles(self):
        # Rectangles d'écran (x, y, w, h) des autres panneaux visibles, à la demande (pendant le glissement de la Pilule).
        rects = []

        def add(x, y, w, h):
            if w > 0 and h > 0:
                rects.append({'x': float(x), 'y': float(y), 'w': float(w), 'h': float(h)})

        top, dock = self.top, self.dock
        if top and top.isVisible():
            w = float(top.property('panelWidth') or top.width())
            h = float(top.property('panelHeight') or top.height())
            add(top.x() + (top.width() - w) / 2, top.y(), w, h)
        if dock and dock.isVisible():
            add(dock.x(), dock.y() + float(dock.property('offset') or 0), dock.width(), dock.height())
        for window, side in ((getattr(self, 'social_win', None), 'right'), (getattr(self, 'bookmarks_win', None), 'left')):
            if window and window.isVisible():
                bw = float(window.property('bumpWidth') or window.width())
                bh = float(window.property('bumpHeight') or window.height())
                off = float(window.property('offset') or 0)
                x = window.x() + window.width() - bw + off if side == 'right' else window.x() - off
                add(x, window.y() + (window.height() - bh) / 2, bw, bh)
        dictation = getattr(self, 'dictation_win', None)
        if dictation and dictation.isVisible():
            w = float(dictation.property('pillWidth') or 0)
            add(dictation.x() + (dictation.width() - w) / 2, dictation.y() + float(dictation.property('offset') or 0), w,
                dictation.height())
        return rects

    screenMaximized = Property(bool, lambda s: s._screen.name() in s.maximized_names, notify=frameChanged)

    tutorialRect = Property('QRect', lambda s: s.tutorial_rect(), notify=tutorialScreenChanged)
    tutorialBlockedSides = Property('QStringList', lambda s: s.tutorial_blocked_sides(), notify=tutorialScreenChanged)

    screenFullscreen = Property(bool, lambda s: s._screen.name() in s.fullscreen_names, notify=frameChanged)

    quiet = Property(bool, lambda s: s.quiet_on, notify=frameChanged)

    dockPeek = Property(bool, lambda s: bool(s.peek_screen) and s._screen.name() == s.peek_screen, notify=frameChanged)

    @Slot()
    def dockPeekEnd(self):
        # Le shell a perdu l'activation : l'utilisateur est ailleurs, rien à lui rendre.
        if self.dock_peek_clear() and self.mode == 'close':
            self.foreground.forget()

    dockQuiet = Property(bool, lambda s: s.dock_quiet(s._screen), notify=frameChanged)

    def stop(self):
        self.stopWallpaperThumbs()
        self.stop_glass()
        if getattr(self, '_click_picker', None):
            self._click_picker.stop()
        if getattr(self, 'session', None):
            self.session.stop()
        if getattr(self, 'glass', None):
            self.glass.stop()
        if self.surface_scene:
            self.surface_scene.stop()
        self.walltheme.stop()
        self.pointer.stop()
        self.client.stop()
        self.client.wait(1500)
