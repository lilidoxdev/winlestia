"""Défauts visuels des Winjets fournis : arc des anneaux de disque, centrage des jauges, libellés des tuiles, grille du mois."""
import importlib.util
from pathlib import Path

from PySide6.QtQuick import QQuickWindow

from test_winjets_qml import (  # noqa: F401 (fixtures)
    FRONT, QQmlComponent, QUrl, bridge, charger, journal, messages, moteur, pump, qapp, rendu)

OUTIL = Path(__file__).resolve().parents[1] / 'tools' / 'winjet_render.py'


def _blocs(obj, propriete):
    trouves = []

    def voir(o):
        if o.metaObject().indexOfProperty(propriete) >= 0:
            trouves.append(o)
        for enfant in o.childItems():
            voir(enfant)

    voir(obj)
    return trouves


def test_render_tool_disks_give_ring_arcs(qapp, bridge, moteur, monkeypatch):
    """Les disques simulés de l'outil de rendu ont les champs de disk_feed : l'anneau reçoit la bonne valeur."""
    from winjet_feeds import GB, disk_feed
    source = OUTIL.read_text('utf-8')
    debut = source.index('DISKS = [')
    espace = {}
    exec(source[debut:source.index('FORECAST = {')], espace)
    if isinstance(espace['DISKS'][0], dict):
        disques = espace['DISKS']
    else:
        tailles = {d + '\\': (t * GB, u * GB, (t - u) * GB) for d, _, t, u in espace['DISKS']}
        disques = disk_feed([(d, label) for d, label, _, _ in espace['DISKS']], tailles.__getitem__)
    monkeypatch.setattr(bridge.winjets.feeds, '_disk', disques)
    monkeypatch.setattr(bridge.winjets.feeds, '_poll_disk', lambda: None)
    bridge.winjets.feeds._bump()
    obj = rendu(moteur, bridge, 'i-winlestia.stockage', 536, 536)
    pump(qapp, 40)
    valeurs = sorted(round(b.property('ratio'), 2) for b in _blocs(obj, 'ringPx'))
    assert valeurs == [0.26, 0.43, 0.43, 0.8]
    obj.deleteLater()
    pump(qapp)


def test_bar_without_label_is_vertically_centred(qapp, bridge, moteur):
    comp = QQmlComponent(moteur, QUrl.fromLocalFile(str(FRONT / 'qml' / 'winjets' / 'blocks' / 'ProgressBlock.qml')))
    obj = comp.create()
    obj.setProperty('spec', {'type': 'progress', 'variant': 'bar', 'value': 0.5})
    obj.setProperty('width', 100.0)
    obj.setProperty('height', 41.0)
    pump(qapp, 20)
    colonne = next(c for c in obj.childItems() if c.metaObject().className().startswith('QQuickColumn'))
    piste = next(c for c in colonne.childItems() if c.metaObject().className().startswith('QQuickRectangle'))
    assert abs(colonne.y() + piste.y() + piste.height() / 2 - 41 / 2) <= 1
    obj.deleteLater()
    pump(qapp)


def test_month_grid_uses_whole_weeks_and_equal_columns(qapp, bridge, moteur):
    paquet = charger(FRONT.parent / 'winjets' / 'builtin' / 'winlestia.calendrier')
    obj = rendu(moteur, bridge, 'i-test.tout', 352, 352)
    obj.setProperty('inst', {**bridge.winjets.instance('i-test.tout'), 'layouts': paquet['definition']['layouts']})
    # Les Layouts ne se calculent que dans une fenêtre.
    fenetre = QQuickWindow()
    fenetre.resize(352, 352)
    obj.setParentItem(fenetre.contentItem())
    fenetre.show()
    pump(qapp, 200)
    bloc = next(b for b in _blocs(obj, 'monthOffset') if b.property('variant') == 'month' and b.width() > 0 and b.height() > 0)
    jours = _blocs(bloc, 'inMonth')
    assert len(jours) == -(-(bloc.property('offset') + bloc.property('days')) // 7) * 7
    assert max(j.width() for j in jours) - min(j.width() for j in jours) <= 1
    # La grille occupe la hauteur de la carte (marges et titre déduits).
    assert bloc.height() > 0.85 * (352 - 2 * 16)
    obj.deleteLater()
    pump(qapp)
    fenetre.close()


def test_month_grid_keeps_its_width_in_a_row(qapp, bridge, moteur):
    """Dans une ligne, à côté d'un texte long, le calendrier d'un Winjet tiers ne s'écrase pas."""
    source = '''
import QtQuick
import QtQuick.Layouts
import "."
RowLayout {
    width: 400; height: 300
    property real calendarWidth: cal.width
    BlockNode { id: cal; parentKind: "row"; spec: ({type: "calendar", variant: "month"}) }
    BlockNode { parentKind: "row"; spec: ({type: "text", text: "Un texte vraiment très long ".repeat(12)}) }
}'''
    comp = QQmlComponent(moteur)
    comp.setData(source.encode(), QUrl.fromLocalFile(str(FRONT / 'qml' / 'winjets' / 'Essai.qml')))
    obj = comp.create()
    assert obj is not None, comp.errorString()
    pump(qapp, 40)
    assert obj.property('calendarWidth') > 180
    obj.deleteLater()
    pump(qapp)
