"""Alt+Tab : la vue tient à toutes les tailles, ignore les sessions périmées et ne garde rien au repos. Aucune vraie miniature DWM."""
import os
import sys
import tempfile
from pathlib import Path
from types import SimpleNamespace

import pytest

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
os.environ.setdefault('WINLESTIA_DATA_DIR', tempfile.mkdtemp(prefix='wl-alttab-'))

FRONT = Path(__file__).resolve().parent.parent / 'src' / 'frontend'
sys.path.insert(0, str(FRONT))

from PySide6.QtCore import QObject, QPointF, QRect, QUrl  # noqa: E402
from PySide6.QtQml import QQmlComponent, QQmlEngine  # noqa: E402
from PySide6.QtTest import QTest  # noqa: E402
from PySide6.QtWidgets import QApplication  # noqa: E402


class FakeDwm:
    def __init__(self):
        self.live, self.next = {}, 1

    def DwmRegisterThumbnail(self, dest, source, ref):
        ref._obj.value = self.next
        self.live[self.next] = [source, None]
        self.next += 1
        return 0

    def DwmQueryThumbnailSourceSize(self, thumb, ref):
        ref._obj[0], ref._obj[1] = 800, 500
        return 0

    def DwmUpdateThumbnailProperties(self, thumb, ref):
        self.live[thumb][1] = tuple(ref._obj.destination)
        return 0

    def DwmUnregisterThumbnail(self, thumb):
        self.live.pop(getattr(thumb, 'value', thumb), None)
        return 0


def build(width, height, patch):
    """Vue chargée hors écran : (bridge, fenêtre QML, faux DWM, actions envoyées)."""
    app = QApplication.instance() or QApplication([])
    import alttab_native
    import app_state
    import overview_native
    from bridge_client import PipeClient
    from localization import Translator

    app_state.TRANSLATOR = app_state.TRANSLATOR or Translator(tempfile.mkdtemp(prefix='wl-lang-'))
    dwm, sent = FakeDwm(), []
    patch.setattr(PipeClient, 'start', lambda self, *a, **k: None)
    patch.setattr(overview_native, 'dwmapi', dwm)
    patch.setattr(alttab_native, 'alt_down', lambda: True)
    patch.setattr(alttab_native, 'screen_area', lambda device: QRect(0, 0, width, height))
    from bridge import Bridge

    bridge = Bridge(SimpleNamespace(pipe='WinLestiaAltTabOffline', backend_pid=0, preview=True))
    bridge.action = lambda name, args: sent.append((name, args))
    engine = QQmlEngine()
    engine.addImportPath(str(FRONT / 'qml'))
    engine.rootContext().setContextProperty('Bridge', bridge)
    component = QQmlComponent(engine, QUrl.fromLocalFile(str(FRONT / 'qml' / 'AltTab.qml')))
    window = component.create()
    assert window is not None, component.errorString()
    bridge._test_keep = (app, engine, component)
    return bridge, window, dwm, sent


def session(count, ident=1, index=1, **more):
    items = [{'hwnd': str(1000 + i), 'title': f'Fenêtre {i + 1} — document au titre assez long', 'app': 'Appli', 'iconId': '',
              'w': (1600, 900, 2560)[i % 3], 'h': (900, 1200, 1080)[i % 3], 'minimized': i % 7 == 3} for i in range(count)]
    return dict({'id': ident, 'open': True, 'index': min(index, count - 1), 'sticky': False, 'screen': '', 'items': items}, **more)


def cards(window):
    found = []

    def walk(item):
        for child in item.childItems():
            if child.objectName() == 'altTabCard':
                found.append(child)
            walk(child)

    walk(window.contentItem())
    return sorted(found, key=lambda c: c.property('index'))


def rect(item):
    at = item.mapToScene(QPointF(0, 0))
    return at.x(), at.y(), at.x() + item.width(), at.y() + item.height()


def inside(inner, outer):
    return inner[0] >= outer[0] - .5 and inner[1] >= outer[1] - .5 and inner[2] <= outer[2] + .5 and inner[3] <= outer[3] + .5


