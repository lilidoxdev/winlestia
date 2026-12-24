# Fond du verre : composition comme Windows la pose, repli, choix de l'encre et curseur.
import sys
from pathlib import Path

import pytest
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import bridge_glass as glass  # noqa: E402

RED, GREEN, BLUE, BACK = (255, 0, 0), (0, 255, 0), (0, 0, 255), (10, 20, 30)


@pytest.fixture
def bands(tmp_path):
    """Image 2:1 : un tiers rouge, un tiers vert, un tiers bleu (de gauche à droite)."""
    image = Image.new('RGB', (300, 150), GREEN)
    image.paste(RED, (0, 0, 100, 150))
    image.paste(BLUE, (200, 0, 300, 150))
    path = tmp_path / 'bands.png'
    image.save(path)
    return str(path)


def compose(path, size, position, tile=False, **kw):
    return glass.compose(path, size, 1.0, position, tile, BACK, **kw)


@pytest.mark.parametrize('size', [(344, 144), (192, 108), (160, 100), (100, 180)])
def test_fill_covers_every_ratio(bands, size):
    image = compose(bands, size, 10)
    assert image.size == size
    assert BACK not in {image.getpixel((x, y)) for x in (0, size[0] - 1) for y in (0, size[1] - 1)}


def test_fit_stretch_centre(bands):
    fit = compose(bands, (300, 300), 6)
    assert fit.getpixel((150, 10)) == BACK and fit.getpixel((50, 150)) == RED
    stretch = compose(bands, (300, 300), 2)
    assert stretch.getpixel((50, 2)) == RED and stretch.getpixel((250, 297)) == BLUE
    centre = compose(bands, (500, 250), 0)
    assert centre.getpixel((99, 125)) == BACK and centre.getpixel((101, 125)) == RED
    assert centre.getpixel((101, 49)) == BACK and centre.getpixel((101, 51)) == RED


def test_tile_and_span(bands):
    tiled = compose(bands, (600, 300), 0, tile=True)
    assert tiled.getpixel((350, 200)) == RED
    right = compose(bands, (300, 300), 22, offset=(300, 0), span=(600, 300))
    assert right.getpixel((250, 150)) == BLUE


@pytest.mark.parametrize('content', [None, b'pas une image'])
def test_missing_or_broken_wallpaper(tmp_path, monkeypatch, content):
    path = tmp_path / 'fond.jpg'
    if content:
        path.write_bytes(content)
    if not content:
        assert compose(str(path), (20, 10), 10).getpixel((5, 5)) == BACK
        return
    # Illisible : aucune texture publiée, le QML retombe sur la surface opaque.
    monkeypatch.setattr(glass, 'GLASS_DIR', tmp_path / 'glass')
    sent = []

    class Host:
        class glassBuilt:
            emit = staticmethod(lambda *a: sent.append(a))

    job = {'style': 'clair', 'path': str(path), 'size': (20, 10), 'dpr': 1, 'position': 10, 'tile': False,
           'colour': BACK, 'offset': (0, 0), 'span': None, 'rect': (0, 0, 20, 10)}
    glass.GlassMixin.glass_build(Host(), 'k', {'ecran': job})
    assert sent == [('k', {})]


def test_ink_is_one_choice_and_respects_the_wallpaper():
    bright, dim = {'luminance': 0.6, 'dark': True}, {'luminance': 0.2, 'dark': True}
    assert glass.ink_dark(bright, 'clair') is False and glass.ink_dark(bright, 'givre') is False
    assert glass.ink_dark(dim, 'clair') is True
    assert glass.ink_dark(bright, 'profond') is None and glass.ink_dark(bright, 'actuel') is None
    theme = {'palette': 'sombre', 'alt': 'claire', 'dark': True}
    assert glass.ink_theme(theme, False) == {'palette': 'claire', 'alt': 'claire', 'dark': False}
    assert glass.ink_theme(theme, None) is theme and glass.ink_theme(theme, True) is theme


def test_slider_keeps_saved_values():
    assert glass.clarity(0.95, 0.95) == 0 and glass.clarity(0.12, 0.12) == 0
    assert glass.clarity(0.02, 0.95) == 1 and glass.clarity(0.02, 0.12) == 1
    assert glass.clarity(0.95, 0.12) == -1
    assert 0 < glass.clarity(0.5, 0.95) < 1


