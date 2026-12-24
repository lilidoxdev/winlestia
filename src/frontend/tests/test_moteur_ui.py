"""Barre « Afficher le bureau », raccourcis vers les Paramètres, avis panneau fermé et avancement de la dictée."""
import json
import os
import subprocess
import sys
from pathlib import Path

import pytest

here = Path(__file__).resolve().parent


def test_moteur_ui():
    pytest.importorskip('PySide6')
    env = {**os.environ, 'QT_QPA_PLATFORM': 'offscreen', 'QT_QUICK_BACKEND': 'software', 'PYTHONIOENCODING': 'utf-8'}
    result = subprocess.run([sys.executable, str(here / 'moteur_ui_probe.py')], capture_output=True, timeout=90, env=env)
    lines = [x for x in result.stdout.decode('utf-8', 'replace').splitlines() if x.startswith('REPORT ')]
    assert lines, result.stderr[-800:]
    report = json.loads(lines[-1][7:])
    expected = ('desktopClick', 'desktopKey', 'shortcutMarked', 'noticeShownClosed', 'noticeFilled', 'downloadShown',
                'fullscreenHides', 'cutNoticeBack', 'fullscreenSilent', 'heldShownAfter', 'oldDropped', 'gameSilent')
    failed = [k for k in expected if not report.get(k)]
    gaps = report.get('osdGaps') or []
    assert report.get('railBadges') and len(gaps) == 2 and all(8 <= g <= 12 for g in gaps), (gaps, report)
    assert not failed and not report.get('error') and not report.get('qmlErrors'), (failed, report)
