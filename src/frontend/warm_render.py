"""Passe de rendu à blanc unique du shell (voir Main.qml, warmRunning) : WINLESTIA_NO_WARMRENDER=1 la désactive (lu une fois à l'import)."""
from __future__ import annotations
import os


def is_enabled(environ=None):
    """Vrai sauf si WINLESTIA_NO_WARMRENDER vaut « 1 ». Fonction pure."""
    env = os.environ if environ is None else environ
    return env.get('WINLESTIA_NO_WARMRENDER') != '1'


ENABLED = is_enabled()
