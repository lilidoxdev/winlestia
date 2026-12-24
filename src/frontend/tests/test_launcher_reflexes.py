# Python 3.12 / Windows. Fautes de frappe, chemins, adresses et commandes du lanceur. Rien n'est ouvert ni exécuté.
import os, sys, tempfile, unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import run_targets
from search import palette_search, settings_uri_known

APPS = [
    {'id': str(i), 'name': n, 'category': 'x', 'board': 'apps'}
    for i, n in enumerate(
        ['Google Chrome', 'Discord', 'Notepad', 'Bloc-notes', 'Éditeur de Code', 'Visual Studio Code', 'Firefox',
         'Paint', 'Steam', 'Paint.NET']
    )
]


def search(query, apps=APPS):
    return palette_search(query, {'apps': apps}, 'fr')


def apps_of(query, apps=APPS):
    return [r['name'] for r in search(query, apps) if r['kind'] == 'app']


class TypoTests(unittest.TestCase):
    def test_typos_find_the_application(self):
        for query, wanted in [
            ('chorme', 'Google Chrome'), ('crhome', 'Google Chrome'), ('discrod', 'Discord'), ('notpad', 'Notepad'),
            ('firfox', 'Firefox'), ('editeru', 'Éditeur de Code'), ('visaul studio', 'Visual Studio Code'),
        ]:
            self.assertEqual(apps_of(query)[:1], [wanted], query)

    def test_typo_on_the_start_of_a_word_while_typing(self):
        self.assertEqual(apps_of('chor')[:1], ['Google Chrome'])
        self.assertEqual(apps_of('disocr')[:1], ['Discord'])

    def test_no_tolerance_under_four_characters(self):
        self.assertEqual(apps_of('dsi'), [])
        self.assertEqual(apps_of('pia'), [])

    def test_good_results_hide_approximate_ones(self):
        apps = [{'id': 'a', 'name': 'Steam'}, {'id': 'b', 'name': 'Steak'}]
        self.assertEqual(apps_of('steam', apps), ['Steam'])
        self.assertEqual(apps_of('steak', apps), ['Steak'])

    def test_no_approximation_when_a_builtin_result_exists(self):
        self.assertEqual(apps_of('volume', [{'id': 'a', 'name': 'Volupe'}]), [])

    def test_unrelated_query_stays_a_web_search(self):
        self.assertEqual([r['kind'] for r in search('unknownxyz')], ['web'])

    def test_web_search_remains_after_approximations(self):
        self.assertEqual([r['kind'] for r in search('discrod')], ['app', 'web'])