class Host(glass.GlassMixin):
    """GlassMixin seul : assez d'état pour la réception des textures et le réglage."""

    themeMode, reducedEffects = 'auto', False

    def __init__(self):
        from types import SimpleNamespace as NS

        self._screen = NS(name=lambda: 'A')
        self.walltheme = NS(for_screen=lambda name: {'luminance': .9})
        self.glassChanged = NS(emit=lambda: None)
        self._glass_backdrops, self._glass_key, self._glass_expected = {}, 'k', {'A', 'B'}
        self._glass_style, self._glass_setting, self.settings = 'clair', None, {}
        self.themes = self.surfaces = 0

    def theme_ready(self):
        self.themes += 1

    def updateSurfaces(self):
        self.surfaces += 1


def test_failed_screen_is_retried_once_per_event(monkeypatch, tmp_path):
    monkeypatch.setattr(glass, 'GLASS_DIR', tmp_path)
    host = Host()
    host.glass_accept('k', {})
    assert host._glass_key is None and host.themes == 0
    host._glass_key = 'k'
    host.glass_accept('k', {'A': {'url': 'file:///a.png'}, 'B': {'url': 'file:///b.png'}})
    assert host._glass_key == 'k' and host.themes == 1 and host.surfaces == 1


def test_ink_follows_the_texture():
    host = Host()
    assert host.glass_dark() is None
    host._glass_backdrops = {'A': {}}
    assert host.glass_dark() is False


def test_empty_style_means_default():
    host = Host()
    host.settings = {'glassStyle': 'clair'}
    host.glass_adopt()
    host.settings = {'glassStyle': ''}
    host.glass_adopt()
    assert host._glass_style == glass.DEFAULT_STYLE


def test_reduced_effects_republishes_the_palette():
    from bridge_theme import ThemeMixin

    calls = []

    class Theme(ThemeMixin):
        settings, _theme_revision, reducedEffects = {}, 0, False
        publish_palette = lambda self: calls.append(1)
        sync_explorer_theme = lambda self: None

    theme = Theme()
    theme.theme_inputs_changed()
    theme.reducedEffects = True
    theme.theme_inputs_changed()
    assert len(calls) == 2


def test_cached_palette_does_not_extract_again(monkeypatch, tmp_path):
    from types import SimpleNamespace as NS

    from PySide6.QtCore import QCoreApplication

    import wallpaper_theme as walls

    QCoreApplication.instance() or QCoreApplication([])
    image = tmp_path / 'frame.png'
    image.write_bytes(b'x')
    calls = []
    source = NS(key='v', modified=1, provider='Lively', label='v', needs_capture=False, images=[])
    monkeypatch.setattr(walls.wallpaper_sources, 'representative_images', lambda s: calls.append(1) or [image])
    monkeypatch.setattr(walls.wallpaper_sources, 'resolve', lambda monitors: {'A': source})
    theme = walls.WallpaperTheme()
    theme.analyze = lambda *a: {'palette': {}}
    theme.executor.submit = lambda work: work()
    theme.monitors = [{'name': 'A', 'path': str(image), 'background': '#000000'}]
    theme.resolve()
    theme.pending = False
    theme.resolve()
    assert len(calls) == 1


def test_shell_file_is_published_once_per_change(monkeypatch, tmp_path):
    import json
    from types import SimpleNamespace as NS

    monkeypatch.setattr(glass, 'GLASS_DIR', tmp_path)
    monkeypatch.setattr(glass, 'SHELL_FILE', tmp_path / 'glass-shell.json')
    writes = []
    host = Host()
    host._glass_style = 'profond'
    host._glass_pool = NS(submit=lambda f: (writes.append(1), f()))
    backdrops = {'A': {'url': glass.QUrl.fromLocalFile(str(tmp_path / 'a.png')).toString(), 'px': (-2560, 0, 2560, 1440)}}
    host.glass_accept('k', backdrops)
    assert not glass.SHELL_FILE.exists()  # pas de recette : rien à dire
    recipe = {'light': False, 'tint': '#24123456', 'rimColor': '#ffeeddcc', 'gain': 1, 'saturation': 1.35, 'lift': 0,
              'curve': -1, 'bound': .058, 'rim': 1, 'glow': .12}
    host.publishGlassShell(recipe)
    host.publishGlassShell(recipe)
    data = json.loads(glass.SHELL_FILE.read_text(encoding='utf-8'))
    assert len(writes) == 1 and data['style'] == 'profond'
    assert data['recipe']['tint'] == '#123456' and data['recipe']['alpha'] == pytest.approx(36 / 255, abs=1e-4)
    screen = data['screens'][0]
    assert Path(screen['png']) == tmp_path / 'a.png' and (screen['x'], screen['w'], screen['h']) == (-2560, 2560, 1440)
    host._glass_style = 'actuel'
    host.glass_write_shell()
    assert json.loads(glass.SHELL_FILE.read_text(encoding='utf-8')) == {'version': 1, 'style': 'actuel', 'screens': []}
    assert not list(tmp_path.glob('*.tmp'))
