"""Échelle d'interface proportionnelle à l'écran (règle fixe, non configurable).

Référence : 3440x1440 logique -> 1.0. La hauteur pilote la proportion (1440) ; la largeur utilise l'équivalent 16:9 de la référence
(2560) pour que l'ultra-large reste à 1.0 et que les écrans étroits ou 4:3 ne débordent jamais en largeur.

Surcharge de développement : variable d'environnement WINLESTIA_UI_SCREEN="LxH" (ex. 1366x768) ; elle remplace la taille mesurée
pour ce seul calcul (aperçu d'un petit écran sur le grand moniteur). Lue à chaque calcul d'écran, sans coût sinon.
"""
from __future__ import annotations
import os
import re

REF_WIDTH = 2560
REF_HEIGHT = 1440
MIN_SCALE = 0.5
MAX_SCALE = 2.0
ENV_OVERRIDE = 'WINLESTIA_UI_SCREEN'
_SIZE = re.compile(r'^\s*(\d{2,5})\s*[xX*,]\s*(\d{2,5})\s*$')


def parse_override(text):
    """'1366x768' -> (1366, 768) ; None si absent ou invalide."""
    match = _SIZE.match(text or '')
    if not match:
        return None
    width, height = int(match.group(1)), int(match.group(2))
    return (width, height) if width > 0 and height > 0 else None


def ui_scale(width, height):
    """Échelle = clamp(min(largeur/2560, hauteur/1440), 0.5, 2.0), arrondie à 3 décimales."""
    try:
        width, height = float(width), float(height)
    except (TypeError, ValueError):
        return 1.0
    if width <= 0 or height <= 0:
        return 1.0
    value = min(width / REF_WIDTH, height / REF_HEIGHT)
    return round(max(MIN_SCALE, min(MAX_SCALE, value)), 3)


def ui_scale_for_screen(width, height, environ=None):
    """Comme ui_scale, en appliquant la surcharge WINLESTIA_UI_SCREEN si elle est valide."""
    override = parse_override((environ if environ is not None else os.environ).get(ENV_OVERRIDE, ''))
    if override:
        width, height = override
    return ui_scale(width, height)