class FakeSystem(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        (self.root / 'bin').mkdir()
        (self.root / 'dossier avec espace').mkdir()
        (self.root / 'note.txt').write_text('x')
        for name in ('cmd.exe', 'regedit.exe', 'services.msc', 'taskmgr.exe', 'code.cmd', 'logoff.exe', 'calc.exe'):
            (self.root / 'bin' / name).write_text('')
        self.types = {}
        patches = [
            mock.patch.dict(os.environ, {'PATH': str(self.root / 'bin'), 'ZZROOT': str(self.root)}),
            mock.patch.object(run_targets, 'system_dirs', lambda: []),
            mock.patch.object(run_targets, 'app_path', lambda name: None),
            mock.patch.object(run_targets, 'shell_names', lambda: frozenset({'startup', 'appsfolder'})),
            mock.patch.object(run_targets, 'drive_type', lambda letter: self.types.get(letter.upper(), 3)),
            mock.patch.object(os, 'startfile', side_effect=AssertionError('startfile'), create=True),
        ]
        for p in patches:
            p.start()
            self.addCleanup(p.stop)

    def first(self, query):
        return search(query)[0]

    def targets(self, query):
        return [r for r in search(query) if r['kind'] == 'setting' and r['id'] != 'x']


class PathTests(FakeSystem):
    def test_existing_folder_file_and_variables(self):
        for query, wanted in [
            (str(self.root), self.root), ('%zzroot%', self.root), ('%ZZROOT%\\note.txt', self.root / 'note.txt'),
            ('"%s"' % (self.root / 'dossier avec espace'), self.root / 'dossier avec espace'),
        ]:
            result = self.first(query)
            self.assertEqual((result['kind'], result['id']), ('setting', str(wanted)), query)
            self.assertTrue(result['name'].startswith('Ouvrir '))
            self.assertTrue(settings_uri_known(result['id']))

    def test_home(self):
        with mock.patch.dict(os.environ, {'USERPROFILE': str(self.root)}):
            self.assertEqual(self.first('~')['id'], str(self.root))

    def test_missing_path_or_variable_is_not_offered(self):
        for query in (str(self.root / 'absent'), '%nexistepas%', '%zzroot%\\absent', 'Q:\\x'):
            self.types['Q'] = 1
            self.assertEqual(self.targets(query), [], query)

    def test_network_and_slow_drives_are_never_probed(self):
        self.types.update(Z=4, E=2)
        boom = AssertionError('accès disque pendant la frappe')
        with mock.patch.object(os, 'lstat', side_effect=boom), mock.patch.object(os, 'stat', side_effect=boom):
            for query in ('\\\\serveur\\partage', '\\\\serveur\\partage\\a b', 'Z:\\docs', 'E:\\'):
                result = run_targets.detect(query)
                self.assertEqual(result['id'], query)
                self.assertIn('non vérifié', result['comment'], query)

    def test_network_entries_in_path_are_skipped(self):
        seen = []
        real = os.stat
        with mock.patch.dict(os.environ, {'PATH': '\\\\srv\\bin;Z:\\bin;relatif'}), \
                mock.patch.object(os, 'stat', side_effect=lambda p, **k: seen.append(p) or real(p, **k)):
            self.types['Z'] = 4
            self.assertIsNone(run_targets.detect('regedit'))
        self.assertEqual(seen, [])

    def test_device_paths_are_ignored(self):
        self.assertIsNone(run_targets.detect('\\\\.\\PhysicalDrive0'))
        self.assertIsNone(run_targets.detect('\\\\?\\C:\\'))

    def test_executable_file_is_run_not_opened(self):
        self.assertTrue(self.first(str(self.root / 'bin' / 'cmd.exe'))['name'].startswith('Exécuter '))


class AddressTests(FakeSystem):
    def test_urls_and_domains(self):
        for query, target in [
            ('https://exemple.fr/a?b=1&c=%41', 'https://exemple.fr/a?b=1&c=%41'), ('exemple.fr', 'https://exemple.fr'),
            ('www.exemple.org/page', 'https://www.exemple.org/page'), ('shell:startup', 'shell:startup'),
        ]:
            result = self.first(query)
            self.assertEqual((result['kind'], result['id']), ('setting', target), query)
            self.assertTrue(result['name'].startswith('Ouvrir '))

    def test_not_addresses(self):
        for query in ('notes.txt', 'script.py', 'shell:inconnu', 'file://srv/x', 'javascript:alert(1)', 'bonjour. fr',
                      'https://', 'ms-settings:display&x'):
            self.assertEqual(self.targets(query), [], query)

    def test_application_named_like_a_domain_stays_first(self):
        results = search('paint.net')
        self.assertEqual(results[0]['name'], 'Paint.NET')
        self.assertIn('https://paint.net', [r['id'] for r in results])


class CommandTests(FakeSystem):
    def test_commands(self):
        for query, file in [('cmd', 'cmd.exe'), ('regedit', 'regedit.exe'), ('services.msc', 'services.msc'),
                            ('TaskMgr', 'taskmgr.exe')]:
            result = self.first(query)
            self.assertEqual(result['kind'], 'setting', query)
            self.assertEqual(result['id'].lower(), str(self.root / 'bin' / file).lower())
            self.assertTrue(result['name'].startswith('Exécuter '))

    def test_settings_uri(self):
        result = self.first('ms-settings:display')
        self.assertEqual(result['id'], 'ms-settings:display')
        self.assertTrue(result['name'].startswith('Exécuter '))

    def test_unresolved_word_is_not_a_command(self):
        self.assertEqual(self.targets('nimportequoi /k x'), [])

    def test_arguments_wait_for_the_bridge(self):
        # Le pont n'envoie pas encore d'arguments : aucune ligne qui les perdrait en silence.
        self.assertEqual(self.targets('cmd /k ipconfig'), [])
        with mock.patch.object(run_targets, 'RUN_WITH_ARGUMENTS', True):
            result = run_targets.detect('cmd /k ipconfig & calc')
        self.assertEqual(result['kind'], 'run')
        self.assertEqual(result['arguments'], '/k ipconfig & calc')
        self.assertEqual(result['id'].lower(), str(self.root / 'bin' / 'cmd.exe').lower())

    def test_app_and_builtin_results_stay_before_the_command(self):
        self.assertEqual(self.first('code')['kind'], 'app')
        self.assertEqual(self.first('calc')['id'], 'calculator')
        self.assertEqual(len(self.targets('code')), 1)

    def test_immediate_session_tools_are_not_offered(self):
        self.assertEqual(self.targets('logoff'), [])

    def test_only_the_offered_target_is_accepted(self):
        offered = self.first('cmd')['id']
        self.assertTrue(settings_uri_known(offered))
        search('autre chose')
        self.assertFalse(settings_uri_known(offered))


if __name__ == '__main__':
    unittest.main()
