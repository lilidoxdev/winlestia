"""Fond du verre : le papier peint composé comme Windows le pose, réduit et flouté une seule fois par écran.

Recalculé uniquement quand l'image, l'ajustement, le style ou l'écran changent (aucun minuteur). Le verre QML
(GlassSurface, ScreenFrame) échantillonne cette texture à sa position écran."""

from __future__ import annotations

import ctypes
import ctypes.wintypes
import hashlib
import json
import os
from concurrent.futures import ThreadPoolExecutor

from PySide6.QtCore import QAbstractNativeEventFilter, Qt, QUrl, Slot
from PySide6.QtGui import QColor
from PySide6.QtWidgets import QApplication

from app_state import CONFIG

GLASS_DIR = CONFIG / 'glass'
# Lu par Winlestia Fichiers (GlassBackdrop.cs), à côté de palette-shell.json.
SHELL_FILE = CONFIG.parent / 'glass-shell.json'
STYLES = ('clair', 'givre', 'profond', 'actuel')
DEFAULT_STYLE = 'profond'
# style -> (réduction de la texture, écart-type du flou en px logiques)
BLUR = {'clair': (1 / 5, 18), 'givre': (1 / 8, 40), 'profond': (1 / 8, 24)}


# Au-delà de cette clarté du fond (L* / 100), « clair » et « givré » passent en verre blanchi à encre sombre.
LIGHT_INK = 0.52
INK_STYLES = ('clair', 'givre')
WM_SETTINGCHANGE, SPI_SETDESKWALLPAPER = 0x001A, 0x0014


def ink_dark(primary, style):
    """Encre commune à toute l'interface en thème automatique : True (schéma sombre), False (clair) ou None
    (style sans choix d'encre, le thème garde le sien)."""
    if style not in INK_STYLES or not primary:
        return None
    if float(primary.get('luminance', 0)) >= LIGHT_INK:
        return False
    return bool(primary.get('dark', True))


def ink_theme(theme, dark):
    """Thème d'un écran dans le schéma demandé (`alt` : l'autre schéma de la même image)."""
    other = theme.get('alt')
    if dark is None or not other or bool(theme.get('dark', True)) == dark:
        return theme
    return {**theme, 'palette': other, 'dark': dark}


def clarity(value, default):
    """Curseur « Transparence du verre » : 0 à la valeur par défaut (verre normal), 1 au plus transparent,
    -1 au plus opaque."""
    if value < default:
        return min(1.0, (default - value) / max(default - 0.02, 1e-6))
    if default >= 0.95:
        return 0.0
    return -min(1.0, (value - default) / (0.95 - default))


class _SettingWatch(QAbstractNativeEventFilter):
    """Windows annonce tout changement de fond ou d'ajustement par WM_SETTINGCHANGE (aucun minuteur)."""

    def __init__(self, notify):
        super().__init__()
        self.notify = notify

    def nativeEventFilter(self, event_type, message):
        if event_type == b'windows_generic_MSG':
            msg = ctypes.wintypes.MSG.from_address(int(message))
            if msg.message == WM_SETTINGCHANGE and msg.wParam == SPI_SETDESKWALLPAPER:
                self.notify()
        return False, 0


def initial_style(settings):
    for value in (os.environ.get('WINLESTIA_GLASS_STYLE'), settings.get('glassStyle')):
        if value in STYLES:
            return value
    return DEFAULT_STYLE


def desktop_settings():
    """(position, mosaïque, couleur du bureau) lus au registre ; valeurs de Windows par défaut sinon."""
    position, tile, colour = 10, False, (0, 0, 0)
    try:
        import winreg

        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r'Control Panel\Desktop') as key:
            position = int(winreg.QueryValueEx(key, 'WallpaperStyle')[0])
            tile = str(winreg.QueryValueEx(key, 'TileWallpaper')[0]) == '1'
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r'Control Panel\Colors') as key:
            colour = tuple(int(v) for v in winreg.QueryValueEx(key, 'Background')[0].split())[:3]
    except (ImportError, OSError, ValueError):
        pass
    return position, tile, colour


