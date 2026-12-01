"""Sondage du pointeur : bords d’écran, plein écran, mode silencieux et glisser de fichiers."""
from __future__ import annotations
import ctypes
import ctypes.wintypes
import os
import time
from win_native import MonitorInfo, user32
from PySide6.QtWidgets import QApplication
from PySide6.QtGui import QCursor, QRegion
from PySide6.QtCore import QRect, Qt, QTimer
from interaction import EdgeHoverGate, is_fullscreen, should_expand_top_peek


def pill_blocks_edge(pill, x, expanded, reaching):
    # Le bord haut n'ouvre pas le panneau à l'aplomb de la Pilule, mais seulement quand on va vers elle : déployée, ou
    # survolée (maintenant ou au sondage précédent). Une pilule compacte non survolée n'exclut rien.
    return pill is not None and (expanded or reaching) and pill.left() - 8 <= x <= pill.right() + 8


class PointerMixin:
    """Sondage du pointeur : bords d’écran, plein écran, mode silencieux et glisser de fichiers."""

    def poll_file_drag(self):
        down = bool(user32.GetAsyncKeyState(1) & 0x8000)
        point = QCursor.pos()
        now = time.monotonic()
        if down and not getattr(self, '_file_drag_down', False):
            self._file_drag_origin = point
            self._file_drag_start = now
            self._file_drag_foreign = False
            try:
                cursor = ctypes.wintypes.POINT()
                if user32.GetCursorPos(ctypes.byref(cursor)):
                    owner = ctypes.c_ulong(0)
                    user32.GetWindowThreadProcessId(user32.WindowFromPoint(cursor), ctypes.byref(owner))
                    self._file_drag_foreign = owner.value != os.getpid()
            except Exception:
                # Position du curseur illisible pendant un glisser : on garde l'état précédent.
                pass
        active = (
            down
            and getattr(self, '_file_drag_foreign', False)
            and now - getattr(self, '_file_drag_start', now) > 0.25
            and (point - getattr(self, '_file_drag_origin', point)).manhattanLength() > 12
        )
        self._file_drag_down = down
        screen = QApplication.screenAt(point)
        near = bool(active and screen and point.y() <= screen.geometry().top() + 150)
        changed = active != getattr(self, '_file_drag_active', False) or near != getattr(self, '_file_drag_near', False)
        self._file_drag_active = active
        self._file_drag_near = near
        if changed:
            self.fileDragChanged.emit()

    def dock_quiet(self, screen):
        # Dock et chrome de bord sont coupés uniquement sur un écran en plein écran (par écran), ou partout quand le
        # mode silencieux est forcé.
        return self.quiet_on and (self.quiet_forced == 'on' or screen.name() in self.fullscreen_names)

    peek_screen = ''  # écran dont le dock est révélé par un appui isolé sur Win pendant un plein écran

    PEEK_DEBOUNCE = 0.25  # s : un second appui aussi rapproché (répétition de touche, double événement) est ignoré
    TOP_DWELL = 0.5  # s : maintien du pointeur sur la bande du bord haut avant d'ouvrir le panneau en plein écran

    def dock_peek_toggle(self):
        """Appui isolé sur Win : 'on' / 'off' si l'écran courant est en plein écran, sinon None (comportement normal).

        'ignored' : second appui dans le délai anti-rebond (l'événement est consommé sans rien changer). Le plein écran est
        reconnu aussi d'après la liste que le backend vient d'annoncer, au cas où le cache local serait périmé."""
        name = self._screen.name()
        if name not in self.fullscreen_names:
            if name not in getattr(self, '_backend_fullscreen_names', ()):
                return None
            self.fullscreen_names = tuple(sorted((*self.fullscreen_names, name)))
            self.frameChanged.emit()
        now = time.monotonic()
        if self.peek_screen == name:
            if now - getattr(self, '_peek_toggled_at', 0) < self.PEEK_DEBOUNCE:
                return 'ignored'
            self._peek_toggled_at = now
            self.dock_peek_clear()
            return 'off'
        self._peek_toggled_at = now
        self.peek_screen = name
        self.frameChanged.emit()
        return 'on'

    def top_band(self, point, geometry, depth):
        return geometry.top() <= point.y() <= geometry.top() + depth and abs(point.x() - geometry.center().x()) < 460

    def top_dwell_track(self, in_band):
        # Minuteur unique : armé à l'entrée dans la bande (1-2 px) du bord haut, annulé à la sortie ; aucun minuteur au repos.
        timer = getattr(self, '_top_dwell', None)
        if in_band:
            if timer is None:
                timer = self._top_dwell = QTimer()
                timer.setSingleShot(True)
                timer.setInterval(int(self.TOP_DWELL * 1000))
                timer.timeout.connect(self.top_dwell_fire)
            if not timer.isActive():
                timer.start()
        elif timer is not None and timer.isActive():
            timer.stop()

    def winjets_editing(self):
        # Mode édition des Winjets : le panneau haut ne s'ouvre pas (la fermeture reste possible).
        return bool(getattr(getattr(self, '_winjets', None), '_edit', False))

    def top_dwell_fire(self):
        if self.winjets_editing():
            return
        point = QCursor.pos()
        screen = QApplication.screenAt(point)
        if screen is not None and self.top_band(point, screen.geometry(), 1):
            self.shellEvent.emit('peek')

    def dock_peek_clear(self):
        if not self.peek_screen:
            return
        self.peek_screen = ''
        self.frameChanged.emit()
        self.shellEvent.emit('dockHide')

    def dock_peek_sync(self):
        # Le plein écran de l'écran révélé a disparu : la révélation s'arrête.
        if self.peek_screen and self.peek_screen not in self.fullscreen_names:
            self.dock_peek_clear()

    def top_shown(self):
        # Fenêtre haute réellement visible pour l'utilisateur : la passe de rendu à blanc (garée hors écran) ne compte pas.
        return bool(self.top and self.top.isVisible() and not getattr(self, '_warm_running', False))

    def quiet_slow(self):
        # Les minuteurs ne passent à leur rythme le plus lent que si tous les écrans sont silencieux ; le raccourci du
        # shell et la détection de sortie sont pilotés par événements dans le backend.
        return self.quiet_on and (
            self.quiet_forced == 'on' or all(s.name() in self.fullscreen_names for s in QApplication.screens())
        )

    def quiet_apply(self):
        slow = self.quiet_slow()
        if slow != self.client.quiet:
            self.client.quiet = slow
            self.pointer_pace()
        self.setAudioBars(self._bars_want)

    def fullscreen(self, screen=None):
        screen = screen or self._screen
        hwnd = user32.GetForegroundWindow()
        pid = ctypes.c_ulong()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        remembered = getattr(self, '_full_candidates', {})
        if pid.value not in (os.getpid(), self.args.backend_pid) and hwnd:
            info = MonitorInfo()
            info.size = ctypes.sizeof(info)
            if user32.GetMonitorInfoW(user32.MonitorFromWindow(hwnd, 2), ctypes.byref(info)):
                remembered[info.name] = hwnd
                self._full_candidates = remembered
        hwnd = remembered.get(screen.name(), 0)
        if not hwnd or not user32.IsWindow(hwnd) or user32.IsIconic(hwnd) or not user32.IsWindowVisible(hwnd):
            return False
        info = MonitorInfo()
        info.size = ctypes.sizeof(info)
        if (
            not user32.GetMonitorInfoW(user32.MonitorFromWindow(hwnd, 2), ctypes.byref(info))
            or info.name != screen.name()
        ):
            return False
        name = ctypes.create_unicode_buffer(128)
        user32.GetClassNameW(hwnd, name, 128)
        if name.value in ('Progman', 'WorkerW', 'Shell_TrayWnd'):
            return False
        rect = (ctypes.c_long * 4)()
        origin = (ctypes.c_long * 2)(0, 0)
        if not user32.GetClientRect(hwnd, ctypes.byref(rect)) or not user32.ClientToScreen(hwnd, ctypes.byref(origin)):
            return False
        return is_fullscreen(
            user32.GetWindowLongPtrW(hwnd, -16),
            bool(user32.IsZoomed(hwnd)),
            (origin[0], origin[1], origin[0] + rect[2], origin[1] + rect[3]),
            tuple(info.monitor),
        )

    def edge_zone(self, rail, edge, side='right'):
        # Zone de survol = bosse affichée (contenu + tiroir + chevron, alignée sur son bord d'écran dans la fenêtre de
        # taille fixe), +-16 px en vertical, jusqu'au bord de l'écran.
        rg = rail.geometry()
        bw = float(rail.property('bumpWidth') or rg.width())
        bh = float(rail.property('bumpHeight') or rg.height())
        offset = float(rail.property('offset') or 0)
        by = rg.y() + (rg.height() - bh) / 2
        if side == 'left':
            bx = rg.x() - offset + bw
            return QRect(int(edge), int(by) - 16, int(bx - edge) + 17, int(bh) + 32)
        bx = rg.x() + rg.width() - bw + offset
        return QRect(int(bx) - 16, int(by) - 16, int(edge - bx) + 17, int(bh) + 32)

    def pill_window(self):
        # Fenêtre de la Pilule (capsule du haut) quand elle est affichée : le bord haut ne doit pas ouvrir le panneau au-dessus
        # d'elle, et la survoler garde le panneau ouvert.
        for window in QApplication.topLevelWindows():
            if window.objectName() == 'livePill' and window.isVisible():
                return window
        return None

    def social_zone(self, screen_right):
        return self.edge_zone(self.social_win, screen_right, 'right')

    def edge_rail(self, rail, side, point, geometry, full, now):
        # Logique commune de déclenchement et de masquage des rails de bord cachés : apparition au bord de l'écran,
        # masquage 0,5 s après que le pointeur a quitté la bosse affichée.
        key = 'social' if side == 'right' else 'bookmarks'
        attr = 'away_' + key
        event = (key + 'Peek', key + 'Hide')
        margin = int(
            self._state.get("settings", {}).get(
                "rightActivationMargin" if side == 'right' else "leftActivationMargin", 2
            )
        )
        rail_h = float(rail.property('bumpHeight') or rail.height() or 300)
        at_edge = point.x() >= geometry.right() - margin if side == 'right' else point.x() <= geometry.left() + margin
        # Un écran voisin de ce côté fait du bord partagé un simple passage, pas un déclencheur.
        edge_x = geometry.right() if side == 'right' else geometry.left()
        adjacent = any(
            o.geometry() != geometry
            and (o.geometry().left() <= edge_x + 1 if side == 'right' else o.geometry().right() >= edge_x - 1)
            and (o.geometry().left() >= edge_x - 1 if side == 'right' else o.geometry().right() <= edge_x + 1)
            and o.geometry().top() < geometry.bottom()
            and o.geometry().bottom() > geometry.top()
            for o in QApplication.screens()
        )
        trigger = at_edge and not adjacent and abs(point.y() - geometry.center().y()) < rail_h / 2 + 60
        inside = rail.isVisible() and self.edge_zone(
            rail, geometry.right() if side == 'right' else geometry.left(), side
        ).contains(point)
        if trigger and not full:
            self.shellEvent.emit(event[0])
            setattr(self, attr, 0)
        elif inside or not rail.property('shown') or key in self.tutorial_hold:
            setattr(self, attr, 0)
        else:
            if not getattr(self, attr):
                setattr(self, attr, now)
            if now - getattr(self, attr) > 0.5 and not self.args.preview:
                self.shellEvent.emit(event[1])
                setattr(self, attr, 0)

    def poll_pointer(self):
        try:
            self._poll_pointer()
        finally:
            self.pointer_pace()

    def top_auto_close_armed(self):
        # Fermeture à la sortie du pointeur pour un panneau déployé : préférence active, pointeur déjà entré depuis
        # l'ouverture (une ouverture au clavier avec la souris ailleurs ne se referme pas), et rien qui retienne le panneau
        # (bouton enfoncé, glisser, boîte de dialogue, saisie de texte, réglages : propriété QML holdOpen).
        if not self._state.get('settings', {}).get('autoCloseOnLeave', True) or not self.top_seen:
            return False
        if QApplication.mouseButtons() != Qt.NoButton or getattr(self, '_file_drag_down', False):
            return False
        return not self.top.property('holdOpen')

    def _poll_pointer(self):
        self.poll_file_drag()
        if not self.top:
            return
        if self.modal:
            return
        if self.args.backend_pid and time.monotonic() > self.health_at:
            self.health_at = time.monotonic() + 2
            handle = ctypes.windll.kernel32.OpenProcess(0x1000, False, self.args.backend_pid)
            if not handle:
                QApplication.quit()
                return
            ctypes.windll.kernel32.CloseHandle(handle)
        point = QCursor.pos()
        screen = QApplication.screenAt(point) or QApplication.primaryScreen()
        if screen != self._screen:
            self._screen = screen
            self.geometryChanged.emit()
            self.frameChanged.emit()
            self.changed.emit()
        now = time.monotonic()
        geometry = screen.geometry()
        # La liste des écrans en plein écran est rafraîchie avant la sortie silencieuse : sinon elle reste périmée tant que le
        # mode silencieux est lent, et l'appui sur Win ne trouve plus l'écran.
        backend_full = getattr(self, '_backend_fullscreen', False)
        full = screen.name() in self.fullscreen_names if backend_full else self.fullscreen()
        fullscreen_names = (
            self.fullscreen_names
            if backend_full
            else tuple(s.name() for s in QApplication.screens() if self.fullscreen(s))
        )
        if fullscreen_names != self.fullscreen_names:
            self.fullscreen_names = fullscreen_names
            self.frameChanged.emit()
            self.dock_peek_sync()
        if self.quiet_slow() and not self.top_shown():  # silencieux partout et aucun panneau ouvert : pas de suivi de bord, pas d'apparition, pas de rail
            self.edge_policy.away_since = 0
            self.away_top = self.away_social = self.away_bookmarks = 0
            # Seuls restent le maintien de 0,5 s sur la bande du bord haut et, pendant une révélation Win, le bord haut direct.
            margin = int(self._state.get("settings", {}).get("topActivationMargin", 2))
            if self.peek_screen == screen.name() and self.top_band(point, geometry, margin) and not self.winjets_editing():
                self.shellEvent.emit('peek')
            self.top_dwell_track(self.top_band(point, geometry, 1) and not self.winjets_editing())
            return
        dock_full = (
            self.dock_quiet(screen) if backend_full else full
        )  # préférence désactivée : le dock garde son comportement de bord normal en plein écran
        full = full or (self.quiet_on and self.quiet_forced == 'on')
        panel_width = float(self.top.property('panelWidth') or self.top.width())
        panel_height = float(self.top.property('panelHeight') or self.top.height())
        panel_rect = QRect(
            round(self.top.x() + (self.top.width() - panel_width) / 2),
            self.top.y(),
            round(panel_width),
            round(panel_height),
        )
        pill_win = self.pill_window() if point.y() < geometry.top() + 400 else None
        # Seulement si la Pilule est sur l'écran du pointeur.
        pill = pill_win.geometry() if pill_win is not None else None
        dock_edge = self._state.get('settings', {}).get('dockEdge', 'left')
        dock_top_overlap = (
            dock_edge == 'top'
            and self.dock is not None
            and self.dockVisible
            and self.dock.geometry().adjusted(-4, -4, 4, 4).contains(point)
        )
        # La Pilule se déplace sur le périmètre : seule sa position réelle compte, et seulement si elle touche le bord haut.
        if pill is not None and (not geometry.contains(pill.center()) or pill.top() > geometry.top() + 80):
            pill = None
        over_pill = pill is not None and pill.adjusted(-8, -8, 8, 8).contains(point)
        reaching = over_pill or getattr(self, 'pill_was_over', False)
        self.pill_was_over = over_pill
        top_inside = self.top_shown() and (panel_rect.adjusted(-12, -2, 12, 16).contains(point) or over_pill)
        top_edge = (
            geometry.top()
            <= point.y()
            <= geometry.top() + int(self._state.get("settings", {}).get("topActivationMargin", 2))
            and abs(point.x() - geometry.center().x()) < 460
            and not dock_top_overlap
            and not pill_blocks_edge(pill, point.x(), bool(pill_win and pill_win.property('expanded')), reaching)
        )
        # A hover already present during startup must not reveal the shell. Arm only after the
        # pointer has first left the activation zone; then reveal once per real edge entry.
        edge_gate = getattr(self, '_top_edge_gate', None)
        if edge_gate is None:
            edge_gate = self._top_edge_gate = EdgeHoverGate()
        top_edge_entered = edge_gate.update(top_edge)
        top_edge_trigger = top_edge_entered
        # Plein écran : seul un maintien sur la bande de 1-2 px ouvre le panneau (révélation Win active : ouverture immédiate).
        self.top_dwell_track(
            full and top_edge and point.y() <= geometry.top() + 1 and self.peek_screen != screen.name()
            and not self.winjets_editing()
        )
        if self.fileDragNearTop:
            if self.top_shown():
                self.navigate('close')
            self.away_top = 0
        elif top_edge_trigger and (not full or self.peek_screen == screen.name()):
            if not self.winjets_editing():
                self.shellEvent.emit('peek')
            self.away_top = 0
        elif top_inside:
            self.away_top = 0
            # Match Caelestia's dashboard.showOnHover behaviour: the edge preview is only a
            # trigger surface; entering it expands the complete dashboard, not just its tab strip.
            if should_expand_top_peek(
                peek_only=bool(self.top.property('peekOnly')),
                pointer_inside=True,
                mouse_pressed=QApplication.mouseButtons() != Qt.NoButton,
                file_dragging=bool(getattr(self, '_file_drag_down', False)),
                winjets_editing=self.winjets_editing(),
            ):
                self.navigate('dashboard')
            self.top_seen = True
        elif (
            self.top_shown()
            and now > self.opening_until
            and 'panel' not in self.tutorial_hold
            and (panel_height < 95 or self.top_auto_close_armed())
        ):
            if not self.away_top:
                self.away_top = now
            # Panneau déployé : délai de grâce court ; simple aperçu du bord : 0,55 s historique.
            if now - self.away_top > (0.55 if panel_height < 95 else 0.35) and not self.args.preview:
                self.navigate('close')
        else:
            self.away_top = 0  # panneau retenu (saisie, bouton enfoncé...) : le délai de grâce repart à zéro
        if self.social_win and self.socialRailVisible and dock_edge != 'right':
            self.edge_rail(self.social_win, 'right', point, geometry, full, now)
        else:
            self.away_social = 0
        if self.bookmarks_win and self.bookmarksRailVisible and dock_edge != 'left':
            self.edge_rail(self.bookmarks_win, 'left', point, geometry, full, now)
        else:
            self.away_bookmarks = 0
        if self.dock and not self.dockVisible:
            self.edge_policy.away_since = 0
            self.client.subscription['dock'] = False  # dock désactivé : pas de suivi du bord inférieur, rien d'abonné
        elif self.dock and self.dockVisible and dock_full:
            self.edge_policy.away_since = (
                # plein écran : le chrome reste masqué, ni révélation ni minuteur ; l'état de repos reprend à la
                # sortie
                0
            )
        elif self.dock and self.dockStatic:
            # Barre fixe : toujours affichée, aucune révélation ni masquage au bord bas.
            self.edge_policy.away_since = 0
            self.client.subscription['dock'] = True
        elif self.dock and self.dockVisible:
            self.client.subscription['dock'] = bool(self.dock.property('shown'))
            dock_inside = self.dock.isVisible() and self.dock.geometry().adjusted(-8, -10, 8, 4).contains(point)
            menu_open = bool(self.dock.property('menuOpen'))
            if menu_open:
                dock_inside = True
            dock_edge = self._state.get('settings', {}).get('dockEdge', 'left')
            at_dock_edge = {
                'left': point.x() <= geometry.left() + 7,
                'right': point.x() >= geometry.right() - 7,
                'top': point.y() <= geometry.top() + 7,
                'bottom': point.y() >= geometry.bottom() - 7,
            }.get(dock_edge, point.x() <= geometry.left() + 7)
            decision = self.edge_policy.update(
                now, at_dock_edge, dock_inside, dock_full, now < self.force_dock or 'dock' in self.tutorial_hold
            )
            if decision is True:
                self.shellEvent.emit('dock')
            elif decision is False and not self.args.preview:
                self.shellEvent.emit('dockHide')

    def apply_surface_visibility(self, *args):
        # Une surface désactivée dans les réglages est vraiment masquée (pas seulement transparente) et son masque de
        # saisie en cache est supprimé, pour qu'une réactivation le réapplique.
        if not self._state.get('settings'):
            return  # pas encore d'instantané : ne jamais masquer une surface sur les valeurs par défaut
        flags = (self.dockVisible, self.socialRailVisible, self.bookmarksRailVisible)
        if flags == getattr(self, '_surface_flags', None):
            return
        self._surface_flags = flags
        for win, on in zip((self.dock, self.social_win, self.bookmarks_win), flags):
            if win is None or on:
                continue
            if win.isVisible():
                win.setVisible(False)
            win.setMask(QRegion())
            if self.surface_scene:
                self.surface_scene.input_masks.pop(int(win.winId()), None)

    def pointer_pace(self):
        if self.quiet_slow() and not self.top_shown():
            point = QCursor.pos()
            screen = QApplication.screenAt(point) or QApplication.primaryScreen()
            # 250 ms seulement à ≤ 8 px du bord haut d'un écran en plein écran (maintien de 0,5 s à détecter) ; 500 ms sinon.
            edge = screen.name() in self.fullscreen_names and point.y() - screen.geometry().top() <= 8
            interval = 250 if edge else 500
            if self.pointer.interval() != interval:
                self.pointer.setInterval(interval)
            return
        point = QCursor.pos()
        geometry = (QApplication.screenAt(point) or QApplication.primaryScreen()).geometry()
        now = time.monotonic()
        # Rythme adaptatif : 90 ms pendant une révélation, bouton enfoncé (glisser de fichier) ou pointeur à moins de
        # 48 px d'un bord d'écran ; 250 ms sinon.
        # Seuls comptent les bords qui portent une surface visible : le déclencheur du panneau haut toujours, le dock
        # du bas et les rails latéraux seulement s'ils sont activés.
        edges = [point.y() - geometry.top()]
        if self.dockVisible:
            dock_edge = self._state.get('settings', {}).get('dockEdge', 'left')
            edges.append({
                'left': point.x() - geometry.left(),
                'right': geometry.right() - point.x(),
                'top': point.y() - geometry.top(),
                'bottom': geometry.bottom() - point.y(),
            }.get(dock_edge, point.x() - geometry.left()))
        dock_edge = self._state.get('settings', {}).get('dockEdge', 'left')
        if self.bookmarksRailVisible and dock_edge != 'left':
            edges.append(point.x() - geometry.left())
        dock_edge = self._state.get('settings', {}).get('dockEdge', 'left')
        if self.socialRailVisible and dock_edge != 'right':
            edges.append(geometry.right() - point.x())
        near = min(edges) <= 48
        active = (
            near
            or self.away_top
            or self.away_social
            or self.away_bookmarks
            or now < self.force_dock
            or bool(self.tutorial_hold)
            or getattr(self, '_file_drag_down', False)
            or bool(user32.GetAsyncKeyState(1) & 0x8000)
        )
        if self.top_shown() and float(self.top.property('panelHeight') or 0) >= 95:
            active = True  # panneau ouvert ; la barre repliée est couverte par away_top et la proximité du bord
        for win, on in (
            (self.dock, self.dockVisible),
            (self.social_win, self.socialRailVisible),
            (self.bookmarks_win, self.bookmarksRailVisible),
        ):
            if win and on and (win.property('shown') or win.property('menuOpen')):
                active = True
        interval = 90 if active else 250
        if self.pointer.interval() != interval:
            self.pointer.setInterval(interval)
