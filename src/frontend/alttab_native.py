"""Alt+Tab de Winlestia côté interface : état poussé par le moteur et miniatures DWM (code de la vue d'ensemble).

Le moteur tient la session (liste, sélection, activation) ; ici on affiche et on remonte la souris. Une session terminée ou plus
ancienne que la dernière reçue est ignorée : la vue ne réapparaît jamais après coup."""
from __future__ import annotations
import ctypes
import ctypes.wintypes
from PySide6.QtCore import QObject, QRect, Property, Signal, Slot
from PySide6.QtGui import QGuiApplication
from overview_native import OverviewController
from win_native import MonitorInfo, user32

VK_MENU = 0x12


def alt_down():
    try:
        return bool(user32.GetAsyncKeyState(VK_MENU) & 0x8000)
    except Exception:
        return True


def screen_area(device):
    """Géométrie logique de l'écran Qt posé sur le moniteur Win32 `device` (\\\\.\\DISPLAY1) ; écran principal à défaut."""
    for screen in QGuiApplication.screens():
        geometry = screen.geometry()
        info = MonitorInfo()
        info.size = ctypes.sizeof(info)
        try:
            monitor = user32.MonitorFromPoint(ctypes.wintypes.POINT(geometry.x() + 1, geometry.y() + 1), 2)
            if user32.GetMonitorInfoW(monitor, ctypes.byref(info)) and info.name == device:
                return geometry
        except Exception:
            break
    primary = QGuiApplication.primaryScreen()
    return primary.geometry() if primary else QRect()


class AltTabController(OverviewController):
    shownChanged = Signal()
    itemsChanged = Signal()
    indexChanged = Signal()

    def __init__(self, bridge):
        super().__init__(bridge)
        self._id = 0
        self._ended = 0
        self._shown = False
        self._items = []
        self._index = 0
        self._area = QRect()
        self._view = False
        # La grande miniature : un second emplacement, la même fenêtre étant aussi dans la bande.
        self._hero = OverviewController(bridge)

    shown = Property(bool, lambda s: s._shown, notify=shownChanged)
    items = Property('QVariantList', lambda s: s._items, notify=itemsChanged)
    index = Property(int, lambda s: s._index, notify=indexChanged)
    area = Property(QRect, lambda s: s._area, notify=shownChanged)

    @Slot()
    def attach(self):
        """La vue QML est chargée."""
        self._view = True

    def _send(self, action, **more):
        self.bridge.action('altTabAct', dict({'id': str(self._id), 'action': action}, **more))

    def update(self, message):
        """Clé `altTab` d'une réponse du moteur : {id, open, index, sticky, screen, items (absent si inchangés)}."""
        ident = int(message.get('id', 0))
        if ident <= self._ended or ident < self._id:
            return
        if not message.get('open'):
            self._id = ident
            self._end()
            return
        if ident != self._id:
            self._end()
            self._id = ident
            self._items = []
        items = message.get('items')
        if isinstance(items, list):
            keep = {str(item['hwnd']) for item in items}
            for item in self._items:
                if item['hwnd'] not in keep:
                    self.remove(item['hwnd'])
                    self._hero.remove(item['hwnd'])
            self._items = [dict(item, hwnd=str(item['hwnd'])) for item in items]
            self.itemsChanged.emit()
        self._index = int(message.get('index', 0))
        self.indexChanged.emit()
        if self._shown or not self._items:
            return
        if not self._view:
            self._send('unavailable')
            return
        # Alt déjà relâché pendant le trajet : la validation suit, rien ne doit apparaître.
        if not message.get('sticky') and not alt_down():
            return
        self._area = screen_area(str(message.get('screen', '')))
        self._shown = True
        self.shownChanged.emit()
        self._send('shown')

    def _end(self):
        self._ended = max(self._ended, self._id)
        was = self._shown
        self._shown = False
        self.clear()
        if was:
            self.shownChanged.emit()
        if self._items:
            self._items = []
            self.itemsChanged.emit()

    @Slot(QObject, str, float, float, float, float, float, result=bool)
    def placeHero(self, window, source, x, y, w, h, opacity):
        """La nouvelle miniature est enregistrée avant que l'ancienne soit rendue : aucun trou. Faux si DWM refuse."""
        ok = self._hero.place(window, source, x, y, w, h, opacity)
        for other in list(self._hero._thumbs):
            if not ok or other != int(source):
                self._hero.unregister(other)
        return ok

    @Slot()
    def dropHero(self):
        self._hero.clear()

    @Slot()
    def clear(self):
        super().clear()
        self._hero.clear()

    @Slot(str)
    def hover(self, hwnd):
        for i, item in enumerate(self._items):
            if item['hwnd'] == hwnd and i != self._index:
                self._index = i
                self.indexChanged.emit()
                self._send('hover', hwnd=hwnd)

    @Slot(str)
    def commit(self, hwnd):
        if self._shown:
            self._send('commit', hwnd=hwnd)
            self._end()

    @Slot()
    def cancel(self):
        if self._shown:
            self._send('cancel')
            self._end()

    @Slot(str)
    def closeWindow(self, hwnd):
        if self._shown:
            self._send('close', hwnd=hwnd)