def compose(path, size, scale, position, tile, colour, offset=(0, 0), span=None):
    """Image d'un écran (`size` en px physiques) réduite par `scale`. `span` : taille du bureau étendu, `offset` :
    coin de l'écran dans ce bureau."""
    from PIL import Image, ImageOps

    out = (max(1, round(size[0] * scale)), max(1, round(size[1] * scale)))
    canvas = Image.new('RGB', out, colour)
    if not path or not os.path.isfile(path):
        return canvas
    with Image.open(path) as opened:
        natural = opened.size
        area = span or size
        if opened.format == 'JPEG' and position in (2, 6, 10, 22):
            opened.draft('RGB', (round(area[0] * scale), round(area[1] * scale)))
        image = ImageOps.exif_transpose(opened).convert('RGB')
    if opened.size != natural:
        natural = image.size
    w, h = natural
    if tile:
        piece = image.resize((max(1, round(w * scale)), max(1, round(h * scale))))
        for x in range(0, out[0], piece.width):
            for y in range(0, out[1], piece.height):
                canvas.paste(piece, (x, y))
        return canvas
    area = span or size
    if position == 2:
        dw, dh = area
    elif position == 0:
        dw, dh = w, h
    else:
        pick = min if position == 6 else max
        factor = pick(area[0] / w, area[1] / h)
        dw, dh = w * factor, h * factor
    # « Remplir » et « Étendre » : Windows garde davantage le haut de l'image (un tiers du surplus coupé en haut).
    left = (area[0] - dw) / 2
    top = (area[1] - dh) / (3 if position in (10, 22) and dh > area[1] else 2)
    resized = image.resize((max(1, round(dw * scale)), max(1, round(dh * scale))), Image.LANCZOS)
    canvas.paste(resized, (round((left - offset[0]) * scale), round((top - offset[1]) * scale)))
    return canvas


def render(job, target):
    from PIL import ImageFilter

    scale, sigma = BLUR[job['style']]
    image = compose(
        job['path'], job['size'], scale, job['position'], job['tile'], job['colour'], job['offset'], job['span']
    )
    image = image.filter(ImageFilter.GaussianBlur(sigma * job['dpr'] * scale))
    target.parent.mkdir(parents=True, exist_ok=True)
    partial = target.with_suffix('.tmp')
    image.save(partial, 'PNG', compress_level=1)
    partial.replace(target)


def shell_text(style, recipe, backdrops):
    """Contenu de glass-shell.json : textures floutées par écran (pixels physiques) et recette déjà résolue."""
    screens = [
        dict(zip(('png', 'x', 'y', 'w', 'h'), (QUrl(entry['url']).toLocalFile(), *entry['px'])))
        for _, entry in sorted(backdrops.items())
    ]
    if style == 'actuel' or not screens:
        return json.dumps({'version': 1, 'style': 'actuel', 'screens': []})

    def rgb(value):
        return QColor(value).name()

    tint = QColor(recipe['tint'])
    resolved = {key: round(float(recipe[key]), 5) for key in ('gain', 'saturation', 'lift', 'curve', 'bound', 'rim', 'glow')}
    resolved.update(light=bool(recipe['light']), tint=rgb(tint), alpha=round(tint.alphaF(), 5), rimColor=rgb(recipe['rimColor']))
    return json.dumps(
        {'version': 1, 'style': style, 'clarity': float(recipe.get('clarity', 0)), 'recipe': resolved, 'screens': screens},
        sort_keys=True,
    )


