"""Échelle d'interface proportionnelle à l'écran (règle automatique + multiplicateur utilisateur).

Référence : 2560x1440 logique -> 1.0 (l'ultra-large 3440x1440 reste à 1.0). r = min(largeur/2560, hauteur/1440) :
r >= 1 -> s = r (écran plus grand : l'interface grandit proportionnellement) ; r < 1 -> s = sqrt(r) (écran plus petit : réduction
atténuée, sinon le texte devient minuscule). Bornes 0.6..2.0, arrondi à 3 décimales. Les pixels logiques sont déjà divisés par le
réglage DPI de Windows : avec la racine carrée, augmenter ce réglage agrandit réellement l'interface (s * dpr ne diminue jamais),
alors que l'ancienne règle linéaire annulait exactement le DPI.

Le réglage « Taille de l'interface » (80..150 %, 100 = automatique) multiplie cette échelle ; résultat borné à 0.5..2.5.

Surcharge de développement : variable d'environnement WINLESTIA_UI_SCREEN="LxH" (ex. 1366x768) ; elle remplace la taille mesurée
pour ce seul calcul (aperçu d'un petit écran sur le grand moniteur). Lue à chaque calcul d'écran, sans coût sinon.
"""
from __future__ import annotations
import os
import math
import re

REF_WIDTH = 2560
REF_HEIGHT = 1440
MIN_SCALE = 0.6
MAX_SCALE = 2.0
FINAL_MIN = 0.5
FINAL_MAX = 2.5
MULT_MIN = 80
MULT_MAX = 150
MULT_DEFAULT = 100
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
    """r = min(largeur/2560, hauteur/1440) ; s = r si r >= 1, sqrt(r) sinon ; bornée à 0.6..2.0, arrondie à 3 décimales."""
    try:
        width, height = float(width), float(height)
    except (TypeError, ValueError):
        return 1.0
    if width <= 0 or height <= 0:
        return 1.0
    ratio = min(width / REF_WIDTH, height / REF_HEIGHT)
    value = ratio if ratio >= 1 else math.sqrt(ratio)
    return round(max(MIN_SCALE, min(MAX_SCALE, value)), 3)


def ui_scale_for_screen(width, height, environ=None):
    """Comme ui_scale, en appliquant la surcharge WINLESTIA_UI_SCREEN si elle est valide."""
    override = parse_override((environ if environ is not None else os.environ).get(ENV_OVERRIDE, ''))
    if override:
        width, height = override
    return ui_scale(width, height)


def clamp_multiplier(percent):
    """Réglage utilisateur en % -> entier borné à 80..150 (100 si illisible)."""
    try:
        value = float(percent)
    except (TypeError, ValueError):
        return MULT_DEFAULT
    if value != value:
        return MULT_DEFAULT
    return int(max(MULT_MIN, min(MULT_MAX, round(value))))


def final_scale(auto, percent):
    """clamp(auto * multiplicateur/100, 0.5, 2.5), arrondi à 3 décimales."""
    value = float(auto) * clamp_multiplier(percent) / 100
    return round(max(FINAL_MIN, min(FINAL_MAX, value)), 3)