def named(window, name):
    found = []

    def walk(item):
        for child in item.childItems():
            if child.objectName() == name:
                found.append(child)
            walk(child)

    walk(window.contentItem())
    return found


def heroes(bridge, dwm):
    """(miniature du héros, miniatures de la bande) : {fenêtre: rectangle}."""
    handles = {entry[0] for entry in bridge.altTab._hero._thumbs.values()}
    return ({source: at for key, (source, at) in dwm.live.items() if key in handles},
            {source: at for key, (source, at) in dwm.live.items() if key not in handles})


def overlap(a, b):
    return a[0] < b[2] and b[0] < a[2] and a[1] < b[3] and b[1] < a[3]


@pytest.mark.parametrize('size', [(1024, 600), (1280, 720), (1920, 1080), (3440, 1440), (1080, 1920)])
def test_every_size_keeps_the_selection_on_screen_without_clipping(size, monkeypatch):
    bridge, window, dwm, sent = build(*size, monkeypatch)
    screen = (0, 0, *size)
    try:
        for ident, count in enumerate((1, 2, 12, 60), 1):
            for index in sorted({0, min(1, count - 1), count - 1, min(3, count - 1)}):
                bridge.altTab.update(session(count, ident, index))
                QTest.qWait(250)
                all_cards = cards(window)
                assert len(all_cards) == count
                shown = [c for c in all_cards if c.property('inView')]
                assert all_cards[index] in shown
                assert all(inside(rect(c), screen) for c in shown)
                data = all_cards[index].property('modelData')
                hero, strip = heroes(bridge, dwm)
                frame = rect(named(window, 'altTabFrame')[0])
                title = rect(named(window, 'altTabTitle')[0])
                assert inside(frame, screen) and inside(title, screen)
                assert frame[3] <= title[1] and title[3] <= min(rect(c)[1] for c in shown)
                if data['minimized']:
                    assert not hero and named(window, 'altTabHeroIcon')[0].isVisible()
                else:
                    assert set(hero) == {int(data['hwnd'])}
                    left, top, right, bottom = hero[int(data['hwnd'])]
                    assert inside((left + 1, top + 1, right - 1, bottom - 1), frame)
                    assert (right - left) / (bottom - top) == pytest.approx(data['w'] / data['h'], rel=.04)
                    assert right - left <= data['w'] * 1.5 + 1 and bottom - top <= size[1] * .6 + 1
                assert set(strip) == {int(c.property('modelData')['hwnd']) for c in shown
                                      if not c.property('modelData')['minimized']}
                for card in shown:
                    source = int(card.property('modelData')['hwnd'])
                    if source in strip:
                        left, top, right, bottom = strip[source]
                        assert inside((left + 1, top + 1, right - 1, bottom - 1), rect(card))
                close = [c for c in named(window, 'altTabClose') if c.isVisible()]
                assert len(close) == 1 and inside(rect(close[0]), screen)
                assert not any(overlap(rect(close[0]), at) for _, at in dwm.live.values())
            bridge.altTab.update({'id': ident, 'open': False})
            QTest.qWait(30)
            assert not window.isVisible() and not dwm.live and not cards(window)
    finally:
        window.deleteLater()


def test_the_hero_swaps_without_a_gap_and_closed_windows_release_it(monkeypatch):
    bridge, window, dwm, sent = build(1280, 720, monkeypatch)
    view = bridge.altTab
    try:
        view.update(session(3, 1, 0))
        QTest.qWait(250)
        order = []
        register, unregister = dwm.DwmRegisterThumbnail, dwm.DwmUnregisterThumbnail
        dwm.DwmRegisterThumbnail = lambda *a: (order.append('+'), register(*a))[1]
        dwm.DwmUnregisterThumbnail = lambda *a: (order.append('-'), unregister(*a))[1]
        view.update({'id': 1, 'open': True, 'index': 1, 'sticky': False, 'items': None})
        QTest.qWait(30)
        assert order == ['+', '-'] and set(heroes(bridge, dwm)[0]) == {1001}
        items = [i for i in session(3, 1)['items'] if i['hwnd'] != '1001']
        view.update({'id': 1, 'open': True, 'index': 1, 'sticky': False, 'items': items})
        QTest.qWait(60)
        assert set(heroes(bridge, dwm)[0]) == {1002} and 1001 not in {s for s, _ in dwm.live.values()}
        view.cancel()
        assert not dwm.live
    finally:
        window.deleteLater()