class GlassMixin:
    """Style du verre et textures de fond par écran."""

    def init_glass(self):
        self._glass_style = initial_style(self.settings)
        self._glass_backdrops = {}
        self._glass_key = None
        self._glass_expected = set()
        self._glass_pool = ThreadPoolExecutor(1, 'glass')
        self._glass_screens = set()
        self.glassBuilt.connect(self.glass_accept)
        self.settingsChanged.connect(self.glass_refresh)
        app = QApplication.instance()
        app.screenAdded.connect(self.glass_refresh)
        app.screenRemoved.connect(self.glass_refresh)
        self._glass_setting = None
        self.settingsChanged.connect(self.glass_adopt)
        self.glassSettingChanged.connect(self.glass_refresh, Qt.QueuedConnection)
        self._glass_watch = _SettingWatch(self.glassSettingChanged.emit)
        app.installNativeEventFilter(self._glass_watch)

    def glass_adopt(self):
        # Le réglage enregistré l'emporte quand il change ; un moteur qui ne connaît pas la clé ne l'efface pas.
        value = self.settings.get('glassStyle')
        if value != self._glass_setting:
            self._glass_setting = value
            if value is not None:
                self.setGlassStyle(value or DEFAULT_STYLE)

    def glass_dark(self):
        # Sans texture, le rendu « actuel » reste en place : l'encre du thème aussi.
        if self.themeMode != 'auto' or self.reducedEffects or self._screen.name() not in self._glass_backdrops:
            return None
        return ink_dark(self.walltheme.for_screen(self._screen.name()), self._glass_style)

    @Slot('QVariantMap')
    def publishGlassShell(self, recipe):
        # Recette résolue par Colours.qml (source unique), reçue au repos seulement.
        self._glass_recipe = dict(recipe)
        self.glass_write_shell()

    def glass_write_shell(self):
        pool = getattr(self, '_glass_pool', None)
        wanted = self._glass_style != 'actuel' and bool(self._glass_backdrops)
        recipe = getattr(self, '_glass_recipe', None)
        if pool is None or (wanted and recipe is None):
            return
        text = shell_text(self._glass_style if wanted else 'actuel', recipe, self._glass_backdrops)
        if text == getattr(self, '_glass_shell', None):
            return
        self._glass_shell = text

        def write():
            try:
                partial = SHELL_FILE.with_suffix('.tmp')
                partial.write_text(text, encoding='utf-8')
                os.replace(partial, SHELL_FILE)
            except OSError:
                self._glass_shell = None  # la prochaine mise à jour rejouera

        pool.submit(write)

    @Slot(str)
    def setGlassStyle(self, style):
        if style in STYLES and style != self._glass_style:
            self._glass_style = style
            self.glassChanged.emit()
            self.theme_ready()
            self.updateSurfaces()

    def glass_jobs(self):
        screens = QApplication.screens()
        position, tile, colour = desktop_settings()
        rects = {s.name(): (s.geometry(), s.devicePixelRatio()) for s in screens}
        physical = {n: (r.x(), r.y(), round(r.width() * d), round(r.height() * d)) for n, (r, d) in rects.items()}
        left = min((v[0] for v in physical.values()), default=0)
        top = min((v[1] for v in physical.values()), default=0)
        span = (
            max((v[0] + v[2] for v in physical.values()), default=1) - left,
            max((v[1] + v[3] for v in physical.values()), default=1) - top,
        )
        jobs = {}
        for screen in screens:
            name = screen.name()
            if screen not in self._glass_screens:
                self._glass_screens.add(screen)
                screen.geometryChanged.connect(self.glass_refresh)
            theme = self.walltheme.for_screen(name)
            path = theme.get('image', '')
            if not path or not os.path.isfile(path):  # fond uni ou image absente : rendu « actuel »
                continue
            rect, dpr = rects[name]
            x, y, w, h = physical[name]
            fit = theme.get('imageFit', 'windows')
            here, tiled = position, tile
            if fit != 'windows':
                here, tiled = (2 if fit == 'stretch' else 10), False
            spanned = here == 22
            jobs[name] = {
                'style': self._glass_style,
                'path': path,
                'stamp': theme.get('imageStamp', 0),
                'size': (w, h),
                'dpr': dpr,
                'position': here,
                'tile': tiled,
                'colour': colour,
                'offset': (x - left, y - top) if spanned else (0, 0),
                'span': span if spanned else None,
                'rect': (rect.x(), rect.y(), rect.width(), rect.height()),
            }
        return jobs

    def glass_refresh(self, *_):
        # Style « actuel », effets réduits, thème fixe : aucune texture n'est calculée ni gardée.
        wanted = self._glass_style != 'actuel' and self.glassEnabled and not self.reducedEffects
        jobs = self.glass_jobs() if wanted else {}
        key = repr(sorted(jobs.items()))
        if key == self._glass_key:
            return
        self._glass_key = key
        self._glass_expected = set(jobs)
        self._glass_pool.submit(self.glass_build, key, jobs)

    def glass_build(self, key, jobs):
        result = {}
        for name, job in jobs.items():
            digest = hashlib.sha1(repr(sorted(job.items())).encode()).hexdigest()[:16]
            target = GLASS_DIR / f'{digest}.png'
            try:
                if not target.exists():
                    render(job, target)
            except Exception as error:  # image illisible : repli opaque
                print(f'verre : fond illisible ({error})')
                continue
            x, y, w, h = job['rect']
            result[name] = {'url': QUrl.fromLocalFile(str(target)).toString(), 'x': x, 'y': y, 'w': w, 'h': h,
                            'px': (x, y, *job['size'])}
        self.glassBuilt.emit(key, result)

    def glass_accept(self, key, result):
        if key != self._glass_key:
            return
        if result != self._glass_backdrops:
            self.glass_publish(result)
        self.glass_write_shell()
        # Un écran manque : la clé est oubliée pour que le prochain événement réessaie. Posé en dernier, donc
        # la republication ci-dessus ne relance pas aussitôt le calcul.
        if self._glass_expected - set(result):
            self._glass_key = None

    def glass_publish(self, result):
        primary = self._screen.name()
        had = primary in self._glass_backdrops
        self._glass_backdrops = result
        self.glassChanged.emit()
        self.updateSurfaces()
        if had != (primary in result):
            self.theme_ready()
        keep = {entry['url'].rsplit('/', 1)[-1] for entry in result.values()}
        for old in GLASS_DIR.glob('*.png'):
            if old.name not in keep:
                try:
                    old.unlink()
                except OSError:
                    pass

    def stop_glass(self):
        QApplication.instance().removeNativeEventFilter(self._glass_watch)
        self._glass_pool.shutdown(wait=False, cancel_futures=True)
