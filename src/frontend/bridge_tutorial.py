"""Visite guidée : démarrage différé (verrou, plein écran), fin enregistrée, maintien des surfaces de bord."""
from __future__ import annotations

import ctypes
import os
import time
from ctypes import wintypes
from PySide6.QtCore import QObject, Qt, Slot
from PySide6.QtGui import QGuiApplication
import app_state
from app_state import CONFIG, ROOT
import tutorial
from bridge_pointer import side_adjacent
from search import wallpaper_choices

# Surface de bord -> (événement d'affichage, événement de masquage) ; None = pas d'événement pour le dock en aperçu.
EDGE_EVENTS = {'dock': ('dock', 'dockHide'), 'social': ('socialPeek', 'socialHide'), 'bookmarks': ('bookmarksPeek', 'bookmarksHide')}


class TutorialMixin:
    """Etat de la visite : en attente (jamais vue ou nouvelle installation), en cours, maintien du dock et des rails."""

    def init_tutorial(self):
        self.tutorial_wait = tutorial.is_pending(CONFIG, ROOT)
        self.tutorial_on = False
        self.tutorial_ready = True  # Bridge le met à False jusqu'à ce que Main.qml signale dock et panneau prêts
        self.tutorial_broken = False  # erreur QML : pas de nouvel essai avant redémarrage ou relance manuelle
        self.tutorial_step = 'welcome'  # étape en cours, en mémoire seulement : reprise après une interruption
        self.tutorial_screen = None  # écran de la visite, figé à son ouverture
        self.tutorial_resumed = False  # reprise automatique : la visite revient sans prendre le focus
        self.tutorial_hold = set()
        self.preview_hold = set()  # surfaces gardées affichées par un curseur de taille des réglages (aperçu en direct)

    def tutorial_check(self, *args):
        """Lance la visite dès que tout est calme : instantané reçu, pas verrouillé, pas de plein écran. Appelé sur
        les changements d'état (pas de minuteur)."""
        busy = (self._state.get('lock') or {}).get('locked') or self.tutorial_fullscreen()
        if self.tutorial_on and busy:
            self.abortTutorial()  # verrou ou plein écran en pleine visite : interrompue, pas vue ; reprise plus tard
            return
        if not self.tutorial_wait or self.tutorial_on or not self._state.get('settings') or not self.top:
            return
        if self.tutorial_broken or not self.tutorial_ready:
            return
        if busy:
            return
        self.tutorial_wait = False
        self.tutorial_on = True
        display = self.tutorial_target()
        if display is not None:
            self.tutorial_screen = display.name()
            self.tutorialScreenChanged.emit()
        self.tutorialPendingChanged.emit()
        self.tutorialRequested.emit()

    def tutorial_target(self):
        """Écran de la visite : celui figé à l'ouverture, le principal s'il a été débranché, sinon l'écran de travail."""
        if self.tutorial_screen is not None:
            named = next((s for s in QGuiApplication.screens() if s.name() == self.tutorial_screen), None)
            return named or QGuiApplication.primaryScreen()
        return getattr(self, '_screen', None)

    def tutorial_fullscreen(self):
        """Plein écran sur l'écran de la visite seulement : ailleurs, elle continue."""
        display = self.tutorial_target()
        if display is None:
            return self.screenFullscreen
        return display.name() in self.fullscreen_names

    def tutorial_rect(self):
        return self.tutorial_target().geometry()

    def tutorial_blocked_sides(self):
        """Bords partagés avec un écran voisin : le rail ne s'y déclenche jamais."""
        geometry = self.tutorial_target().geometry()
        return [side for side in ('left', 'right') if side_adjacent(geometry, side)]

    def tutorial_pending(self):
        return self.tutorial_wait or self.tutorial_on

    @Slot()
    def tutorialShellReady(self):
        """Signalé une fois par Main.qml : dock posé et rendu à blanc fini."""
        self.tutorial_ready = True
        self.tutorial_check()

    @Slot()
    def startTutorial(self):
        """Depuis les réglages : ferme les réglages puis relance la visite au début (même verrou et plein écran que le premier
        lancement)."""
        if getattr(self, 'mode', 'close') != 'close':
            self.closePanel()
        if self.tutorial_on:
            self.abortTutorial()
        self.tutorial_step = 'welcome'
        self.tutorial_broken = False
        self.tutorial_resumed = False
        self.tutorial_screen = None
        self.tutorial_wait = True
        self.tutorialPendingChanged.emit()
        self.tutorial_check()

    @Slot(str)
    def setTutorialStep(self, step):
        self.tutorial_step = step

    @Slot(result=str)
    def tutorialResumeStep(self):
        return self.tutorial_step

    @Slot(result=bool)
    def tutorialQuiet(self):
        return self.tutorial_resumed

    @Slot(result=bool)
    def altPressed(self):
        """Distingue Alt+F4 d'une fermeture de l'application."""
        return bool(QGuiApplication.queryKeyboardModifiers() & Qt.AltModifier)

    @Slot(result=str)
    def tutorialWallpaperOrigin(self):
        """Fond actuel, sous le chemin que setWallpaper accepte ; vide s'il ne peut pas être remis (absent du catalogue,
        ou différent d'un écran à l'autre)."""
        paths = {os.path.normcase(os.path.normpath(m.get('path') or '')) for m in self.walltheme.monitors}
        if len(paths) != 1:
            return ''
        current = paths.pop()
        return next((w['path'] for w in wallpaper_choices('') if os.path.normcase(os.path.normpath(w['path'])) == current), '')

    @Slot()
    def postponeTutorial(self):
        """« Plus tard » : rien n'est enregistré, la visite reviendra au prochain démarrage du frontend."""
        if not self.tutorial_on:
            return
        self.tutorial_on = False
        self.tutorial_wait = False
        self.tutorial_release()
        self.tutorialPendingChanged.emit()

    @Slot(QObject)
    def activateTutorial(self, window):
        """Une demande d'activation (ouverture de la visite ou clic sur « Reprendre ») : premier plan forcé, une seule fois."""
        if window is None:
            return
        window.requestActivate()
        if not self.args.preview:
            self.foreground.api.force(int(window.winId()))

    @Slot(QObject)
    def excludeFromCapture(self, window):
        """Retire la pastille des captures d'écran (WDA_EXCLUDEFROMCAPTURE)."""
        if window is not None and not self.args.preview:
            ctypes.windll.user32.SetWindowDisplayAffinity(wintypes.HWND(int(window.winId())), 0x11)

    @Slot(str)
    def tutorialFailed(self, reason):
        """Scène impossible à charger : journalisé, sans relance automatique."""
        app_state.append_log(f'{time.strftime("%H:%M:%S")} visite guidée : {reason}\n', CONFIG / 'frontend.log')
        self.tutorial_broken = True
        self.abortTutorial()

    def tutorial_release(self):
        for name in list(self.tutorial_hold):
            self.holdEdge(name, False)

    @Slot(bool)
    def finishTutorial(self, completed):
        """Passer ou terminer : enregistré comme vu. Sans effet si la visite n'est pas en cours."""
        if not self.tutorial_on:
            return
        self.tutorial_on = False
        self.tutorial_wait = False
        self.tutorial_step = 'welcome'
        self.tutorial_resumed = False
        self.tutorial_screen = None
        self.tutorial_release()
        tutorial.save_state(CONFIG, ROOT, bool(completed))
        self.tutorialPendingChanged.emit()

    @Slot()
    def abortTutorial(self):
        """Interruption (verrou, plein écran, erreur QML, destruction) : relâche tout, ne marque pas comme vue et
        ré-arme l'attente ; la prochaine vérification (changement d'état) relancera la visite. Sans effet si inactive."""
        if not self.tutorial_on:
            return
        self.tutorial_on = False
        self.tutorial_wait = True
        self.tutorial_resumed = True
        self.tutorial_release()
        self.tutorialPendingChanged.emit()
        self.tutorialAborted.emit()

    @Slot(str, bool)
    def holdEdge(self, name, on):
        """Garde le dock ou un rail affiché pendant une étape (sans minuteur), le relâche à la sortie."""
        if name == 'panel':  # panneau du haut : maintenu ouvert, sans fermeture au pointeur (pas d'événement)
            (self.tutorial_hold.add if on else self.tutorial_hold.discard)(name)
            return
        events = EDGE_EVENTS.get(name)
        if not events:
            return
        if on:
            self.tutorial_hold.add(name)
            self.shellEvent.emit(events[0])
        else:
            self.tutorial_hold.discard(name)
            if not self.args.preview or name != 'dock':
                self.shellEvent.emit(events[1])

    @Slot(str, bool)
    def previewSurface(self, name, on):
        """Aperçu en direct d'un réglage de taille : garde le dock ou un rail affiché tant que le curseur est manipulé
        (le QML relâche après un court délai unique). Passe par tutorial_hold, donc le pointeur ne le referme pas ;
        une visite guidée en cours garde la surface à la fin de l'aperçu. Ne prend jamais le focus."""
        if name not in EDGE_EVENTS:
            return
        if on:
            if name in self.preview_hold:
                return
            self.preview_hold.add(name)
            if name not in self.tutorial_hold:
                self.holdEdge(name, True)
        elif name in self.preview_hold:
            self.preview_hold.discard(name)
            if not self.tutorial_on:
                self.holdEdge(name, False)

    @Slot(bool)
    def holdDock(self, on):
        self.holdEdge('dock', on)
