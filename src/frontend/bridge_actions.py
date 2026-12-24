"""Actions du Bridge : envoi des commandes au backend, navigation et abonnements."""
from __future__ import annotations
import time
from PySide6.QtCore import QTimer, Slot
from custom_palette import DEFAULT
from ui_scale import clamp_multiplier
from win_native import kernel32, user32


class ActionMixin:
    """Actions du Bridge : envoi des commandes au backend, navigation et abonnements."""

    @Slot(str, 'QVariant')
    def action(self, name, args):
        if hasattr(args, 'toVariant'):
            args = args.toVariant()
        args = args or {}
        if name == 'bookmarksDeleteInBrowser' and not args.get('confirmSync'):
            # Oublie l'erreur connue ici pour que la prochaine réponse « sync » soit vue comme un changement, sans signal
            # maintenant (il refermerait la demande en cours).
            self._state['bookmarks'] = {k: v for k, v in (self._state.get('bookmarks') or {}).items() if k != 'error'}
        if name in (
            'palette',
            'settings',
            'controls',
            'clipboard',
            'workspace',
            'tools',
            'audio',
            'microphone',
            'capture',
            'mixer',
        ):
            self.navigate(
                'workspace:' + args.get('id', 'apps')
                if name == 'workspace'
                else 'settings:' + str(args['section'])
                if name == 'settings' and args.get('section')
                else name
            )
            return
        if name == 'dockLayout':
            # Les listes sont affichées tout de suite ; le prochain état du backend les confirme.
            self._state.setdefault('settings', {}).update(
                dockBar=list(args.get('bar') or []), dockDrawer=list(args.get('drawer') or [])
            )
            self.notify('settingsChanged')
        if name == 'customTheme':
            self._state.setdefault('settings', {}).update(
                themeMode='custom',
                customPalette=args.get('colors', DEFAULT),
                customGlass=bool(args.get('glass')),
                customGlassOpacity=args.get('opacity', 0.12),
            )
            self.notify('settingsChanged')
            self.frameChanged.emit()
        if name == 'theme':
            self._state.setdefault('settings', {})['themeMode'] = self._theme_pending = (
                args.get('mode') if args.get('mode') in ('auto', 'custom') else 'dark' if args.get('dark') else 'light'
            )
            QTimer.singleShot(2500, self.theme_pending_expire)
            if args.get('mode') != 'auto':
                self._dark = bool(args.get('dark'))
            self.notify('settingsChanged')
            self.frameChanged.emit()
        if name == 'preference' and args.get('key') == 'dictationKey':
            self._state.setdefault('settings', {})['dictationKey'] = int(args.get('value', 0xA5))
            self.notify('settingsChanged')
        if name == 'preference' and args.get('key') == 'pillEdge' and args.get('value') in ('top', 'right', 'bottom', 'left'):
            self._state.setdefault('settings', {})['pillEdge'] = args['value']
            self.notify('settingsChanged')
        if name == 'preference' and args.get('key') == 'pillPos':
            self._state.setdefault('settings', {})['pillPos'] = max(0.0, min(1.0, float(args.get('value', 1))))
            self.notify('settingsChanged')
        if name == 'preference' and args.get('key') == 'bookmarksIconSize':
            self._state.setdefault('settings', {})['bookmarksIconSize'] = max(32, min(72, round(float(args.get('value', 48)))))
            self.notify('settingsChanged')
        if name == 'preference' and args.get('key') == 'dockAutoHide':
            self._state.setdefault('settings', {})['dockAutoHide'] = bool(args.get('enabled', True))
            self.notify('settingsChanged')
        if name == 'preference' and args.get('key') == 'dockFloating':
            self._state.setdefault('settings', {})['dockFloating'] = bool(args.get('enabled', False))
            self.notify('settingsChanged')
        if name == 'preference' and args.get('key') == 'uiScalePercent':
            self._state.setdefault('settings', {})['uiScalePercent'] = clamp_multiplier(args.get('value', 100))
            self.notify('settingsChanged')
        if name == 'preference' and args.get('key') == 'dockScale':
            self._state.setdefault('settings', {})['dockScale'] = max(75, min(150, round(float(args.get('value', 100)))))
            self.notify('settingsChanged')
        if name == 'preference' and args.get('key') == 'glassStyle':
            self._state.setdefault('settings', {})['glassStyle'] = str(args.get('value', ''))
            self.notify('settingsChanged')
        if name == 'preference' and args.get('key') in ('glassOpacity', 'frameThickness'):
            key = args['key']
            value = (
                max(4, min(40, round(float(args.get('value', 16)))))
                if key == 'frameThickness'
                else max(0.02, min(0.95, float(args.get('value', 0.95))))
            )
            self._state.setdefault('settings', {})[key] = value
            self.notify('settingsChanged')
            self.frameChanged.emit()
        if name in ('sessionVolume', 'deviceVolume'):
            self._pending_audio[(name, args.get('id', ''))] = (float(args.get('value', 0)), time.monotonic() + 1.5)
        if name == 'mediaVolume':
            self._pending_controls['mediaVolume'] = (float(args.get('value', 0)), time.monotonic() + 1.5)
        if name == 'brightness' and 'id' in args:
            self._pending_displays[args['id']] = (float(args.get('value', 0)), time.monotonic() + 1.5)
            for row in self._state.get('controls', {}).get('displays', []):
                if row.get('id') == args['id']:
                    row['value'] = float(args.get('value', 0))
            self.notify('controlsChanged')
        elif name in ('volume', 'brightness'):
            self._pending_controls[name] = (float(args.get('value', 0)), time.monotonic() + 1.5)
            self._state.setdefault('controls', {})[name] = float(args.get('value', 0))
            self.notify('controlsChanged')
        if name in self.LAUNCHES:
            self.foreground.forget()
        if self.args.backend_pid:
            user32.AllowSetForegroundWindow(self.args.backend_pid)
        request = {'command': name, 'args': args}
        if name in ('icon', 'volume', 'brightness', 'preference', 'sessionVolume', 'deviceVolume', 'mediaVolume'):
            with self.client.update_lock:
                self.client.updates[name + ':' + str(args.get('key', args.get('id', '')))] = request
        else:
            self.client.commands.put(request)
        kernel32.SetEvent(self.client.wakeup)

    # Lancements depuis un panneau : la destination prend le premier plan, l'ancienne fenêtre n'est plus à rendre.
    LAUNCHES = frozenset((
        'launch', 'activate', 'paletteRun', 'fileOpen', 'openFiles', 'explorerOpen', 'explorerFolder', 'openRecycleBin',
        'openBluetooth', 'wifiSettings', 'wifiPortal', 'lockSettings', 'linkOpenInbox', 'socialOpen', 'bookmarksOpen',
        'dockApp', 'toolRun', 'website', 'reveal', 'raiseMedia', 'trayClick', 'desktopSwitch', 'desktopNew', 'overviewAct',
    ))

    @Slot(str)
    def navigate(self, mode):
        if mode == 'close' and self.recording_kind:
            self.recordShortcut(False, self.recording_kind)
        if mode != 'close':
            self.adopt_cursor_screen()
        self.navigation_epoch += 1
        self.client.subscription['epoch'] = self.navigation_epoch
        self.top_seen = False
        self.away_top = 0
        self.opening_until = time.monotonic() + 0.8
        if mode.startswith('workspace:'):
            self.workspace_board = mode.split(':', 1)[1]
            self.searchChanged.emit()
        was = self.mode
        self.mode = mode.split(':', 1)[0]
        if mode == 'close':
            self.foreground.forget()  # seule dismissPanel rend la fenêtre, avant d'arriver ici
        else:
            self.foreground.remember()
            if self.mode == 'palette' and was != 'palette':
                self._palette_fresh = True
        self.navigationRequested.emit(mode)
        self.palette_lifecycle(was)
        if mode == 'close':
            self.refresh_ui_scale()

    @Slot(bool)
    def audioBarsRef(self, take):
        # Compteur partagé : chaque consommateur (tableau de bord, Winjets) prend puis rend UNE référence ; la capture ne
        # tourne que tant que le compteur est > 0, quelle que soit la fenêtre demandeuse.
        self._bars_refs = max(0, getattr(self, '_bars_refs', 0) + (1 if take else -1))
        self.setAudioBars(self._bars_refs > 0)

    @Slot(bool)
    def setAudioBars(self, wanted):
        self._bars_want = bool(wanted)
        wanted = self._bars_want and not self.reducedEffects and not self.quiet_on
        if wanted == bool(self.client.subscription.get('bars')):
            return
        self.client.subscription = {**self.client.subscription, 'bars': wanted}
        self.client.bars_seq = 0
        self.client.bars_idle = True
        if not wanted and getattr(self, '_audio_bars', None):
            self._audio_bars = []
            self.audioBarsChanged.emit()
        kernel32.SetEvent(self.client.wakeup)

    # Pilule : demande le spectre (commande `visualizer`) tant qu'elle est visible et que le lecteur joue, sans panneau ouvert.
    @Slot(bool)
    def setPillSpectrum(self, wanted):
        wanted = bool(wanted) and not self.quiet_on
        if wanted == bool(self.client.subscription.get('pill')):
            return
        self.client.subscription = {**self.client.subscription, 'pill': wanted}
        kernel32.SetEvent(self.client.wakeup)

    # Média : même principe que les barres, pour la sonde SMTC du backend. Un Winjet de bureau lit `media.` sans qu'aucun
    # panneau ne soit ouvert ; sans cette référence le lecteur resterait figé sur son dernier instantané.
    @Slot(bool)
    def mediaRef(self, take):
        self._media_refs = max(0, getattr(self, '_media_refs', 0) + (1 if take else -1))
        wanted = self._media_refs > 0
        if wanted == bool(self.client.subscription.get('media')):
            return
        self.client.subscription = {**self.client.subscription, 'media': wanted}
        kernel32.SetEvent(self.client.wakeup)

    # Appelé par QML une fois l'animation de déverrouillage terminée : la capture floutée n'est plus utile.
    @Slot()
    def releaseLockShots(self):
        if not (self._state.get('lock') or {}).get('locked'):
            self.lockshots.clear()

    # Jauges de l'écran de verrouillage : le backend n'échantillonne le processeur que sur demande.
    @Slot(bool)
    def usageRef(self, take):
        self._usage_refs = max(0, getattr(self, '_usage_refs', 0) + (1 if take else -1))
        wanted = self._usage_refs > 0
        if wanted == bool(self.client.subscription.get('usage')):
            return
        self.client.subscription = {**self.client.subscription, 'usage': wanted}
        kernel32.SetEvent(self.client.wakeup)

    @Slot(bool, int)
    def subscribe(self, visible, page):
        visible = visible or bool(self.recording_kind)
        updated = {
            **self.client.subscription,
            'visible': visible,
            'page': page,
            'media': bool(getattr(self, '_media_refs', 0) > 0),
            'usage': bool(getattr(self, '_usage_refs', 0) > 0),
            'controls': bool(self.top and self.top.property('controlsOpen')),
            'mixer': bool(self.top and self.top.property('audioSampling')),
            'wifi': bool(self.top and self.top.property('wifiSampling')),
        }
        if updated != self.client.subscription:
            self.client.subscription = updated
            kernel32.SetEvent(self.client.wakeup)

    @Slot(float)
    def reportDockBar(self, logical):
        # Barre fixe du dock : hauteur logique (bande du cadre incluse) et écran, pour que le backend réserve le bord bas
        # (appbar). 0 = pas de barre fixe (dock flottant masquable, masqué, ou plein écran).
        logical = max(0.0, float(logical))
        name = self._screen.name()
        current = self.client.subscription
        if current.get('dockBar') == logical and current.get('dockScreen') == name:
            return
        self.client.subscription = {**current, 'dockBar': logical, 'dockScreen': name}
        kernel32.SetEvent(self.client.wakeup)

    @Slot(int)
    def openTab(self, index):
        self.adopt_cursor_screen()
        self.navigation_epoch += 1
        self.client.subscription['epoch'] = self.navigation_epoch
        was = self.mode
        self.mode = 'dashboard'
        self.foreground.remember()
        self.top_seen = False
        self.opening_until = time.monotonic() + 0.8
        self.tabRequested.emit(index)
        self.palette_lifecycle(was)

    # Windows peut refuser requestActivate face à un jeu : premier plan forcé, vérifié, avec un nombre borné d'essais (ms).
    ACTIVATE_DELAYS = (30, 80, 150, 250, 400)

    @Slot()
    def activate(self):
        if self.top:
            self._activation += 1
            self._activate_step(self._activation, 0, self.foreground.api.foreground())

    def _activate_step(self, generation, attempt, before):
        if generation != self._activation or not self.top or (attempt and self.mode == 'close'):
            return
        api = self.foreground.api
        current = api.foreground()
        # L'utilisateur est passé à autre chose entre deux essais : son premier plan n'est pas repris.
        if current and current != before and api.pid(current) not in self.foreground.own:
            return
        self.top.requestActivate()
        if self.top.isVisible():
            hwnd = int(self.top.winId())
            api.force(hwnd)
            if api.foreground() == hwnd:
                return
        if attempt < len(self.ACTIVATE_DELAYS):
            QTimer.singleShot(
                self.ACTIVATE_DELAYS[attempt], lambda: self._activate_step(generation, attempt + 1, before)
            )

    # Fermeture voulue (Échap, second appui sur Win, clic dehors) : la fenêtre précédente retrouve le premier plan.
    @Slot()
    def dismissPanel(self):
        self.foreground.restore()
        self.closePanel()

    @Slot()
    def dockDismiss(self):
        self.foreground.restore()
        self.dock_peek_clear()

    @Slot()
    def revealDock(self):
        self.force_dock = time.monotonic() + 3
        self.shellEvent.emit('dock')

    @Slot()
    def closePanel(self):
        if self.recording_kind:
            self.recordShortcut(False, self.recording_kind)
        self.navigate('close')