def test_a_refused_thumbnail_shows_the_icon_card(monkeypatch):
    bridge, window, dwm, sent = build(1280, 720, monkeypatch)
    try:
        dwm.DwmRegisterThumbnail = lambda *a: 1
        bridge.altTab.update(session(3, 1, 0))
        QTest.qWait(250)
        assert named(window, 'altTabHeroIcon')[0].isVisible() and not dwm.live
    finally:
        window.deleteLater()


def luminance(rgb):
    return sum(k * (v / 12.92 if v <= .04045 else ((v + .055) / 1.055) ** 2.4) for k, v in zip((.2126, .7152, .0722), rgb))


def glassy(bridge, light, image=''):
    """Réglages de l'utilisateur : verre « profond », transparence 5 %."""
    settings = {'themeMode': 'custom', 'customGlass': True, 'customGlassOpacity': .05}
    settings['customPalette'] = ({'background': '#fff8f6', 'text': '#261916', 'primary': '#895143'} if light
                                 else {'background': '#101518', 'text': '#e5ebef', 'primary': '#afd4f0'})
    bridge._state['settings'] = settings
    bridge._glass_style = 'profond'
    bridge.glass_publish = lambda result: None   # le vrai calcul ne doit pas remplacer l'image d'essai
    size = bridge._test_size
    bridge._glass_backdrops = {'fake': {'url': image, 'x': 0, 'y': 0, 'w': size[0], 'h': size[1], 'px': (0, 0, *size)}} if image else {}
    bridge.settingsChanged.emit()
    bridge.glassChanged.emit()


@pytest.mark.parametrize('light', [False, True])
def test_glass_profond_leaves_backdrop_and_cards_opaque(light, monkeypatch, tmp_path):
    from PySide6.QtGui import QColor, QImage

    picture = QImage(64, 36, QImage.Format_RGB32)
    picture.fill(QColor('black' if light else 'white'))   # le pire fond d'écran pour ce thème
    picture.save(str(tmp_path / 'wall.png'))
    bridge, window, dwm, sent = build(1280, 720, monkeypatch)
    bridge._test_size = (1280, 720)
    try:
        glassy(bridge, light, QUrl.fromLocalFile(str(tmp_path / 'wall.png')).toString())
        bridge.altTab.update(session(4, 1))
        QTest.qWait(300)
        assert bridge.dark is not light
        assert window.property('backdrop') is not None and named(window, 'altTabPicture')[0].isVisible()
        for name in ('altTabBackdrop', 'altTabFrame', 'altTabPlate'):
            assert all(item.property('color').alpha() == 255 for item in named(window, name)), name
        shot = window.grabWindow()
        assert shot.pixelColor(2, 2).alpha() == 255
        # Le fond réel contre le titre et le nom de l'application, aux deux bords de la ligne.
        left, top, right, bottom = rect(named(window, 'altTabTitle')[0])
        behind = [shot.pixelColor(int(x), int(y)).getRgbF()[:3] for x in (left - 6, right + 6) for y in (top, bottom - 1)]
        for role in ('ink', 'mute'):
            for pixel in behind:
                a, b = sorted((luminance(window.property(role).getRgbF()[:3]), luminance(pixel)))
                assert (b + .05) / (a + .05) >= 4.5, (role, light)
        # En haut, le voile est plus léger : le fond d'écran se voit davantage.
        high = luminance(shot.pixelColor(2, 2).getRgbF()[:3])
        low = luminance(behind[0])
        assert high < low - .05 if light else high > low + .05
    finally:
        window.deleteLater()


