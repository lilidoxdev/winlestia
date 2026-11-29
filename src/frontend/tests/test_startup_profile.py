# Python 3.12 / Windows. Profilage de démarrage opt-in : format de la ligne et absence d'effet une fois désactivé.
import sys, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import startup_profile as sp


class StartupProfileTests(unittest.TestCase):
    def setUp(self):
        self._enabled = sp.ENABLED
        sp._marks.clear()
        sp._state.update(first=False, late=False, window=None, emit=None, t_py0=None)

    def tearDown(self):
        sp.ENABLED = self._enabled
        sp._marks.clear()
        sp._state.update(first=False, late=False, window=None, emit=None)

    def test_format_line(self):
        line = sp.format_line({'qapp': 120.4, 'imports_qt': 80.0, 'first_frame': 900.6}, 35.2)
        self.assertEqual(line, 'startup t_py0=35ms imports_qt=80ms qapp=120ms first_frame=901ms')
        self.assertEqual(sp.format_line({}, None, 'startup-late'), 'startup-late')

    def test_disabled_is_noop(self):
        sp.ENABLED = False

        class Window:
            def __getattr__(self, name):
                raise AssertionError('aucune connexion attendue : ' + name)

        sp.mark('qapp')
        sp.hook_window(Window())
        self.assertEqual(sp._marks, {})
        self.assertIsNone(sp._state['window'])

    def test_enabled_records_first_mark_only_and_emits_late(self):
        sp.ENABLED = True
        lines = []
        sp._state['emit'] = lines.append
        sp.mark('qapp')
        first = sp._marks['qapp']
        sp.mark('qapp')
        self.assertEqual(sp._marks['qapp'], first)
        sp._state['first'] = True
        sp.mark('palette')
        self.assertEqual(len(lines), 1)
        self.assertTrue(lines[0].startswith('startup-late '))
        sp.mark('palette')
        self.assertEqual(len(lines), 1)


if __name__ == '__main__':
    unittest.main()
