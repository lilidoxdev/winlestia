"""Palette de recherche : requêtes, fichiers indexés et exécution d’un résultat."""
from __future__ import annotations
import app_state
import os
import run_targets
import threading
from PySide6.QtCore import QTimer, Slot
from search import emoji_choices, palette_search, settings_uri_known


class PaletteMixin:
    """Palette de recherche : requêtes, fichiers indexés et exécution d’un résultat."""

    @Slot(str)
    def searchPalette(self, text):
        self.query = text
        self._results = palette_search(text, self._state, app_state.TRANSLATOR.language, self._windows)
        self.searchChanged.emit()

    def palette_lifecycle(self, was):
        if self.mode == 'palette' and was != 'palette':
            # Après les premières images de l'animation d'ouverture ; les frappes (searchPalette) restent immédiates.
            QTimer.singleShot(200, self.palette_windows)
        elif was == 'palette' and self.mode != 'palette':
            self._windows = []
            self.fileQuery('')

    def palette_windows(self):
        if self.mode == 'palette':
            self.action('windowList', {})

    @Slot(str)
    def fileQuery(self, term):
        # Moins de 2 caractères : aucune requête. Sinon un minuteur de 200 ms envoie le dernier terme ; les réponses
        # plus anciennes sont écartées par la génération.
        self._file_gen += 1
        self._file_term = term.strip()
        self._file_items = []
        if self._file_timer is None:
            self._file_timer = QTimer(self)
            self._file_timer.setSingleShot(True)
            self._file_timer.setInterval(200)
            self._file_timer.timeout.connect(self.file_send)
        self._file_timer.stop()
        if len(self._file_term) < 2:
            if self._file_sent:
                self._file_sent = False
                self.action('fileCancel', {})
            self._file_status = 'idle'
        else:
            self._file_status = 'searching'
            self._file_timer.start()
        self.fileChanged.emit()

    def file_send(self):
        self._file_sent = True
        self.action('fileSearch', {'term': self._file_term, 'gen': self._file_gen})

    def files_arrived(self, data):
        if not isinstance(data, dict) or data.get('gen') != self._file_gen or self.mode != 'palette':
            return
        gen = self._file_gen
        self._file_status = str(data.get('status') or 'ok')
        self._file_items = [
            {
                'id': 'file:%d' % int(f.get('index', 0)),
                'index': int(f.get('index', 0)),
                'gen': gen,
                'name': str(f.get('name') or ''),
                'comment': str(f.get('path') or ''),
                'icon': 'draft',
                'kind': 'file',
            }
            for f in (data.get('items') or [])
            if isinstance(f, dict)
        ]
        self.fileChanged.emit()

    @Slot(str, result='QVariantList')
    def emojiChoices(self, query):
        return emoji_choices(query)

    @Slot('QVariant')
    def executeResult(self, value):
        if hasattr(value, 'toVariant'):
            value = value.toVariant()
        if not value:
            return
        kind = value.get('kind', 'app')
        key = value.get('id', '')
        if kind == 'navigate':
            self.navigate(key)
        elif kind == 'calc':
            self.dismissPanel()  # rien n'est lancé : la fenêtre précédente retrouve la main
            self.action('copyText', {'text': value['name'][2:]})
        elif kind == 'autocomplete':
            self.prefillPalette(key)
        elif kind == 'session':
            # Toute action de session, verrouillage compris, attend la boîte de confirmation de Main.qml, qui envoie
            # elle-même confirmed:true.
            if key in ('shutdown', 'restart', 'logout', 'lock', 'sleep', 'hibernate'):
                self.sessionRequested.emit(key)
        elif kind == 'wallpaper':
            self.dismissPanel()
            self.setWallpaper(key)
        elif kind == 'emoji':
            self.dismissPanel()
            self.action('copyText', {'text': key})
        elif kind == 'window':
            hwnd = value.get('hwnd')
            if isinstance(hwnd, int) and any(w.get('hwnd') == hwnd for w in self._windows):
                self.closePanel()
                self.action('activate', {'hwnd': hwnd})
        elif kind == 'setting':
            if settings_uri_known(key):
                self.closePanel()
                self.start_target(key)
        elif kind == 'run':
            # Commande avec arguments : seulement celle que la dernière recherche a proposée, sans interpréteur.
            if run_targets.offered(key):
                self.closePanel()
                self.start_target(key, str(value.get('arguments', '')))
        elif kind == 'file':
            # Le backend retrouve le chemin dans son dernier résultat ; seuls une génération et un index repartent
            # (mis en file avant la fermeture du panneau, qui annule la recherche).
            if value.get('gen') == self._file_gen and self.mode == 'palette':
                self.action('fileOpen', {'gen': value['gen'], 'index': value.get('index', -1)})
                self.closePanel()
        else:
            # Son et capture n'ouvrent que nos propres surfaces, un genre inconnu n'ouvre rien : la fenêtre
            # précédente reste celle à retrouver.
            if kind in ('app', 'systemRecent', 'quickTab', 'website', 'web') or (
                kind == 'command' and key not in ('audio', 'capture')
            ):
                self.closePanel()
            else:
                self.dismissPanel()
            self.action('paletteRun', {'kind': kind, 'id': key, 'query': self.query})

    def palette_field(self):
        def visit(item):
            if item.objectName() == 'paletteQuery':
                return item
            return next((found for found in map(visit, item.childItems()) if found is not None), None)

        return visit(self.top.contentItem()) if self.top else None

    # Texte à chercher à l'ouverture : le champ n'est vidé qu'une fois par ouverture, la frappe déjà saisie reste.
    @Slot(result=str)
    def beginPalette(self):
        field = self.palette_field()
        if field is None:
            return ''
        if self._palette_fresh:
            self._palette_fresh = False
            field.setProperty('text', '')
        return field.property('text') or ''

    def start_target(self, target, arguments=''):
        """Ouvre une cible en tâche de fond : un partage réseau injoignable ne doit pas figer l'interface."""

        def run():
            try:
                # Dossier : séparateur final, sinon ShellExecute peut lancer un « dossier.exe » voisin.
                opened = os.path.join(target, '') if os.path.isdir(target) else target
                os.startfile(opened, 'open', arguments, os.path.expanduser('~'))
            except OSError:
                # Fichier introuvable ou sans application associée : rien à ouvrir.
                pass

        threading.Thread(target=run, daemon=True).start()

    @Slot()
    def focusPalette(self):
        self.beginPalette()
        field = self.palette_field()
        if field is not None:
            field.forceActiveFocus()

    @Slot(str)
    def prefillPalette(self, text):
        self._palette_fresh = False  # le texte imposé n'est pas à vider
        def visit(item):
            if item.objectName() == 'paletteQuery':
                item.setProperty('text', text)
                return True
            return any(visit(child) for child in item.childItems())

        if self.top:
            visit(self.top.contentItem())
        self.searchPalette(text)
