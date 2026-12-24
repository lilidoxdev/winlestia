"""Au repos : le curseur d'une fenêtre cachée ne clignote pas ; les icônes de notification ne sont recréées que si leurs clés changent."""
import os
import sys
import tempfile
import time
from pathlib import Path

import pytest

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
os.environ.setdefault('WINLESTIA_DATA_DIR', tempfile.mkdtemp(prefix='wl-repos-'))
pytest.importorskip('PySide6.QtQml')

ROOT = Path(__file__).resolve().parent.parent
FRONT = ROOT / 'src' / 'frontend'
sys.path.insert(0, str(FRONT))
sys.path.insert(0, str(Path(__file__).resolve().parent))

from PySide6.QtCore import QUrl  # noqa: E402
from PySide6.QtQml import QQmlComponent  # noqa: E402

from test_idle_gauges import attendre, chercher  # noqa: E402
from test_qml_runtime import bridge, messages, pump, qapp, shell  # noqa: E402,F401

CHAMP = b'''
import QtQuick
import QtQuick.Window
import qs.components.controls

Window {
    width: 200
    height: 60
    StyledTextField {
        objectName: "champ"
        width: 180
        focus: true
    }
}
'''


def observer(app, lire, duree=1.3):
    vus, fin = [], time.monotonic() + duree
    while time.monotonic() < fin:
        pump(app, 1)
        vus.append(lire())
        time.sleep(0.01)
    return vus


def test_curseur_fenetre_cachee(qapp, bridge, shell):
    comp = QQmlComponent(bridge.engine, None)
    comp.setData(CHAMP, QUrl.fromLocalFile(str(FRONT / 'qml' / 'essai.qml')))
    fenetre = comp.create()
    assert fenetre is not None, [e.toString() for e in comp.errors()]
    try:
        fenetre.show()
        fenetre.requestActivate()
        champ = chercher(fenetre, 'StyledTextField')[0]
        champ.forceActiveFocus()
        attendre(qapp, lambda: champ.property('activeFocus'))
        curseur = next(r for r in chercher(champ, 'StyledRect') if r.property('disableBlink') is not None)
        opacite = lambda: curseur.property('opacity')  # noqa: E731
        assert {0, 1} <= set(observer(qapp, opacite))

        def actifs():
            types = ('QQmlTimer', 'QQuickNumberAnimation')
            return [o for t in types for o in chercher(champ, t) if o.property('running')]

        fenetre.hide()
        observer(qapp, opacite, 0.5)
        champ.setProperty('text', 'abc')  # déplacement du curseur fenêtre cachée
        champ.setProperty('cursorPosition', 1)
        observer(qapp, opacite, 0.5)
        vus = observer(qapp, lambda: (opacite(), len(actifs())))
        assert set(vus) == {(0, 0)}

        fenetre.show()
        fenetre.requestActivate()
        attendre(qapp, lambda: champ.property('activeFocus'))
        attendre(qapp, lambda: opacite() == 1, 0.45)
        assert {0, 1} <= set(observer(qapp, opacite))
    finally:
        fenetre.close()
        fenetre.deleteLater()
        pump(qapp)


def icone(cle, tip):
    return {'key': cle, 'tip': tip, 'name': cle, 'icon': '', 'canKill': False}


def test_icones_de_notification_stables(qapp, bridge, shell):
    courant = {}

    def etat(**valeurs):
        courant.update(valeurs)  # chaque message remplace l'état entier
        bridge.update_state({'state': dict(courant)})
        pump(qapp)

    etat(trayIcons=[icone('a', 'un'), icone('b', 'deux')])
    comp = QQmlComponent(bridge.engine, QUrl.fromLocalFile(str(FRONT / 'qml' / 'DockTray.qml')))
    tray = comp.create()
    assert tray is not None, [e.toString() for e in comp.errors()]
    try:
        def delegues():
            return {d.property('trayKey'): d for d in chercher(tray, 'DockTrayIcon')}

        attendre(qapp, lambda: set(delegues()) == {'a', 'b'})
        for d in delegues().values():
            d.setObjectName('marque')

        etat(runningApps=[{'id': 'x', 'title': 'nouveau titre'}])
        etat(trayIcons=[icone('a', 'modifié'), icone('b', 'deux')])
        attendre(qapp, lambda: delegues()['a'].property('tip') == 'modifié')
        assert all(d.objectName() == 'marque' for d in delegues().values())

        etat(trayIcons=[icone('b', 'deux'), icone('a', 'modifié'), icone('c', 'trois')])
        attendre(qapp, lambda: set(delegues()) == {'a', 'b', 'c'})
        assert delegues()['c'].property('tip') == 'trois'
        etat(trayIcons=[icone('c', 'trois')])
        attendre(qapp, lambda: set(delegues()) == {'c'})

        etat(trayIcons=[icone('d', 'premier'), icone('d', 'second')])
        attendre(qapp, lambda: sorted(d.property('tip') for d in chercher(tray, 'DockTrayIcon')) == ['premier', 'second'])
    finally:
        tray.deleteLater()
        etat(trayIcons=[], runningApps=[])
