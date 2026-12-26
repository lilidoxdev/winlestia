# Tableau de bord hors écran : la cellule commune redescend (échelle ou titre), l'onglet Média ne dépend pas des textes,
# et le panneau tient dans chaque écran. L'écran est simulé ; rien n'est affiché ni envoyé au moteur.
import time
from types import SimpleNamespace

import pytest
from PySide6.QtCore import QRect

from test_qml_runtime import bridge, fautes, messages, open_mode, pump, qapp, shell  # noqa: F401

LONG = '(11)Overfast (@playoverfast) | TikTok - ' + 'Make Your Day, des vidéos courtes à découvrir ' * 4
ECRANS = ((1280, 720), (1366, 768), (1536, 864), (1600, 900), (1920, 1080), (2560, 1440), (3440, 1440))


def settle(qapp, seconds=1.2):
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        pump(qapp, 3)
        time.sleep(.02)


def walk(node):
    yield node
    for child in node.childItems():
        yield from walk(child)


@pytest.fixture
def dash(qapp, bridge, shell):
    root, journal = shell
    start = len(journal)
    screen, player, media = bridge._screen, bridge._player.data, bridge._state.get('media')

    def on_screen(width, height, top=0, bottom=0):
        rect, work = QRect(0, 0, width, height), QRect(0, top, width, height - top - bottom)
        bridge._screen = SimpleNamespace(geometry=lambda: rect, availableGeometry=lambda: work, name=lambda: 'essai')
        bridge.geometryChanged.emit()
        bridge.refresh_ui_scale(True)

    def play(title):
        data = {'available': True, 'title': title, 'artist': title, 'album': title, 'duration': 212, 'position': 74, 'canSeek': True}
        bridge._state['media'] = bridge._player.data = data
        bridge._player.changed.emit()

    def size():
        settle(qapp)
        return round(root.property('panelWidth')), round(root.property('panelHeight'))

    on_screen(3440, 1440)
    play('Court')
    open_mode(root, 'media')
    settle(qapp)
    yield SimpleNamespace(root=root, screen=on_screen, play=play, size=size)
    assert not fautes(journal, start), fautes(journal, start)
    assert not [m for _, m in journal[start:] if 'Binding loop' in m]
    open_mode(root, 'close')
    bridge._screen, bridge._player.data = screen, player
    bridge._state['media'] = media or {}
    bridge._player.changed.emit()
    bridge.geometryChanged.emit()
    bridge.refresh_ui_scale(True)
    settle(qapp, .5)


def media_widths(root):
    pane = next(i for i in walk(root.contentItem()) if i.property('paneIndex') == 1).property('item')
    column = next(i for i in pane.childItems() if 'ColumnLayout' in i.metaObject().className())
    slider = next(i for i in column.childItems() if 'Slider' in i.metaObject().className())
    times = next(i for i in column.childItems() if i.metaObject().className() == 'QQuickItem')
    return round(column.width()), round(slider.width()), round(times.width())


def test_panel_shrinks_back_after_long_title_on_larger_screen(dash):
    before = dash.size()
    dash.screen(3840, 2160)
    dash.play(LONG)
    assert dash.size()[0] > before[0]
    dash.screen(3440, 1440)
    dash.play('Court')
    assert dash.size() == before


def test_slider_and_times_share_their_width(dash):
    for width, height, title in ((3840, 2160, LONG), (3440, 1440, LONG), (3440, 1440, 'Court')):
        dash.screen(width, height)
        dash.play(title)
        dash.size()
        column, slider, times = media_widths(dash.root)
        assert column == slider == times


@pytest.mark.parametrize('width,height', ECRANS)
def test_dashboard_fits_the_screen(dash, width, height):
    dash.screen(3840, 2160)
    dash.play(LONG)
    dash.size()
    dash.screen(width, height)
    for mode in ('dashboard', 'media', 'performance', 'access'):
        open_mode(dash.root, mode)
        panel = dash.size()
        assert panel[0] <= width and panel[1] <= height, (mode, panel)


def test_height_really_limits_the_panel(dash, bridge):
    # Écran large mais bas, interface à 150 % : sans maxHeight le panneau dépasse ; les barres réservées comptent aussi.
    state = bridge._state
    saved = {k: state[k] for k in ('settings', 'taskbarEnabled') if k in state}
    state['settings'] = {**state.get('settings', {}), 'uiScalePercent': 150}
    state['taskbarEnabled'] = False
    try:
        for top, bottom, height in ((0, 0, 480), (40, 60, 560)):
            dash.screen(2560, height, top, bottom)
            assert dash.size()[1] <= height - top - bottom, (top, bottom)
    finally:
        state.pop('settings', None)
        state.pop('taskbarEnabled', None)
        state.update(saved)


def media_layout(root):
    pane = next(i for i in walk(root.contentItem()) if i.property('paneIndex') == 1).property('item')
    column = next(i for i in pane.childItems() if 'ColumnLayout' in i.metaObject().className())
    return [(round(i.y()), round(i.height())) for i in column.childItems()[3:]]


@pytest.mark.parametrize('width,height', ((1280, 720), (3440, 1440)))
def test_long_title_moves_nothing(dash, width, height):
    dash.screen(width, height)
    dash.play('Court')
    short = dash.size(), media_layout(dash.root)
    dash.play(LONG)
    assert (dash.size(), media_layout(dash.root)) == short
