"""Teintes de l'interface, toutes derivees de la palette que Winlestia tire du fond d'ecran."""
import json
import os
from pathlib import Path

DATA = Path(os.environ.get('WINLESTIA_DATA_DIR') or Path(os.environ['LOCALAPPDATA']) / 'Panneaux')
FILES = ('palette-shell.json', 'preferences-glass.json', 'glass-shell.json')
FALLBACK = {'background': '#fff8f6', 'text': '#261916', 'primary': '#895143'}


def read_palette():
    """La palette que montrent les widgets de Winlestia : la teinte du verre tiree du fond d'ecran, sinon
    celle du fond en mode auto, sinon la palette choisie."""
    def load(name):
        try:
            return json.loads((DATA / name).read_text(encoding='utf-8-sig'))
        except (OSError, ValueError):
            return {}
    glass = load(FILES[2]).get('recipe') or {}
    tint, rim = glass.get('tint'), glass.get('rimColor')
    if all(isinstance(v, str) and len(v) == 7 and v[0] == '#' for v in (tint, rim)):
        if glass.get('light'):
            return {'background': mix(tint, '#ffffff', .85), 'text': mix(tint, '#000000', .8), 'primary': mix(tint, '#000000', .45)}
        return {'background': mix(tint, '#000000', .7), 'text': mix(rim, '#ffffff', .6), 'primary': rim}
    shell = load(FILES[0])
    palette = shell.get('palette') if shell.get('mode') == 'auto' else load(FILES[1]).get('CustomPalette')
    good = {k: v for k, v in (palette or {}).items() if k in FALLBACK and isinstance(v, str) and len(v) == 7 and v[0] == '#'}
    return {**FALLBACK, **good}


def mix(a, b, t):
    return '#' + ''.join(f'{round(int(a[i:i + 2], 16) * (1 - t) + int(b[i:i + 2], 16) * t):02x}' for i in (1, 3, 5))


def luminance(color):
    return sum(k * int(color[i:i + 2], 16) / 255 for k, i in ((.2126, 1), (.7152, 3), (.0722, 5)))


def theme(palette):
    bg, tx, p = palette['background'], palette['text'], palette['primary']
    return {'bg': bg, 'tx': tx, 'p': p, 'tx2': mix(tx, bg, .25), 'onp': bg if abs(luminance(bg) - luminance(p)) > .3 else tx,
            'sch': mix(bg, p, .18), 'track': mix(bg, p, .28)}


# Les bulles portent la couleur de leur robot, pas celle du fond d'ecran : (haut, bas), assez sombres pour un texte blanc.
BULLES = {'claude': ('#c4562f', '#a03f1f'), 'codex': ('#3568e8', '#2347bd'), 'opencode': ('#64687c', '#474a5c'),
          'antigravity': ('#16805a', '#0d6047'),
          'cursor': ('#565a68', '#3a3d49'), 'copilot': ('#8547d8', '#5a35b8'), 'grok': ('#4a5163', '#2c313e')}
