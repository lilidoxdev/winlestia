"""Réception des réponses du backend : fusion de l’état et dispatch des événements."""
from __future__ import annotations
import ctypes
import ctypes.wintypes
import time
import open_trace
import panel_profile
from PySide6.QtCore import Slot
from win_native import MonitorInfo, user32
from PySide6.QtWidgets import QApplication

# Clé de l'état backend -> signal des propriétés QML qui la lisent. `audioMixer.ready` (audioReady) est traité à part ;
# media, performance, taskbarStats, dock, catalogue et presse-papiers ont leurs signaux plus bas.
SECTION_SIGNALS = {
    'settings': 'settingsChanged',
    'dark': 'settingsChanged',
    'taskbarEnabled': 'settingsChanged',
    'controls': 'controlsChanged',
    'networkKind': 'controlsChanged',
    'quick': 'quickChanged',
    'lock': 'lockChanged',
    'social': 'socialChanged',
    'bookmarks': 'bookmarksChanged',
    'link': 'linkChanged',
    'music': 'musicChanged',
    'peripherals': 'peripheralsChanged',
    'virtualDesktops': 'desktopsChanged',
    'trayMenu': 'trayMenuChanged',
    'icons': 'iconsChanged',
    'iconRevision': 'iconsChanged',
}
# Mesures du backend qui bougent à chaque sondage sans rien changer à l'écran.
IGNORED_KEYS = ('diagnostics', 'audioReadMs')


