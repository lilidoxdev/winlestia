"""Verrou au repos : les animations infinies tournent tant qu'on agit, s'arrêtent après le délai et hors verrou."""
import os
import sys
import tempfile
import time
from pathlib import Path

import pytest

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
os.environ.setdefault('WINLESTIA_DATA_DIR', tempfile.mkdtemp(prefix='wl-verrou-'))
pytest.importorskip('PySide6.QtQml')

ROOT = Path(__file__).resolve().parent.parent
FRONT = ROOT / 'src' / 'frontend'
sys.path.insert(0, str(FRONT))
sys.path.insert(0, str(Path(__file__).resolve().parent))

from PySide6.QtCore import QCoreApplication, QEvent, QPointF, Qt, QUrl, qInstallMessageHandler  # noqa: E402
from PySide6.QtGui import QKeyEvent, QMouseEvent  # noqa: E402
from PySide6.QtQuick import QQuickWindow  # noqa: E402

from test_idle_gauges import attendre, chercher  # noqa: E402
from test_qml_runtime import bridge, fautes, messages, pump, qapp, shell  # noqa: E402,F401

# Infinies du verrou : 3 vagues, curseur, respiration, 3 satellites, 7 pastilles.
ATTENDUES = 15
DELAI_MS = 1500


def etat(bridge, locked):
    bridge.update_state({'state': {'lock': {'locked': locked},
                                   'performance': {'cpu': 40, 'memPercent': 0.4, 'diskPercent': 0.5, 'samples': []}}})


def actives(fenetre):
    """Animations infinies (loops == -1) qui avancent réellement."""
    types = ('QQuickSequentialAnimation', 'QQuickNumberAnimation')
    return [a for t in types for a in chercher(fenetre, t)
            if a.property('loops') == -1 and a.property('running') and not a.property('paused')]


def phases(fenetre):
    return [j.property('phase') for j in chercher(fenetre, 'LockGauge')]


def bouger(fenetre):
    point = QPointF(5, 5)
    QCoreApplication.sendEvent(fenetre, QMouseEvent(QEvent.MouseMove, point, point, Qt.NoButton, Qt.NoButton,
                                                    Qt.NoModifier))


def au_repos(fenetre):
    """Curseur plein, marque à l'échelle 1, satellites et pastilles posés en fin de cycle."""
    marque = chercher(fenetre, 'LockMark')[0]
    art = [i for i in chercher(marque, 'QQuickItem') if i.property('side') is not None][0]
    curseur = [r for r in chercher(fenetre, 'QQuickRectangle') if 0 < r.height() > r.width() and r.width() < 20]
    satellites = [t.property('y') for t in chercher(marque, 'QQuickTranslate')]
    toutes = chercher(chercher(fenetre, 'LockFetch')[0], 'QQuickTranslate')
    pastilles = [t.property('y') for t in toutes if t not in chercher(marque, 'QQuickTranslate')]
    return (art.property('scale') == 1 and bool(curseur) and all(c.property('opacity') == 1 for c in curseur)
            and len(satellites) == 3 and len(set(satellites)) == 1 and satellites[0] >= 0
            and len(pastilles) == 7 and not any(pastilles))


def test_verrou_au_repos_puis_reveil(qapp, bridge, shell, messages):
    depuis = len(messages)
    assert bridge.settings.get('motionScale', 1) > 0 and not bridge.reducedEffects
    # La fenêtre principale est celle que Main.qml crée ; l'autre écran est une fenêtre nue enregistrée comme verrou.
    second = QQuickWindow()
    bridge.registerLockWindow(second)
    second.show()
    etat(bridge, True)
    try:
        attendre(qapp, lambda: any(w is not second and w.title().startswith('Winlestia')
                                   for w in bridge.live_lock_windows()), 8)
        principal = next(w for w in bridge.live_lock_windows() if w is not second)
        activite = principal.property('activity')
        attendre(qapp, lambda: len(actives(principal)) == ATTENDUES, 8)
        if activite is not None:
            activite.setProperty('delayMs', DELAI_MS)
        attendre(qapp, lambda: not actives(principal), 15)
        figees = phases(principal)
        for _ in range(20):
            pump(qapp)
            time.sleep(0.01)
        assert phases(principal) == figees and any(figees)
        # `running` retombe avant la fin du dernier cycle (alwaysRunToEnd) : on attend l'état au repos.
        attendre(qapp, lambda: au_repos(principal), 12)

        # Activité sur l'autre écran : le principal repart, la vague depuis sa phase.
        bouger(second)
        assert all(abs(p - f) < 0.05 for p, f in zip(phases(principal), figees))
        attendre(qapp, lambda: len(actives(principal)) == ATTENDUES)

        # Une touche réveille sans être consommée.
        attendre(qapp, lambda: not actives(principal), 15)
        saisie = chercher(principal, 'QQuickTextInput')[0]
        saisie.forceActiveFocus()
        QCoreApplication.sendEvent(principal, QKeyEvent(QEvent.KeyPress, Qt.Key_A, Qt.NoModifier, 'a'))
        assert saisie.property('text') == 'a'
        attendre(qapp, lambda: len(actives(principal)) == ATTENDUES)
        saisie.setProperty('text', '')

        # Hors verrou : plus éveillé, même avec une activité, et la fenêtre disparaît.
        etat(bridge, False)
        bouger(second)
        assert activite.property('awake') is False
        attendre(qapp, lambda: bridge.live_lock_windows() == [second], 8)
        assert not fautes(messages, depuis)
    finally:
        etat(bridge, False)
        bridge.unregisterLockWindow(second)
        second.close()
        pump(qapp)