def test_rest_stale_sessions_and_late_messages(monkeypatch):
    import alttab_native

    bridge, window, dwm, sent = build(1280, 720, monkeypatch)
    view = bridge.altTab
    try:
        QTest.qWait(50)
        assert not window.isVisible() and not dwm.live and not sent and not cards(window)
        # Alt relâché avant l'arrivée : rien n'apparaît, ni après la fin de la session.
        monkeypatch.setattr(alttab_native, 'alt_down', lambda: False)
        view.update(session(3, 5))
        assert not window.isVisible()
        view.update({'id': 5, 'open': False})
        monkeypatch.setattr(alttab_native, 'alt_down', lambda: True)
        view.update(session(3, 5))
        view.update(session(3, 4))
        QTest.qWait(30)
        assert not window.isVisible() and not dwm.live
        view.update(session(3, 6))
        QTest.qWait(250)
        assert window.isVisible() and {a['action'] for _, a in sent} == {'shown'}
        view.update({'id': 5, 'open': False})   # fin périmée
        assert window.isVisible()
        # Sélection seule : la liste n'est pas renvoyée.
        view.update({'id': 6, 'open': True, 'index': 2, 'sticky': False, 'screen': '', 'items': None})
        assert view.index == 2 and len(cards(window)) == 3
        view.commit('1000')
        QTest.qWait(30)
        assert sent[-1] == ('altTabAct', {'id': '6', 'action': 'commit', 'hwnd': '1000'})
        assert not window.isVisible() and not dwm.live
        view.update(session(3, 6))
        assert not window.isVisible()
    finally:
        window.deleteLater()


def test_a_still_mouse_does_not_move_the_selection(monkeypatch):
    bridge, window, dwm, sent = build(1280, 720, monkeypatch)
    try:
        bridge.altTab.update(session(4, 1))
        QTest.qWait(250)
        third = rect(cards(window)[2])
        x, y = int((third[0] + third[2]) / 2), int((third[1] + third[3]) / 2)
        from PySide6.QtCore import QPoint
        QTest.mouseMove(window, QPoint(x, y))
        QTest.qWait(20)
        assert bridge.altTab.index == 1
        QTest.mouseMove(window, QPoint(x + 12, y + 4))
        QTest.mouseMove(window, QPoint(x + 24, y + 6))
        QTest.qWait(20)
        assert bridge.altTab.index == 2
    finally:
        window.deleteLater()


def test_a_view_that_is_not_loaded_says_so(monkeypatch):
    bridge, window, dwm, sent = build(1280, 720, monkeypatch)
    try:
        from alttab_native import AltTabController

        other = AltTabController(bridge)
        other.update(session(2, 9))
        assert sent[-1][1]['action'] == 'unavailable' and not other.shown
    finally:
        window.deleteLater()


def test_right_click_on_the_hero_or_a_card_does_nothing(monkeypatch):
    from PySide6.QtCore import QPoint, Qt

    bridge, window, dwm, sent = build(1280, 720, monkeypatch)
    try:
        bridge.altTab.update(session(4, 1))
        QTest.qWait(250)
        for item in (named(window, 'altTabFrame')[0], cards(window)[2]):
            left, top, right, bottom = rect(item)
            QTest.mouseClick(window, Qt.RightButton, Qt.NoModifier, QPoint(int((left + right) / 2), int((top + bottom) / 2)))
        QTest.qWait(30)
        assert window.isVisible() and {a['action'] for _, a in sent} <= {'shown', 'hover'}
    finally:
        window.deleteLater()


def test_portrait_keeps_hero_title_and_strip_together_and_the_strip_still(monkeypatch):
    bridge, window, dwm, sent = build(1080, 1920, monkeypatch)
    try:
        wide = [dict(i, w=1600, h=900, minimized=False) for i in session(4)['items']]
        wide[2]['h'] = 500
        tops = []
        for index in (0, 2):
            bridge.altTab.update(session(4, 1, index, items=wide))
            QTest.qWait(250)
            frame = rect(named(window, 'altTabFrame')[0])
            title = rect(named(window, 'altTabTitle')[0])
            strip = min(rect(c)[1] for c in cards(window))
            assert 0 < title[1] - frame[3] <= 40 and 0 < strip - title[3] <= 40
            tops.append(strip)
            if index == 0:   # 16:9 : autant de vide au-dessus qu'en dessous
                assert abs(frame[1] - (1920 - max(rect(c)[3] for c in cards(window)))) <= 60
        assert tops[0] == tops[1]
    finally:
        window.deleteLater()
