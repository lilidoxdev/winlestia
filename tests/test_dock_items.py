"""DockItems.js : catalogue et calculs purs sur les listes barre/tiroir, exécutés dans un QJSEngine (sans fenêtre)."""
from pathlib import Path

import pytest

pytest.importorskip('PySide6.QtQml')
from PySide6.QtQml import QJSEngine  # noqa: E402

SOURCE = Path(__file__).resolve().parent.parent / 'src' / 'frontend' / 'qml' / 'DockItems.js'


@pytest.fixture(scope='module')
def js():
    import os

    from PySide6.QtWidgets import QApplication

    # Sans application Qt, créer un QJSEngine plante le processus quand ce fichier tourne seul. Même classe que
    # test_qml_runtime.py, sinon l'application créée ici empêcherait ses tests de créer la leur.
    os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
    app = QApplication.instance() or QApplication([])
    engine = QJSEngine()
    engine._app = app  # garde l'application vivante tant que le moteur l'est
    engine.evaluate(SOURCE.read_text(encoding='utf-8').replace('.pragma library', ''))
    return engine


def call(js, expr):
    value = js.evaluate(expr)
    assert not value.isError(), value.toString()
    return value.toVariant()


BAR = '["start","recycle","files","search","volume","network","settings","power","tray"]'
DRAWER = '["autoTile","wifi","bluetooth","micMute","keepAwake"]'


def test_defaults_match_contract(js):
    assert call(js, 'defaults()') == {
        'bar': ['start', 'recycle', 'files', 'search', 'volume', 'network', 'settings', 'power', 'tray'],
        'drawer': ['autoTile', 'wifi', 'bluetooth', 'micMute', 'keepAwake'],
    }


def test_missing_lists_fall_back_to_defaults(js):
    assert call(js, 'normalize(undefined, undefined)') == call(js, 'defaults()')


def test_normalize_cleans_lists(js):
    got = call(js, 'normalize(["wifi","wifi","nope","search"], ["search","power","wifi"])')
    # doublon retiré, id inconnu retiré, lanceur refusé dans le tiroir, `settings` toujours présent
    assert got == {'bar': ['wifi', 'search', 'settings', 'tray'], 'drawer': ['power']}


def test_placement(js):
    assert call(js, f'placement({BAR}, {DRAWER}, "volume")') == 'bar'
    assert call(js, f'placement({BAR}, {DRAWER}, "wifi")') == 'drawer'
    assert call(js, f'placement({BAR}, {DRAWER}, "nightLight")') == 'hidden'


def test_set_placement_moves_between_lists(js):
    got = call(js, f'setPlacement({BAR}, {DRAWER}, "volume", "drawer")')
    assert 'volume' not in got['bar'] and got['drawer'][-1] == 'volume'
    got = call(js, f'setPlacement({BAR}, {DRAWER}, "wifi", "hidden")')
    assert 'wifi' not in got['drawer'] and 'wifi' not in got['bar']
    got = call(js, f'setPlacement({BAR}, {DRAWER}, "nightLight", "bar")')
    assert got['bar'][-1] == 'nightLight'


def test_forbidden_placements_change_nothing(js):
    same = call(js, f'normalize({BAR}, {DRAWER})')
    assert call(js, f'setPlacement({BAR}, {DRAWER}, "settings", "hidden")') == same
    assert call(js, f'setPlacement({BAR}, {DRAWER}, "search", "drawer")') == same
    assert call(js, f'setPlacement({BAR}, {DRAWER}, "wifi", "nowhere")') == same


def test_move_swaps_with_neighbour(js):
    got = call(js, f'move({BAR}, {DRAWER}, "wifi", -1)')
    assert got['drawer'][:2] == ['wifi', 'autoTile']
    got = call(js, f'move({BAR}, {DRAWER}, "network", 1)')
    assert got['bar'][-4:] == ['settings', 'network', 'power', 'tray']


def test_move_skips_launchers_and_stops_at_edges(js):
    assert call(js, f'canMove({BAR}, {DRAWER}, "volume", -1)') is False
    assert call(js, f'canMove({BAR}, {DRAWER}, "tray", 1)') is False
    assert call(js, f'canMove({BAR}, {DRAWER}, "search", 1)') is False
    assert call(js, f'canMove({BAR}, {DRAWER}, "wifi", 1)') is True
    got = call(js, f'move(["start","volume","files","power","settings"], [], "power", -1)')
    assert got['bar'] == ['start', 'power', 'files', 'volume', 'settings', 'tray']


