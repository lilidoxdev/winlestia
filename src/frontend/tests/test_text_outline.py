# Python 3.12 / test_text_outline.py / m3outlineText: quiet text role, at least 4.5:1 on every surface, never in place of borders.
import colorsys
import re
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from PIL import Image, ImageDraw
from PySide6.QtCore import QCoreApplication
from PySide6.QtQml import QJSEngine

import chromatic_palette as cp
from material_color_utilities import get_contrast_ratio
import custom_palette as custom

SURFACES = ('m3surface', 'm3surfaceContainer', 'm3surfaceContainerHigh', 'm3surfaceContainerHighest', 'm3secondaryContainer')
CUSTOM = [
    {},
    {'background': '#101518', 'text': '#e5ebef', 'primary': '#afd4f0', 'secondary': '#c3c8d0', 'tertiary': '#c7cea0'},
    {'background': '#ffffff', 'text': '#000000', 'primary': '#0055cc', 'secondary': '#006644', 'tertiary': '#663399'},
    {'background': '#000000', 'text': '#ffffff', 'primary': '#ff8800', 'secondary': '#44ccff', 'tertiary': '#cc66ff'},
    {'background': '#1e1e2e', 'text': '#cdd6f4', 'primary': '#89b4fa', 'secondary': '#f5c2e7', 'tertiary': '#a6e3a1'},
    {'background': '#fdf6e3', 'text': '#073642', 'primary': '#268bd2', 'secondary': '#2aa198', 'tertiary': '#859900'},
]
TEXT_TYPES = {'Text', 'StyledText', 'TextInput', 'TextEdit', 'TextField', 'StyledTextField', 'Label'}


def seeded_palettes():
    with tempfile.TemporaryDirectory() as folder:
        for i in range(12):
            rgb = tuple(int(v * 255) for v in colorsys.hsv_to_rgb(i / 12, 0.15 + 0.2 * (i % 5), 0.35 + 0.15 * (i % 5)))
            image = Image.new('RGB', (160, 90), rgb)
            ImageDraw.Draw(image).rectangle((0, 0, 60, 90), fill=rgb[::-1])
            path = Path(folder) / f'{i}.png'
            image.save(path)
            analysis = cp.analyze_images([str(path)])
            for dark in (True, False):
                yield f'seed{i} {"dark" if dark else "light"}', cp.build_scheme(analysis, dark)[0]


def worst(palette, role):
    return min(get_contrast_ratio(palette[role], palette[s]) for s in SURFACES if s in palette)


def scan_text_outline():
    found = []
    for path in sorted((ROOT / 'qml').rglob('*.qml')):
        clean = re.sub(
            r'"(?:\\.|[^"\\\n])*"|//[^\n]*|/\*.*?\*/',
            lambda m: re.sub(r'[^\n]', ' ', m[0]),
            path.read_text(encoding='utf-8'),
            flags=re.S,
        )
        for hit in re.finditer(r'\bm3outline\b', clean):
            depth, i, kind = 0, hit.start(), None
            while i > 0 and kind is None:
                i -= 1
                if clean[i] == '}':
                    depth += 1
                elif clean[i] == '{':
                    head = re.search(r'([A-Z]\w*)\s*$', clean[max(0, i - 80) : i])
                    if depth:
                        depth -= 1
                    elif head:
                        kind = head[1]
            props = re.findall(
                r'(?:^|[;{\n])\s*(?:(?:readonly\s+)?property\s+\w+\s+)?([a-z][\w.]*)\s*:', clean[: hit.start()]
            )
            prop = props[-1] if props else ''
            if prop.lower().endswith('hintcolor') or (kind in TEXT_TYPES and prop in ('color', 'placeholderTextColor')):
                name = path.relative_to(ROOT / 'qml').as_posix()
                found.append(f'{name}:{clean.count(chr(10), 0, hit.start()) + 1}')
    return found


class TextOutlineTest(unittest.TestCase):
    def check(self, name, p):
        self.assertIn('m3outlineText', p, name)
        self.assertGreaterEqual(worst(p, 'm3outlineText'), 4.5, name)
        # A hand-picked palette can leave onSurfaceVariant itself under 4.5: legibility then wins over the hierarchy.
        for s in SURFACES:
            if s in p and worst(p, 'm3onSurfaceVariant') >= 4.5:
                self.assertLessEqual(
                    get_contrast_ratio(p['m3outlineText'], p[s]),
                    get_contrast_ratio(p['m3onSurfaceVariant'], p[s]) + 0.01,
                    (name, s),
                )

    def test_generated_palettes(self):
        for name, palette in seeded_palettes():
            self.check(name, palette)

    def test_custom_palettes(self):
        for colors in CUSTOM:
            self.check(str(colors), custom.make_palette(colors)['palette'])

    def test_legacy_palettes_derive_in_qml(self):
        # A palette saved without the role gets it from PaletteBlend.js, with the same value as the Python generator.
        app = QCoreApplication.instance() or QCoreApplication([])
        engine = QJSEngine()
        engine.evaluate((ROOT / 'qml/qs/services/PaletteBlend.js').read_text(encoding='utf-8'))
        quiet = engine.globalObject().property('quiet')
        self.assertTrue(quiet.isCallable())
        palettes = list(seeded_palettes()) + [(str(c), custom.make_palette(c)['palette']) for c in CUSTOM]
        for name, p in palettes:
            legacy = {k: v for k, v in p.items() if k != 'm3outlineText'}
            got = quiet.call([engine.toScriptValue(legacy)]).toString()
            self.assertEqual(got.lower(), p.get('m3outlineText', '').lower(), name)
        self.assertTrue(quiet.call([engine.toScriptValue({})]).isUndefined())
        del app

    def test_outline_is_not_a_text_colour(self):
        self.assertEqual(list(scan_text_outline()), [])


if __name__ == '__main__':
    unittest.main()
