# Python 3.12 / test_palette_keys.py / Every Colours.palette.* used in QML must be declared in Colours.qml.
import re
import unittest
from pathlib import Path

QML = Path(__file__).resolve().parents[1] / 'qml'


class PaletteKeys(unittest.TestCase):
    def test_every_used_colour_is_declared(self):
        source = (QML / 'qs/services/Colours.qml').read_text(encoding='utf-8')
        declared = set(re.findall(r'property\s+\w+\s+(m3\w+)', source))
        self.assertIn('m3onError', declared)
        missing = {
            f'{path.relative_to(QML)}: {key}'
            for path in QML.rglob('*.qml')
            for key in re.findall(r'\bColours\.palette\.(m3\w+)', path.read_text(encoding='utf-8'))
            if key not in declared
        }
        self.assertEqual(missing, set())


if __name__ == '__main__':
    unittest.main()
