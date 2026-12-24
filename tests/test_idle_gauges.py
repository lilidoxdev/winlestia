"""Jauges au repos : rien ne s'anime hors écran ni pour un petit écart ; un grand écart visible s'anime jusqu'à la valeur exacte."""
import os
import sys
import tempfile
import time
from pathlib import Path

import pytest

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
os.environ.setdefault('WINLESTIA_DATA_DIR', tempfile.mkdtemp(prefix='wl-jauges-'))
pytest.importorskip('PySide6.QtQml')

ROOT = Path(__file__).resolve().parent.parent
FRONT = ROOT / 'src' / 'frontend'
sys.path.insert(0, str(FRONT))
sys.path.insert(0, str(Path(__file__).resolve().parent))

from PySide6.QtCore import QObject, QUrl  # noqa: E402
from PySide6.QtQml import QQmlComponent  # noqa: E402
from PySide6.QtQuick import QQuickItem  # noqa: E402

from test_qml_runtime import bridge, messages, open_mode, pump, qapp, shell  # noqa: E402,F401


def attendre(app, condition, delai=3.0):
    fin = time.monotonic() + delai
    while not condition() and time.monotonic() < fin:
        pump(app)
        time.sleep(0.005)
    assert condition()


def chercher(objet, prefixe):
    """Enfants QObject et visuels dont le type QML commence par `prefixe`."""
    vus, pile, trouves = set(), [objet], []
    while pile:
        o = pile.pop()
        if o in vus:
            continue
        vus.add(o)
        if o.metaObject().className().split('_QML')[0] == prefixe:
            trouves.append(o)
        pile.extend(o.children())
        if isinstance(o, QQuickItem):
            pile.extend(o.childItems())
        contenu = o.property('contentItem')
        if isinstance(contenu, QObject):
            pile.append(contenu)
    return trouves


def mesures(bridge, cpu):
    bridge.update_state({'state': {'performance': {'cpu': cpu, 'memPercent': 0.4, 'diskPercent': 0.5, 'samples': []}}})


@pytest.fixture
def jauge(qapp, bridge, shell):
    engine = bridge.engine
    comp = QQmlComponent(engine, QUrl.fromLocalFile(str(FRONT / 'qml' / 'winjets' / 'blocks' / 'ProgressBlock.qml')))
    obj = comp.create()
    assert obj is not None, [e.toString() for e in comp.errors()]
    obj.comp = comp
    obj.setProperty('spec', {'value': 0.2})
    attendre(qapp, lambda: obj.property('shown') == 0.2)
    yield obj
    obj.deleteLater()


def test_progress_petit_ecart_saute_grand_ecart_anime(qapp, jauge):
    jauge.setProperty('spec', {'value': 0.22})
    assert jauge.property('shown') == 0.22
    jauge.setProperty('spec', {'value': 0.8})
    assert jauge.property('shown') != 0.8
    attendre(qapp, lambda: jauge.property('shown') == 0.8)


def test_progress_masquee_saute(qapp, jauge):
    jauge.setProperty('visible', False)
    jauge.setProperty('spec', {'value': 0.9})
    assert jauge.property('shown') == 0.9


def test_tableau_de_bord_masque_puis_ouvert(qapp, bridge, shell):
    racine = shell[0]
    ancienne = bridge._window
    bridge._window = racine
    bridge.windowChanged.emit()
    try:
        open_mode(racine, 'dashboard')
        racine.setProperty('dashboardTab', 0)
        attendre(qapp, lambda: any(chercher(racine, 'Resources')))
        open_mode(racine, 'close')
        attendre(qapp, lambda: not racine.isVisible())
        barre = chercher(chercher(racine, 'Resources')[0], 'Resource')
        assert barre
        mesures(bridge, 70)
        assert [round(b.property('value'), 2) for b in barre].count(0.7) == 1  # appliquée sans animation
        open_mode(racine, 'dashboard')
        attendre(qapp, racine.isVisible)
        assert [round(b.property('value'), 2) for b in barre].count(0.7) == 1
        mesures(bridge, 72)
        assert [round(b.property('value'), 2) for b in barre].count(0.72) == 1
        mesures(bridge, 20)
        assert not any(b.property('value') == 0.2 for b in barre)
        attendre(qapp, lambda: any(b.property('value') == 0.2 for b in barre))
    finally:
        open_mode(racine, 'close')
        bridge._window = ancienne
        bridge.windowChanged.emit()
        pump(qapp)