class StateMixin:
    """Réception des réponses du backend : fusion de l’état et dispatch des événements."""

    def notify(self, *signals):
        # Changement décidé côté frontend : abonnés Python (`changed`) puis les seules sections touchées.
        self.changed.emit()
        for name in dict.fromkeys(signals):
            getattr(self, name).emit()

    def notify_all(self):
        # Langue ou écran de travail : toute propriété liée à l'état peut changer.
        self.notify(*SECTION_SIGNALS.values(), 'weatherChanged')
        self._player.changed.emit()

    @Slot(result=bool)
    def traceEnabled(self):
        return open_trace.ENABLED

    @Slot(str)
    def trace(self, label):
        open_trace.mark(label)

    @Slot(str)
    def panelMark(self, name):
        panel_profile.mark(name)

    @Slot(bool, str)
    def setPanelAnimating(self, animating, panel):
        # L'état sert au QML (travail différé) et au Python (masque/surfaces) : actif même sans profilage.
        if bool(animating) != self._panel_animating:
            self._panel_animating = bool(animating)
            if panel_profile.ENABLED:
                if animating:
                    panel_profile.begin(panel, self.top)
                else:
                    panel_profile.end(panel)
            self.panelAnimatingChanged.emit()

    @Slot(bool)
    def setWarmRunning(self, running):
        # Passe de rendu à blanc de Main.qml : le sondeur du pointeur ignore alors la fenêtre haute (voir top_shown).
        self._warm_running = bool(running)
        if panel_profile.ENABLED and self.top:
            try:
                ex = ctypes.windll.user32.GetWindowLongW(int(self.top.winId()), -20)  # GWL_EXSTYLE
                panel_profile.log.info('warm %s exstyle=0x%08x', 'begin' if running else 'end', ex & 0xFFFFFFFF)
            except Exception:
                pass

    def screen_names(self, devices):
        # Le backend nomme les moniteurs par périphérique Win32 (\\.\DISPLAY1) alors que QScreen.name() est le nom du
        # modèle sous Qt 6 : on traduit via le moniteur situé sous chaque écran.
        devices = set(str(n) for n in devices)
        found = set()
        for screen in QApplication.screens():
            geometry = screen.geometry()
            info = MonitorInfo()
            info.size = ctypes.sizeof(info)
            if (
                user32.GetMonitorInfoW(
                    user32.MonitorFromPoint(ctypes.wintypes.POINT(geometry.x() + 1, geometry.y() + 1), 2),
                    ctypes.byref(info),
                )
                and info.name in devices
            ):
                found.add(screen.name())
        return found

    def update_state(self, message):
        client = getattr(self, 'client', None)
        if client is not None:
            client.ui_seq = getattr(client, 'ui_seq', 0) + 1  # le thread d'interface répond : le moteur peut lui confier Win
        if 'dictation' in message and isinstance(message['dictation'], dict):
            self.dictation_update(message['dictation'])
        if 'state' in message:
            self.walltheme.update(
                message['state'].get('wallpapers', []), message['state'].get('wallpaperRevision'), self.client
            )
        if 'state' in message and isinstance(message['state'].get('fullscreenMonitors'), list):
            self._backend_fullscreen = True
            names = tuple(sorted(self.screen_names(message['state']['fullscreenMonitors'])))
            self._backend_fullscreen_names = names
            if names != self.fullscreen_names:
                self.fullscreen_names = names
                self.frameChanged.emit()
                self.dock_peek_sync()
        if 'state' in message and isinstance(message['state'].get('maximizedMonitors'), list):
            names = tuple(sorted(self.screen_names(message['state']['maximizedMonitors'])))
            if names != self.maximized_names:
                self.maximized_names = names
                self.frameChanged.emit()
        if 'state' in message:
            quiet = bool(message['state'].get('quiet', False))
            forced = str(message['state'].get('quietForced', 'auto'))
            if quiet != self.quiet_on or forced != self.quiet_forced:
                self.quiet_on = quiet
                self.quiet_forced = forced
                self.frameChanged.emit()
            self.quiet_apply()
        if 'wallpaperCapture' in message:
            self.walltheme.captured(message['wallpaperCapture'])
        if isinstance(message.get('wallpaperPicker'), dict):
            self._wpicker = dict(self._wpicker, **message['wallpaperPicker'])
            self.wallpaperPickerChanged.emit()
        if isinstance(message.get('altTab'), dict):
            self.altTab.update(message['altTab'])
        if isinstance(message.get('windows'), list) and not self.overview.receive(message['windows']) and self.mode == 'palette':
            self._windows = message['windows']
            self.searchPalette(self.query)
        if message.get('fileResults'):
            self.files_arrived(message['fileResults'])
        if message.get('notice'):
            self._notice = message['notice']
            self.noticeChanged.emit()
            self.engineNotice.emit(str(self._notice))
        if isinstance(message.get('audioBars'), dict):
            frame = message['audioBars']
            self.client.bars_seq = frame.get('seq', 0)
            self.client.bars_idle = bool(frame.get('idle', True))
            if isinstance(frame.get('bars'), list) and frame['bars'] != getattr(self, '_audio_bars', None):
                self._audio_bars = frame['bars']
                self.audioBarsChanged.emit()
        if 'spectrum' in message and message['spectrum'] != getattr(self, '_spectrum', None):
            self._spectrum = message['spectrum']
            self.spectrumChanged.emit()
        if 'state' in message:
            self.last_reply = time.monotonic()
            # Le backend n'échantillonne volume / écrans / SSID qu'une fois la page des contrôles abonnée : les dernières valeurs
            # connues complètent les clés absentes, pour que la première image du Centre de contrôle ne soit pas vide.
            previous = self._state.get('controls')
            fresh = message['state'].get('controls')
            if isinstance(previous, dict) and previous and isinstance(fresh, dict):
                missing = {key: value for key, value in previous.items() if key not in fresh}
                if missing:
                    message['state']['controls'] = {**missing, **fresh}
        if self._theme_pending and message.get('state', {}).get('settings', {}).get('themeMode') == self._theme_pending:
            self._theme_pending = None
        # Les valeurs en attente d'écho (volume, luminosité) se résolvent aussi quand l'état ne bouge pas.
        if 'state' in message and (
            self._pending_controls
            or self._pending_displays
            or self._pending_audio
            or any(
                self._state.get(key) != message['state'].get(key)
                for key in self._state.keys() | message['state'].keys()
                if key not in IGNORED_KEYS
            )
        ):
            catalog_changed = any(
                self._state.get(key) != message['state'].get(key)
                for key in ('apps', 'favorites', 'recent', 'websites', 'profiles', 'quickTabs')
            )
            for ident, (value, until) in list(self._pending_displays.items()):
                row = next(
                    (r for r in message['state'].get('controls', {}).get('displays', []) if r.get('id') == ident), None
                )
                if row is None or abs(row.get('value', 0) - value) < 1 or time.monotonic() > until:
                    self._pending_displays.pop(ident, None)
                else:
                    row['value'] = value
            for key, (value, until) in list(self._pending_controls.items()):
                target = message['state'].setdefault('media' if key == 'mediaVolume' else 'controls', {})
                field = 'volume' if key == 'mediaVolume' else key
                remote = target.get(field, 0)
                if abs(remote - value) < 1 or time.monotonic() > until:
                    self._pending_controls.pop(key, None)
                else:
                    target[field] = value
            for (kind, ident), (value, until) in list(self._pending_audio.items()):
                rows = (
                    message['state']
                    .get('audioMixer', {})
                    .get('applications' if kind == 'sessionVolume' else 'devices', [])
                )
                row = next((r for r in rows if r.get('id') == ident), None)
                if time.monotonic() > until or (row and abs(row.get('volume', 0) - value) < 1):
                    self._pending_audio.pop((kind, ident), None)
                elif row:
                    row['volume'] = value
            audio = message['state'].get('audioMixer', {})
            self.audioApplications.sync(audio.get('applications', []))
            self.audioOutputs.sync([d for d in audio.get('devices', []) if d['flow'] == 0])
            self.audioInputs.sync([d for d in audio.get('devices', []) if d['flow'] == 1])
            dock_changed = any(
                self._state.get(key) != message['state'].get(key) for key in ('taskbarApps', 'runningApps', 'trayIcons')
            )
            clipboard_changed = self._state.get('clipboard') != message['state'].get('clipboard')
            media, previous_media = message['state'].get('media') or {}, self._state.get('media') or {}
            # La position avance à chaque sondage en lecture : seul positionUpdated (barres de progression) la suit.
            media_changed = any(
                media.get(key) != previous_media.get(key) for key in media.keys() | previous_media.keys() if key != 'position'
            )
            position_changed = media.get('position') != previous_media.get('position')
            # Les compteurs de performance changent presque à chaque sondage ; ils ont leur propre signal. `changed` et les
            # signaux de section ne partent que pour de vrais changements.
            quiet = ('performance', 'sysInfo', 'taskbarStats', *IGNORED_KEYS)
            moved = {
                key
                for key in self._state.keys() | message['state'].keys()
                if key not in quiet and self._state.get(key) != message['state'].get(key)
            }
            if 'media' in moved and not media_changed:
                moved.discard('media')  # seule la position a avancé
            sections = [SECTION_SIGNALS[key] for key in moved if key in SECTION_SIGNALS]
            if (self._state.get('audioMixer') or {}).get('ready', True) != audio.get('ready', True):
                sections.append('controlsChanged')
            core_changed = bool(moved)
            perf_changed = any(self._state.get(key) != message['state'].get(key) for key in ('performance', 'sysInfo'))
            stats_changed = self._state.get('taskbarStats') != message['state'].get('taskbarStats')
            was_locked = bool((self._state.get('lock') or {}).get('locked'))
            now_locked = bool((message['state'].get('lock') or {}).get('locked'))
            if now_locked and not was_locked:
                self.lockshots.capture(QApplication.screens())  # avant que les fenêtres de verrou n'existent
            # À la sortie du verrou, la capture reste servie jusqu'à la fin de l'animation de sortie (releaseLockShots).
            self._state = message['state']
            self._dark = bool(self._state.get('dark'))
            self._player.data = self._state.get('media', {})
            self._player.stamp = time.monotonic()
            if core_changed:
                self.notify(*sections)
            if perf_changed:
                self.perfChanged.emit()
            if media_changed:
                self._player.changed.emit()
            elif position_changed:
                self._player.positionUpdated.emit()
            if catalog_changed:
                self.catalogChanged.emit()
            if dock_changed:
                self.dockChanged.emit()
            if stats_changed:
                self.statsChanged.emit()
            # Prêt seulement quand la liste des apps est arrivée : un premier état vide ferait encore grandir le dock ensuite.
            if not self._dock_ready and message['state'].get('taskbarApps'):
                self._dock_ready = True
                self.dockReadyChanged.emit()
            if clipboard_changed:
                self.clipboardChanged.emit()
            if catalog_changed and self.mode == 'palette':
                self.searchPalette(self.query)
        elif 'state' in message:
            self._state = message['state']
            self._player.data = self._state.get('media', {})
            self._player.stamp = time.monotonic()
        if message.get('bookmarksItems'):
            self._bm_items = message['bookmarksItems'].get('items') or []
            self._bm_items_version = message['bookmarksItems'].get('version')
            self.notify('bookmarksChanged')
        bm_version = (self._state.get('bookmarks') or {}).get('version')
        if (
            bm_version is not None
            and bm_version != getattr(self, '_bm_items_version', None)
            and bm_version != getattr(self, '_bm_requested', None)
        ):
            self._bm_requested = bm_version
            self.action('bookmarksItems', {})
        if 'lyrics' in message:
            self.lyrics_reply(message['lyrics'])
        if 'state' in message:
            self.lyrics_sync()
        for event in message.get('events', []):
            if self.quiet_on and event.startswith('osd'):
                continue  # mode silencieux : pas d'OSD, donc rien ne prend le focus ni n'anime par-dessus le jeu
            if event.startswith('shortcut-key:'):
                if self.recording_kind:
                    _, modifiers, key = event.split(':')
                    self.action('shortcut', {'kind': self.recording_kind, 'key': int(key), 'modifiers': int(modifiers)})
                continue
            if event in ('capture-select', 'capture-ocr'):
                self.capture.start('text' if event == 'capture-ocr' else 'region')
                continue
            if event == 'files':
                self.action('fileResults', {})
                continue
            if event in ('quick', 'lock', 'sensors', 'clock', 'update', 'music'):
                self.action('state', {})  # radios, micro, éveil : rafraîchit Bridge.quick sans attendre le prochain sondage
                continue
            if event == 'music-open':  # raccourci de reconnaissance musicale : tableau de bord, carte Média
                open_trace.begin('event ' + event)
                self.navigate('music')
                continue
            if event == 'lyrics':
                self.lyrics_event()
                continue
            if event.startswith('dictation:'):
                self.dictation_event(event)
                continue
            if event in ('recycled', 'recycleEmptied'):
                self.action('state', {})  # Corbeille pleine/vide : l'icône du dock suit ; l'évènement continue vers QML
            if event == 'dismiss':  # clic en dehors (moteur)
                self.dismissPanel()
                continue
            if event == 'dock':
                self.force_dock = time.monotonic() + 3
                if self.dock_peek_toggle() in ('off', 'ignored'):
                    continue
            if event in (
                'toggle',
                'access',
                'media',
                'performance',
                'controls',
                'palette',
                'settings',
                'clipboard',
                'tools',
                'audio',
                'microphone',
                'capture',
                'mixer',
                'close',
            ) or event.startswith(('workspace:', 'settings:')):
                open_trace.begin('event ' + event)
                self.navigate(event)
            else:
                self.shellEvent.emit(event)
