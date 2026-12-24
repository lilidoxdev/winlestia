"""Winjets hors écran : un relevé processeur ne réévalue rien dans une carte qui n'affiche que les disques."""
from PySide6.QtCore import QObject, SIGNAL

from test_winjets_qml import bridge, messages, moteur, pump, qapp, rendu  # noqa: F401  (fixtures partagées)

import winjet_feeds  # après test_winjets_qml, qui ajoute src/frontend au chemin


def arbre(item):
    yield item
    for enfant in item.childItems():
        yield from arbre(enfant)


def textes(obj):
    return [t for t in (i.property('text') for i in arbre(obj)) if isinstance(t, str)]


def test_cpu_sample_leaves_disk_card_alone(qapp, bridge, moteur, monkeypatch):
    libre = [100.0]
    monkeypatch.setattr(winjet_feeds, 'disk_feed', lambda: [{
        'drive': 'C:', 'label': '', 'usedGb': 500 - libre[0], 'totalGb': 500.0, 'freeGb': libre[0],
        'percent': 80, 'ratio': 0.8}])
    monkeypatch.setitem(bridge._state, 'performance', {'cpu': 3, 'memPercent': 0.4})
    obj = rendu(moteur, bridge, 'i-winlestia.stockage', 352, 352)
    try:
        pump(qapp, 30)
        assert '100 Go libres' in textes(obj)
        avant = list(arbre(obj))
        notifies = []
        for item in avant:
            if item.metaObject().indexOfSignal('ctxChanged()') >= 0:
                QObject.connect(item, SIGNAL('ctxChanged()'), lambda: notifies.append(1))
        for cpu in (20, 40, 60):
            bridge.update_state({'state': {'performance': {'cpu': cpu, 'memPercent': 0.5}}})
            pump(qapp)
        assert not notifies
        assert list(arbre(obj)) == avant

        libre[0] = 42.0
        bridge.winjets.feeds._poll_disk()
        pump(qapp, 30)
        assert '42 Go libres' in textes(obj)
        assert notifies
    finally:
        obj.deleteLater()
        pump(qapp)
