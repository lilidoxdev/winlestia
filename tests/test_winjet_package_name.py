"""Nom de paquet Winjet : traduit pour les paquets intégrés, intact pour ceux de l'utilisateur."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / 'src' / 'frontend'))

import bridge_winjets  # noqa: E402


def test_only_builtin_package_names_are_translated(monkeypatch):
    monkeypatch.setattr(bridge_winjets, '_translated', lambda text: 'Phone' if text == 'Téléphone' else text)
    assert bridge_winjets.package_label('winlestia.telephone', 'Téléphone') == 'Phone'
    assert bridge_winjets.package_label('com.exemple.telephone', 'Téléphone') == 'Téléphone'