def test_deux_ecrans_ne_se_disputent_pas_le_focus(qapp, bridge, shell, messages):
    """Un écran secondaire ne réclame jamais le focus : le principal le garde, sans boucle d'activations."""
    from PySide6.QtCore import QUrl
    from PySide6.QtQml import QQmlComponent, qmlEngine

    etat(bridge, True)
    second = None
    try:
        attendre(qapp, lambda: any(w.property('primary') for w in bridge.live_lock_windows()), 8)
        principal = next(w for w in bridge.live_lock_windows() if w.property('primary'))
        moteur = qmlEngine(principal) or bridge.engine
        composant = QQmlComponent(moteur, QUrl.fromLocalFile(str(FRONT / 'qml' / 'lock' / 'LockScreen.qml')))
        second = composant.createWithInitialProperties({'primary': False, 'screenIndex': 1, 'width': 400, 'height': 300})
        assert second is not None, composant.errorString()
        attendre(qapp, lambda: principal.isActive(), 8)
        bascules = []
        principal.activeChanged.connect(lambda: bascules.append(1))
        second.requestActivate()
        fin = time.monotonic() + 1.5
        while time.monotonic() < fin:
            pump(qapp)
            time.sleep(0.005)
        assert principal.isActive() and not second.isActive()
        assert len(bascules) <= 4, f'{len(bascules)} bascules de focus'
    finally:
        etat(bridge, False)
        if second is not None:
            bridge.unregisterLockWindow(second)
            second.close()
            second.deleteLater()
        pump(qapp)


def test_releves_au_repos_sans_animation(qapp, bridge, shell, messages):
    """Éveillé, un petit écart glisse ; au repos tout écart saute, sans animation."""
    def releve(cpu):
        bridge.update_state({'state': {'lock': {'locked': True},
                                       'performance': {'cpu': cpu, 'memPercent': 0.4, 'diskPercent': 0.5,
                                                       'samples': []}}})

    releve(40)
    try:
        attendre(qapp, lambda: bridge.live_lock_windows(), 8)
        fenetre = bridge.live_lock_windows()[0]
        activite = fenetre.property('activity')
        activite.setProperty('delayMs', DELAI_MS)
        bouger(fenetre)
        cpu = next(j for j in chercher(fenetre, 'LockGauge') if j.property('icon') == 'memory')
        attendre(qapp, lambda: cpu.property('level') == 0.4, 8)
        releve(42)
        assert cpu.property('level') != 0.42
        attendre(qapp, lambda: cpu.property('level') == 0.42)

        attendre(qapp, lambda: not activite.property('awake'), 8)
        for valeur in (43, 41, 44, 80):
            releve(valeur)
            assert cpu.property('level') == valeur / 100
    finally:
        etat(bridge, False)
        attendre(qapp, lambda: bridge.live_lock_windows() == [], 8)


def test_jauge_en_cours_de_mise_en_page(qapp, bridge, shell, messages):
    """Avant sa largeur définitive (nulle, négative ou de quelques pixels), la jauge garde des textes lisibles."""
    from PySide6.QtQml import QQmlComponent, qmlEngine
    etat(bridge, True)
    try:
        attendre(qapp, lambda: bridge.live_lock_windows(), 8)
        moteur = qmlEngine(chercher(bridge.live_lock_windows()[0], 'LockGauge')[0])
        composant = QQmlComponent(moteur, QUrl.fromLocalFile(str(FRONT / 'qml' / 'lock' / 'LockGauge.qml')))
        journal = []
        precedent = qInstallMessageHandler(lambda genre, contexte, texte: journal.append(texte))
        try:
            jauge = composant.create()
            assert jauge is not None, composant.errorString()
            for largeur, unite in ((0, 1), (-12, 1), (3, 1), (112, 1), (224, 2)):
                jauge.setWidth(largeur)
                assert jauge.property('unit') == unite
            assert not [m for m in journal if 'Point size <= 0' in m]
            jauge.deleteLater()
        finally:
            qInstallMessageHandler(precedent)
    finally:
        etat(bridge, False)
        attendre(qapp, lambda: bridge.live_lock_windows() == [], 8)