def test_rows_and_bar_tools(js):
    rows = call(js, f'rows({BAR}, {DRAWER})')
    assert len(rows) == 17 and rows[-2:] == ['nightLight', 'focus']
    assert call(js, f'barTools({BAR}, {DRAWER})') == ['volume', 'network', 'settings', 'power', 'tray']


def test_reorder_bar_moves_tools_only_and_tolerates_unknown(js):
    got = call(js, f'reorderBar({BAR}, {DRAWER}, "power", 0)')
    assert got['bar'] == ['start', 'recycle', 'files', 'search', 'power', 'volume', 'network', 'settings', 'tray']
    got = call(js, f'reorderBar({BAR}, {DRAWER}, "volume", 99)')
    assert got['bar'][-3:] == ['power', 'tray', 'volume']
    same = call(js, f'normalize({BAR}, {DRAWER})')
    assert call(js, f'reorderBar({BAR}, {DRAWER}, "nope", 1)') == same
    assert call(js, f'reorderBar({BAR}, {DRAWER}, "wifi", 1)') == same
    got = call(js, 'reorderBar(["start","running","power","volume","settings"], ["running"], "volume", 0)')
    assert got['bar'] == ['start', 'volume', 'power', 'settings', 'tray'] and got['drawer'] == []


def test_tray_is_a_bar_tool_at_the_default_end(js):
    assert call(js, 'defaults()')['bar'][-1] == 'tray'
    # ordre enregistré sans "tray" : ajouté en fin ; ids inconnus tolérés
    got = call(js, 'normalize(["start","volume","settings","power","nope"], ["wifi"])')
    assert got == {'bar': ['start', 'volume', 'settings', 'power', 'tray'], 'drawer': ['wifi']}


def test_tray_stays_in_bar_and_reorders(js):
    # jamais dans le tiroir ni masqué
    got = call(js, 'normalize(["start","settings"], ["tray","wifi"])')
    assert 'tray' in got['bar'] and 'tray' not in got['drawer']
    same = call(js, f'normalize({BAR}, {DRAWER})')
    assert call(js, f'setPlacement({BAR}, {DRAWER}, "tray", "drawer")') == same
    assert call(js, f'setPlacement({BAR}, {DRAWER}, "tray", "hidden")') == same
    got = call(js, f'reorderBar({BAR}, {DRAWER}, "tray", 0)')
    assert got['bar'] == ['start', 'recycle', 'files', 'search', 'tray', 'volume', 'network', 'settings', 'power']
    got = call(js, f'reorderBar({BAR}, {DRAWER}, "volume", 99)')
    assert got['bar'][-1] == 'volume'
    # un ordre où tray est déjà en tête est conservé
    got = call(js, 'normalize(["start","tray","volume","settings"], [])')
    assert got['bar'] == ['start', 'tray', 'volume', 'settings']


def test_drop_index_uses_real_widths(js):
    # pastille large (60) parmi des icônes de 20, espacement 4 : débuts 0, 24, 48(large), 112, 136
    w = '[20,20,60,20,20]'

    def idx(frm, d):
        return call(js, f'dropIndex({w}, 4, {frm}, {d})')

    # large vers la droite : centre à 78 ; milieux des autres 10, 34, 122, 146
    assert idx(2, 0) == 2
    assert idx(2, 43) == 2
    assert idx(2, 45) == 3  # centre 123 > 122
    assert idx(2, 69) == 4
    # large vers la gauche : passe devant l'icône 1 (milieu 34) dès que centre < 34
    assert idx(2, -43) == 2
    assert idx(2, -45) == 1
    assert idx(2, -69) == 0
    # petite icône (début 24, centre 34+d) à travers la large (milieu 78)
    assert idx(1, 0) == 1
    assert idx(1, 40) == 1  # centre 74 < 78
    assert idx(1, 50) == 2  # centre 84 > 78
    assert idx(1, 60) == 2
    assert idx(3, -30) == 3  # centre 92 > 78
    assert idx(3, -50) == 2  # centre 72 < 78
