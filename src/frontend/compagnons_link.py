# Les compagnons IA vus du shell : lance le moteur (compagnons/moteur.py), garde les choix de l'utilisateur et expose l'etat au dock.
# Le moteur est un processus enfant : il observe les applications IA et anime les robots du bureau ; son entree fermee, il s'arrete.
import json
import os
import sys
import time
from pathlib import Path

from atomicfile import write_text
from PySide6.QtCore import Property, QObject, QProcess, QTimer, Signal, Slot
from PySide6.QtGui import QRegion

MOTEUR = Path(__file__).resolve().parent / 'compagnons' / 'moteur.py'
START_DELAY_MS = 4000  # apres le demarrage du shell, qui passe en premier
RESTARTS = 3


class CompagnonsLink(QObject):
    changed = Signal()
    botsChanged = Signal()
    positionChanged = Signal()  # a part : elle change a chaque pixel pendant qu'on fait glisser les personnages

    def __init__(self, config, language, parent=None, command=None):
        super().__init__(parent)
        self.path = Path(config) / 'compagnons.json'
        self.language, self.command = language, command or [sys.executable, str(MOTEUR)]
        try:
            data = json.loads(self.path.read_text(encoding='utf-8'))
        except (OSError, ValueError):
            data = {}
        data = data if isinstance(data, dict) else {}
        self._enabled = bool(data.get('enabled', True))
        # les personnages du dock et les robots du bureau, coupables chacun ; une valeur inattendue vaut « allume »
        self._pixels, self._robots = (data.get(k) is not False for k in ('pixels', 'robots'))
        self._position = self._place(data.get('position'))
        self._installed = data.get('installed')
        self._installed = [a for a in self._installed if isinstance(a, dict) and a.get('key')] if isinstance(self._installed, list) else []
        # None : jamais choisi, toutes les applications presentes ont leur compagnon
        self._active = data['actifs'] if isinstance(data.get('actifs'), list) else None
        self._cadre = {}
        self._bots, self._places, self._buffer, self.process, self.failures = [], {}, b'', None, 0

    # --- processus
    def start(self):
        if self.process or not self._wanted() or self._active == []:
            return
        process = self.process = QProcess(self)
        self._sent_language, started = self.language(), time.monotonic()
        process.setProcessChannelMode(QProcess.ProcessChannelMode.SeparateChannels)
        process.setStandardErrorFile(QProcess.nullDevice())
        process.readyReadStandardOutput.connect(self._read)
        process.finished.connect(lambda *_: self._finished(process, started))
        process.errorOccurred.connect(lambda error: error == QProcess.ProcessError.FailedToStart and self._finished(process, started))
        process.start(self.command[0], [*self.command[1:], '--langue', self._sent_language, '--shell', str(os.getpid())])

    def _wanted(self):
        return self._enabled and (self._pixels or self._robots)

    @staticmethod
    def _place(value):
        """0 a 1 le long du dock ; -1 : la place automatique."""
        if isinstance(value, (int, float)) and not isinstance(value, bool) and 0 <= value <= 1:
            return float(value)
        return -1.0

    def stop(self, wait=0):
        process, self.process = self.process, None
        if process:
            process.closeWriteChannel()
        if wait:  # fermeture : detruire un QProcess encore vivant fait tomber Qt, y compris celui d'un arret tout juste demande
            for child in self.findChildren(QProcess):
                if child.state() != QProcess.ProcessState.NotRunning and not child.waitForFinished(wait):
                    child.kill()
                    child.waitForFinished(1000)
        self._buffer = b''
        if self._bots:
            self._bots = []
            self.botsChanged.emit()

    def _finished(self, process, started):
        # pas de deleteLater : le lien possede ses processus, une seconde liberation fait tomber Qt
        if process is not self.process:
            return  # un arret demande
        # une panne apres cinq minutes saines ne compte pas avec les precedentes
        healthy = time.monotonic() - started > 300
        self.process, self.failures = None, 1 if healthy else self.failures + 1
        self.stop()
        if self.failures <= RESTARTS:
            QTimer.singleShot(5000 * self.failures, self.start)

    def _send(self, **order):
        if self.process:
            self.process.write((json.dumps(order) + '\n').encode())

    def _read(self):
        if not self.process:
            return
        self._buffer += bytes(self.process.readAllStandardOutput())
        *lines, self._buffer = self._buffer.split(b'\n')
        for line in lines:
            try:
                data = json.loads(line)
            except ValueError:
                continue
            if 'installed' in data:
                if data['installed'] != self._installed:
                    self._installed = data['installed']
                    self._save()
                self._send(ordre='cadre', **self._cadre)
                self._send(ordre='places', places=self._places)
                self._send(ordre='robots', on=self._robots)
                self._send(ordre='actifs', keys=self.active)
                self.changed.emit()
            if 'bots' in data:
                self._bots = data['bots']
                self.botsChanged.emit()

    def _save(self):
        data = {'enabled': self._enabled, 'installed': self._installed, 'pixels': self._pixels, 'robots': self._robots}
        if self._position >= 0:
            data['position'] = self._position
        if self._active is not None:
            data['actifs'] = self._active
        try:
            write_text(self.path, json.dumps(data, ensure_ascii=False))
        except OSError:
            pass

    # --- pour QML
    @property
    def active(self):
        keys = [a['key'] for a in self._installed]
        return keys if self._active is None else [k for k in keys if k in self._active]

    enabled = Property(bool, lambda self: self._enabled, notify=changed)
    installed = Property('QVariantList', lambda self: self._installed, notify=changed)
    activeKeys = Property('QVariantList', lambda self: self.active, notify=changed)
    bots = Property('QVariantList', lambda self: self._bots, notify=botsChanged)
    pixels = Property(bool, lambda self: self._pixels, notify=changed)
    robots = Property(bool, lambda self: self._robots, notify=changed)
    position = Property(float, lambda self: self._position, notify=positionChanged)

    @Slot(bool)
    def setPixels(self, on):
        if on == self._pixels:
            return
        self._pixels = on
        if not on:
            self.setPlaces({})  # plus de personnage a rejoindre : les robots partent du bas de l'ecran
        self._apply()

    @Slot(bool)
    def setRobots(self, on):
        if on == self._robots:
            return
        self._robots = on
        self._send(ordre='robots', on=on)
        self._apply()

    def _apply(self):
        self.failures = 0
        self._save()
        self.start() if self._wanted() else self.stop()
        self.changed.emit()

    @Slot(float)
    def previewPosition(self, value):
        """La place suivie en direct pendant un glissement, sans rien enregistrer."""
        value = self._place(value)
        if value != self._position:
            self._position = value
            self.positionChanged.emit()

    @Slot(float)
    def setPosition(self, value):
        self.previewPosition(value)
        self._save()

    @Slot(bool)
    def setEnabled(self, on):
        if on == self._enabled:
            return
        self._enabled, self.failures = on, 0
        self._save()
        self.start() if on else self.stop()
        self.changed.emit()

    @Slot(str, bool)
    def setActive(self, key, on):
        keys = [k for k in self.active if k != key] + ([key] if on else [])
        self._active = [a['key'] for a in self._installed if a['key'] in keys]
        self._save()
        if self.process:
            self._send(ordre='actifs', keys=self._active)
            if not self._active:
                self.stop()
        else:
            self.start()
        self.changed.emit()

    @Slot(str)
    def open(self, key):
        self._send(ordre='ouvrir', key=key)

    @Slot(str)
    def stroll(self, key):
        """Le robot sort se promener sur le bureau, ou rentre au dock."""
        self._send(ordre='promener', key=key)

    def set_frame(self, epaisseur, pleins, echelle):
        """Le contour dessine autour de l'ecran (0 : aucun), les ecrans en plein ecran ou il s'efface, l'echelle de l'interface."""
        cadre = {'epaisseur': epaisseur, 'pleins': list(pleins), 'echelle': echelle}
        if cadre != self._cadre:
            self._cadre = cadre
            self._send(ordre='cadre', **cadre)

    @Slot('QVariantMap')
    def setPlaces(self, places):
        """Ou se tient chaque personnage du dock : le robot en part et y revient."""
        if places != self._places:
            self._places = places
            self._send(ordre='places', places=places)

    @Slot(QObject, float, float, float, float)
    def setZone(self, window, x, y, width, height):
        """Restreint la fenetre des compagnons a ce qui est dessine : au-dessus, les clics vont a l'application."""
        window.setMask(QRegion(int(x), int(y), int(width), int(height)))

    @Slot()
    def refreshLanguage(self):
        language = self.language()
        if self.process and language != self._sent_language:  # appele a chaque reglage touche, curseurs compris
            self._sent_language = language
            self._send(ordre='langue', langue=language)
