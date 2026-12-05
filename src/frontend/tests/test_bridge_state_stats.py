"""taskbarStats (CPU / mémoire par app) a son propre signal : un changement seul ne doit pas émettre dockChanged."""
import re
from pathlib import Path

SRC = Path(__file__).resolve().parents[1]


def test_stats_hors_dock_et_hors_core():
    state = (SRC / 'bridge_state.py').read_text(encoding='utf-8')
    assert re.search(r"quiet = \([^)]*'taskbarStats'", state)
    dock = re.search(r"dock_changed = any\((.*?)\n\s*\)", state, re.S).group(1)
    assert 'taskbarStats' not in dock
    assert 'self.statsChanged.emit()' in state


def test_propriete_taskbar_stats_notifie_stats_changed():
    bridge = (SRC / 'bridge.py').read_text(encoding='utf-8')
    assert re.search(r"taskbarStats = Property\('QVariantMap'.*notify=statsChanged\)", bridge)
