# Python 3.12 / capture_theme.py / Couleurs et police du thème de l'interface, poussées une fois par le QML puis lues par les rendus.
from PySide6.QtGui import QColor

THEME = {'font': '', 'dark': '#101010', 'light': '#ffffff', 'shadow': '#000000'}


def set_theme(palette):
    """`palette` : dictionnaire du QML (font, onSurface, surface, shadow). Les clés absentes gardent leur valeur."""
    if palette.get('font'):
        THEME['font'] = str(palette['font'])
    if palette.get('shadow'):
        THEME['shadow'] = str(palette['shadow'])
    a, b = palette.get('onSurface'), palette.get('surface')
    if a and b:
        pair = sorted((str(a), str(b)), key=lambda c: QColor(c).lightnessF())
        THEME['dark'], THEME['light'] = pair


def shadow(alpha):
    color = QColor(THEME['shadow'])
    color.setAlpha(alpha)
    return color
