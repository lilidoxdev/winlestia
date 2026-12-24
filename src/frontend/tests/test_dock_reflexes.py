"""Réflexes Windows du dock et du lanceur, fermetures qui rendent le premier plan, cibles jamais lancées."""
import json
import os
import subprocess
import sys
from pathlib import Path
from unittest import mock

import pytest

here = Path(__file__).resolve().parent
sys.path.insert(0, str(here.parent))

import bridge_palette  # noqa: E402
import run_targets  # noqa: E402

EXPECTED = (
    'letterWhenNoIcon', 'click', 'shiftClick', 'ctrlShiftClick', 'longPressNoClick_a', 'longPressNoClick_b',
    'arrowsReachButtons', 'enterActivates', 'menuKey', 'clockOpens', 'clockCloses', 'launcherAdmin', 'launcherRow',
    'launcherMenu',
)


def test_dock_and_launcher_reflexes():
    pytest.importorskip('PySide6')
    env = {**os.environ, 'QT_QPA_PLATFORM': 'offscreen', 'QT_QUICK_BACKEND': 'software', 'PYTHONIOENCODING': 'utf-8'}
    result = subprocess.run(
        [sys.executable, str(here / 'dock_reflexes_probe.py')], capture_output=True, timeout=90, env=env
    )
    lines = [x for x in result.stdout.decode('utf-8', 'replace').splitlines() if x.startswith('REPORT ')]
    assert lines, result.stderr[-800:]
    report = json.loads(lines[-1][7:])
    failed = [k for k in EXPECTED if not report.get(k)]
    assert not failed and not report.get('error') and not report.get('qmlErrors'), (failed, report)


@pytest.mark.parametrize('target', [
    r'C:\Windows\System32\logoff.exe', r'C:\Windows\System32\tsdiscon.exe', r'C:\Windows\System32\shutdown.exe',
    r'"C:\Windows\System32\shutdown.exe" /s /t 0', r'c:/windows/system32/LOGOFF.EXE', 'shutdown', 'shutdown.exe',
    'shutdown /s /t 0', 'logoff.exe', r'\\serveur\partage\shutdown.exe',
])
def test_session_programs_are_never_offered(target):
    with mock.patch.object(run_targets, 'probe', lambda path: 'file'):
        row = run_targets.detect(target)
    assert row is None, row


class Palette(bridge_palette.PaletteMixin):
    def __init__(self):
        self.calls = []
        self.query = ''

    def closePanel(self):
        self.calls.append('close')

    def dismissPanel(self):
        self.calls.append('dismiss')

    def action(self, name, args):
        self.calls.append(name)


@pytest.mark.parametrize('kind,key,closing', [
    ('app', 'x', 'close'), ('web', 'x', 'close'), ('command', 'taskmgr', 'close'),
    ('command', 'audio', 'dismiss'), ('command', 'capture', 'dismiss'), ('inconnu', 'x', 'dismiss'),
])
def test_only_a_real_launch_forgets_the_previous_window(kind, key, closing):
    fake = Palette()
    fake.executeResult({'kind': kind, 'id': key})
    assert fake.calls == [closing, 'paletteRun']


@pytest.mark.parametrize('name', [
    'AudioPane', 'CapturePane', 'ClipboardPane', 'PalettePane', 'ShellPreferences', 'ToolsPane', 'WorkspaceHeader',
])
def test_close_crosses_give_the_window_back(name):
    source = (here.parent / 'qml' / f'{name}.qml').read_text(encoding='utf-8')
    assert 'Bridge.dismissPanel()' in source and 'Bridge.closePanel()' not in source
