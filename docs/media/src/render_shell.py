"""Renders the real Winlestia QML interface with demo data, for the README images.

The interface runs in D3D11 on a private Win32 desktop (never visible, no input taken), network cut, data folders
redirected to a temporary directory, English UI. The DWM blur behind the "Classic" style cannot be grabbed: it is
recomposed with Pillow from the real silhouette. Needs the project Python environment (PySide6, Pillow) and Edge.

  python render_shell.py --out DIR [--scene a,b] [--wall aurora,teal,warm] [--style profond] [--size 2880x1620]
                         [--scale 1.5] [--export DIR]
"""
from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import json
import os
import subprocess
import sys
import tempfile
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
CACHE = Path(tempfile.gettempdir()) / 'winlestia-media'
WALLS = ['aurora', 'teal', 'warm']


def fond(name, w, h):
    """Repository wallpaper (SVG) rasterised once with headless Edge."""
    target = CACHE / f'{name}-{w}x{h}.png'
    if target.exists():
        return target
    CACHE.mkdir(parents=True, exist_ok=True)
    edge = next(p for p in (Path(os.environ.get(v, '')) / 'Microsoft/Edge/Application/msedge.exe'
                            for v in ('ProgramFiles(x86)', 'ProgramFiles')) if p.exists())
    page = CACHE / f'{name}-{w}x{h}.html'
    page.write_text(f'<body style="margin:0;width:{w}px;height:{h}px;background:url({(HERE / f"wallpaper-{name}.svg").as_uri()}) '
                    'center/cover">', encoding='utf-8')
    subprocess.run([str(edge), '--headless=new', '--disable-gpu', '--hide-scrollbars', '--allow-file-access-from-files',
                    '--force-device-scale-factor=1', f'--window-size={w},{h}', '--virtual-time-budget=4000',
                    f'--user-data-dir={CACHE / "edge"}', f'--screenshot={target}', page.as_uri()],
                   check=True, capture_output=True, timeout=120)
    return target


# ---------------------------------------------------------------- processus enfant (bureau privé)
def child(job_file):
    job = json.loads(Path(job_file).read_text(encoding='utf-8'))
    root, out = Path(job['root']).resolve(), Path(job['out'])
    W, H = job['w'], job['h']
    front = root / 'src/frontend'
    sys.path.insert(0, str(front))
    sys.dont_write_bytecode = True
    S = float(job['scale'])

    # Aucun réseau : sans cela la météo géolocalise la machine (wttr.in) et affiche la vraie ville.
    import socket
    import urllib.request

    def offline(*a, **k):
        raise OSError('réseau coupé par le banc')

    urllib.request.urlopen = offline
    socket.socket.connect = socket.create_connection = socket.getaddrinfo = offline
    import tutorial
    tutorial.is_pending = lambda *a, **k: False
    import frontend as f
    import chromatic_palette
    import app_state
    from PySide6.QtCore import QLocale
    import localization
    localization.Translator.language = property(lambda s: 'en')
    QLocale.setDefault(QLocale('en_US'))
    from PySide6.QtCore import QObject, QPoint, QPointF, QRect, QTimer, QEvent, Qt
    from PySide6.QtGui import QColor, QImage, QMouseEvent, QPainter, QScreen
    from PySide6.QtWidgets import QApplication
    from PIL import Image, ImageChops, ImageDraw, ImageFilter

    QScreen.geometry = lambda s: QRect(0, 0, round(W / S), round(H / S))
    QScreen.availableGeometry = lambda s: QRect(0, 0, round(W / S), round(H / S))

    wall_path = fond(job['fond'], W, H)
    wall = Image.open(wall_path).convert('RGBA')
    if job['theme']:
        chromatic_palette.decide_dark = lambda lightness, previous=None: job['theme'] == 'sombre'
    theme = chromatic_palette.palette_from_images([str(wall_path)], source=wall_path.name)
    # Image connue de bridge_glass : sans elle, aucune texture de verre et les trois styles sont identiques.
    theme.update(image=str(wall_path), imageStamp=1, imageFit='fill')

    # Données fictives neutres
    assets = Path(os.environ['WINLESTIA_DATA_DIR']) / 'fictif'
    assets.mkdir(exist_ok=True)

    def icon(key, colour, mark):
        img = Image.new('RGBA', (128, 128), (0, 0, 0, 0))
        d = ImageDraw.Draw(img)
        d.rounded_rectangle([8, 8, 120, 120], 28, fill=colour)
        shapes = {0: lambda: d.ellipse([38, 38, 90, 90], fill='white'),
                  1: lambda: d.polygon([(64, 30), (98, 94), (30, 94)], fill='white'),
                  2: lambda: d.rectangle([38, 38, 90, 90], fill='white'),
                  3: lambda: [d.rounded_rectangle([32, t, 96, t + 12], 6, fill='white') for t in (38, 58, 78)]}
        shapes[mark % 4]()
        path = assets / f'{key}.png'
        img.save(path)
        return str(path)

    names = ['Files', 'Browser', 'Code editor', 'Music', 'Messages', 'Settings', 'Notes', 'Terminal',
             'Calculator', 'Photos']
    colours = ['#e0a100', '#1a73e8', '#0a7e8c', '#1aa34a', '#5b5bd6', '#64707d', '#2f80ed', '#202830', '#c0392b', '#8e44ad']
    icons = {f'a{i}': icon(f'a{i}', colours[i], i) for i in range(len(names))}
    apps = []
    for i, n in enumerate(names):
        running = i < 4
        apps.append({'id': f'a{i}', 'name': n, 'pinned': i < 6, 'active': i == 1, 'running': running,
                     'hwnd': 100 + i if running else 0, 'count': (2 if i == 1 else 1) if running else 0, 'kind': 'app',
                     'canStop': running,
                     'windows': [{'hwnd': 100 + i, 'title': f'{n} — sample document'}] if running else []})
    apps[1]['jump'] = [{'name': 'Recent', 'kind': 1, 'items': [{'i': 0, 'title': 'Sample page'},
                                                                {'i': 1, 'title': 'Project documentation'},
                                                                {'i': 2, 'title': 'Recipe of the week'}]},
                       {'name': 'Tasks', 'kind': 2, 'items': [{'i': 0, 'title': 'New private window'}]}]
    tray = [{'id': f't{i}', 'key': f't{i}', 'name': n, 'tooltip': n, 'title': n, 'icon': icon(f't{i}', colours[i + 2], i)}
            for i, n in enumerate(['Sync', 'Graphics', 'Security'])]
    art = assets / 'pochette.png'
    ramp = Image.linear_gradient('L').resize((256, 256))
    Image.merge('RGB', (ramp, ramp.rotate(90), Image.new('L', (256, 256), 170))).save(art)
    STATE = {
        'settings': {'language': 'en', 'themeMode': 'auto', 'clipboardHistory': True, 'shortcut': 'Ctrl + F1',
                     'paletteShortcut': 'Ctrl + F2', 'weatherCity': '', 'shockwave': False},
        'dark': theme['dark'], 'taskbarEnabled': True, 'dockReady': True, 'taskbarApps': apps[:8], 'runningApps': apps[:6],
        'apps': apps, 'favorites': apps[:6], 'recent': apps[3:9], 'icons': icons, 'trayIcons': tray,
        'controls': {'volume': 72, 'muted': False, 'network': 'Demo network', 'wifiOn': True, 'bluetoothOn': True,
                     'displays': [{'id': 1, 'name': 'Display', 'value': 63, 'available': True}]},
        'media': {'available': True, 'title': 'Northern Lights', 'artist': 'The Demo Quartet', 'album': 'First Light',
                  'identity': 'Player', 'playing': True, 'isPlaying': True, 'position': 74, 'length': 212, 'canSeek': True,
                  'canNext': True, 'canPrevious': True, 'art': art.as_uri()},
        'performance': {'cpu': 12, 'gpu': 5, 'cpuTemp': 50, 'gpuTemp': 45, 'memPercent': .4, 'memUsedKiB': 8000000,
                        'memTotalKiB': 16000000, 'diskPercent': .5, 'diskUsedKiB': 200000000, 'diskTotalKiB': 400000000},
        'sysInfo': {'osName': 'Windows 11', 'uptime': '1 h 20', 'user': 'Alex', 'userName': 'Alex', 'wm': 'Winlestia'},
        'audioMixer': {'devices': [{'id': 'o1', 'name': 'Speakers', 'selected': True, 'volume': 72, 'muted': False,
                                    'flow': 0}], 'applications': [], 'running': True, 'ready': True},
        'social': {'networks': [{'id': i, 'name': n, 'muted': False, 'count': c, 'connected': True, 'enabled': True} for i, n, c in
                                (('discord', 'Discord', 3), ('whatsapp', 'WhatsApp', 0), ('telegram', 'Telegram', 1),
                                 ('gmail', 'Gmail', 0))]},
        'bookmarks': {'browser': 'exemple', 'browsers': [{'id': 'exemple', 'name': 'Browser'}], 'version': 1},
    }
    builtin = REPO / 'src/winjets/builtin'
    packages, instances = [], []
    for name in ('calendrier', 'meteo', 'notes', 'systeme', 'stockage'):
        folder = builtin / f'winlestia.{name}'
        manifest = json.loads((folder / 'manifest.json').read_text(encoding='utf-8'))
        definition = json.loads((folder / 'widget.json').read_text(encoding='utf-8'))
        packages.append({'id': folder.name, 'name': manifest.get('name', name), 'builtin': True, 'dir': str(folder),
                         'preview': str(folder / 'preview.png'), 'network': [], 'definition': definition, 'manifest': manifest})
    bookmarks = [{'key': f'b{i}', 'title': n, 'icon': Path(icon(f'b{i}', colours[(i + 4) % 10], i)).as_uri(), 'url': 'https://example.org'}
                 for i, n in enumerate(['Documentation', 'News', 'Maps', 'Recipes', 'Videos'])]

    STATE['controls']['wifi'] = {'state': 'ok', 'connecting': False, 'networks': [
        {'ssid': n, 'bars': br, 'security': 'WPA2', 'secure': sec, 'connected': c, 'saved': sv, 'supported': True}
        for n, br, sec, c, sv in (('Demo network', 4, True, True, True), ('Guest network', 3, True, False, True),
                                  ('Corner café', 2, False, False, False), ('Neighbours', 1, True, False, False))]}
    STATE['peripherals'] = {'paired': [{'id': 'p1', 'name': 'Demo headphones', 'kind': 'headphones', 'connected': True,
                                        'percent': 80, 'canConnect': True},
                                       {'id': 'p2', 'name': 'Demo mouse', 'kind': 'mouse', 'connected': False,
                                        'percent': -1, 'canConnect': True}]}
    STATE['audioMixer']['devices'] += [
        {'id': 'o2', 'name': 'HDMI display', 'selected': False, 'volume': 40, 'muted': False, 'flow': 0},
        {'id': 'i1', 'name': 'Microphone', 'selected': True, 'volume': 55, 'muted': False, 'flow': 1}]
    STATE['audioMixer']['applications'] = [
        {'id': f'x{i}', 'pid': 10 + i, 'name': names[i], 'volume': v, 'muted': i == 2, 'iconId': f'a{i}', 'icon': f'a{i}'}
        for i, v in ((1, 80), (3, 45), (4, 100))]
    STATE['clipboard'] = [{'id': f'c{i}', 'kind': 'text', 'text': t, 'at': f'Dec 23 · 14:{40 - 7 * i:02d}', 'pinned': i == 0, 'image': ''}
                          for i, t in enumerate(['Shopping list: bread, coffee, apples', 'https://example.org/documentation',
                                                 'Meeting moved to Thursday 2 pm', 'def hello():  return "hi"'])]
    # Une seule catégorie et une seule icône par application ; aucune catégorie ne contient « te » (recherche de démonstration).
    cats = {'Development': ['Code editor', 'Terminal', 'SQL client', 'API client'], 'Web': ['Browser'],
            'Communication': ['Messages', 'Mail', 'Chat', 'Meetings'],
            'Office': ['Calendar', 'Notes', 'Spreadsheet', 'Slides', 'Writer', 'PDF reader'],
            'Media': ['Music', 'Video player', 'Photos', 'Sound recorder', 'E-books', 'Podcasts'],
            'Design': ['Image lab', 'Paint', '3D studio', 'Vector drawing'], 'Games': ['Chess', 'Puzzle', 'Racing'],
            'Utilities': ['Files', 'Settings', 'Calculator', 'Archive tool', 'Disk cleaner', 'Screenshot', 'Maps',
                          'Forecast', 'Clock', 'Scanner', 'Backup', 'Password vault']}
    category = {n: c for c, members in cats.items() for n in members}
    library = ['Code editor', 'Terminal', 'Browser', 'Mail', 'Calendar', 'Music', 'Video player', 'Image lab', 'Notes',
               'Spreadsheet', 'Slides', 'Writer', 'Chat', 'Meetings', 'Archive tool', 'Disk cleaner', 'Calculator', 'Paint',
               'Sound recorder', 'Screenshot', 'SQL client', 'API client', '3D studio', 'Vector drawing', 'Chess', 'Puzzle',
               'Racing', 'Maps', 'Forecast', 'Clock', 'Scanner', 'Backup', 'Password vault', 'PDF reader', 'E-books', 'Podcasts']
    for i, n in enumerate(library):
        if n in names:
            continue
        key = f'l{i}'
        icons[key] = icon(key, colours[i % 10], i % 7)
        apps.append({'id': key, 'name': n, 'kind': 'app', 'target': f'demo:{key}'})
    for app in apps:
        n = app['name']
        app.update(category=category[n], board='games' if category[n] == 'Games' else 'apps',
                   favorite=n in names[:6], recent=names[3:9].index(n) if n in names[3:9] else -1)
        app.setdefault('target', f"demo:{app['id']}")
    import winjet_feeds
    winjet_feeds.disk_feed = lambda *a, **k: [{'drive': 'C:', 'label': 'System', 'usedGb': 186, 'totalGb': 476, 'freeGb': 290,
                                               'percent': 39, 'ratio': .39}]
    from datetime import date, timedelta
    forecast = {'current': {'temperature_2m': 8, 'apparent_temperature': 6, 'weather_code': 2},
                'daily': {'time': [(date.today() + timedelta(i)).isoformat() for i in range(7)], 'weather_code': [2, 3, 61, 1, 0, 2, 3],
                          'temperature_2m_max': [9, 8, 7, 10, 11, 9, 8], 'temperature_2m_min': [3, 2, 4, 3, 5, 4, 2]}}
    winjet_feeds.compute_weather = lambda *a, **k: winjet_feeds.weather_payload(forecast, 'Demo City', 'city', 'en')
    import search
    walls = [{'path': fond(n, 640, 360).as_posix(), 'name': n.capitalize(), 'origin': 'user', 'id': n,
              'url': fond(n, 640, 360).as_uri(), 'thumb': ''} for n in WALLS]
    search._walls = walls
    search.wallpaper_scan = lambda: walls

    rep = {'root': str(root), 'scenes': {}, 'absent': {}, 'qml': [], 'times': {}}
    started = time.perf_counter()

    def finish(code=0):
        foreign = [m.__file__ for m in list(sys.modules.values())
                   if False]
        rep['imports_hors_copie'] = foreign
        rep['modules_copie'] = sum(1 for m in list(sys.modules.values())
                                   if str(getattr(m, '__file__', '') or '').startswith(str(front)))
        rep['qml'] = list(dict.fromkeys(x for x in f.QML_ISSUES if not any(
            s in x for s in ('plugin does not support', 'QFontDatabase', 'OpenThemeData'))))[:15]
        rep['api'] = str(api[0])
        rep['times']['total'] = round(time.perf_counter() - started, 1)
        Path(job['report']).write_text(json.dumps(rep, ensure_ascii=False, indent=1), encoding='utf-8')
        # sans déchargement des DLL : évite le plantage de shiboken en sortie
        ctypes.windll.kernel32.TerminateProcess(ctypes.c_void_p(-1), code)

    api = [None]
    original_load = f.QQmlApplicationEngine.load

    def load(engine, url):
        original_load(engine, url)
        b = engine.rootContext().contextProperty('Bridge')
        app = QApplication.instance()

        def title(w):
            return w.title() or ''

        def find(obj_name):
            stack = [b.dock.contentItem()]
            while stack:
                item = stack.pop()
                if item.objectName() == obj_name:
                    return item
                stack += item.childItems()
            return None

        def hover(window, item):
            p = item.mapToScene(QPointF(item.width() / 2, item.height() / 2))
            for dx in (-3, 0):
                q = p + QPointF(dx, 0)
                app.sendEvent(window, QMouseEvent(QEvent.MouseMove, q, window.mapToGlobal(q), Qt.NoButton, Qt.NoButton,
                                                  Qt.NoModifier))

        def windows():
            def rank(w):
                if title(w).startswith('Winlestia · Cadre'):
                    return 0
                for i, ref in enumerate((b.top, b.dock, b.social_win, b.bookmarks_win), 1):
                    if w == ref:
                        return i
                return 9
            seen = [w for w in app.allWindows() if w.isVisible() and hasattr(w, 'grabWindow') and w.width() > 4 and w.height() > 4]
            return sorted(seen, key=rank)

        def compose():
            canvas = wall.copy()
            scene = b.surface_scene
            if b.glassEnabled and not b.reducedEffects and getattr(b, 'glassStyle', 'actuel') == 'actuel':
                # Verre : flou gaussien (écart-type 8) du fond à l'opacité « material » = glassOpacity x 0,25.
                mask = QImage(W, H, QImage.Format_RGBA8888)
                mask.fill(QColor(0, 0, 0, 0))
                painter = QPainter(mask)
                painter.setRenderHint(QPainter.Antialiasing)
                for path in scene.paths.values():
                    painter.fillPath(path, QColor(255, 255, 255, 255))
                painter.end()
                alpha = Image.frombytes('RGBA', (W, H), bytes(mask.constBits()), 'raw', 'RGBA', mask.bytesPerLine()).getchannel('A')
                material = b.glassOpacity * .25
                alpha = alpha.point(lambda a: round(a * material))
                canvas.paste(wall.filter(ImageFilter.GaussianBlur(8)), (0, 0), alpha)
            boxes = {}
            for w in windows():
                img = w.grabWindow()
                if img.isNull():
                    continue
                img = img.convertToFormat(QImage.Format_RGBA8888)
                layer = Image.frombytes('RGBA', (img.width(), img.height()), bytes(img.constBits()), 'raw', 'RGBA',
                                        img.bytesPerLine())
                if w.opacity() < 1:
                    layer.putalpha(layer.getchannel('A').point(lambda a: round(a * w.opacity())))
                bbox = layer.getchannel('A').point(lambda a: 255 if a > 8 else 0).getbbox()
                if not bbox:
                    continue
                full = Image.new('RGBA', (W, H))
                wx, wy = round(w.x() * S), round(w.y() * S)
                full.paste(layer, (wx, wy))
                canvas = Image.alpha_composite(canvas, full)
                key = 'cadre' if title(w).startswith('Winlestia · Cadre') else 'top' if w == b.top else 'dock' if w == b.dock \
                    else 'social' if w == b.social_win else 'signets' if w == b.bookmarks_win \
                    else 'pilule' if w == b.pill_win else 'popup'
                if key == 'popup':
                    rep.setdefault('popups', {})[w.metaObject().className()] = [w.x(), w.y(), w.width(), w.height()]
                box = (wx + bbox[0], wy + bbox[1], wx + bbox[2], wy + bbox[3])
                old = boxes.get(key)
                boxes[key] = box if not old else (min(old[0], box[0]), min(old[1], box[1]), max(old[2], box[2]), max(old[3], box[3]))
            return canvas.convert('RGB'), boxes

        def around(boxes, keys, mx, my):
            found = [boxes[k] for k in keys if k in boxes]
            if not found:
                return None
            return (max(0, min(b_[0] for b_ in found) - mx), max(0, min(b_[1] for b_ in found) - my),
                    min(W, max(b_[2] for b_ in found) + mx), min(H, max(b_[3] for b_ in found) + my))

        def nav(mode, query=None):
            def run():
                b.navigate(mode)
                if query is not None:
                    QTimer.singleShot(500, lambda: b.prefillPalette(query))
            return run

        def dock_up():
            b.shellEvent.emit('dock')

        def dock_hover():
            dock_up()
            item = find('dock-app-a3')
            if item:
                QTimer.singleShot(700, lambda: hover(b.dock, find('dock-app-a3')))
            else:
                rep['absent']['dock'] = 'icône de survol introuvable'

        def menu():
            dock_up()

            def open_menu():
                m = next(x for x in b.dock.findChildren(QObject)
                         if x.metaObject().indexOfMethod('openAt(QVariant,QVariant,QVariant,QVariant)') >= 0)
                item = find('dock-app-a1')
                p = item.mapToGlobal(QPointF(item.width() / 2, 0))
                m.openAt('app', apps[1], p.x(), b.dock.y())
            QTimer.singleShot(700, open_menu)

        def rails():
            b.shellEvent.emit('socialPeek')
            b.shellEvent.emit('bookmarksPeek')
            dock_up()

        def tooltip():
            dock_up()
            QTimer.singleShot(700, lambda: hover(b.dock, find('dockRecycle')))

        # nom -> (action, attente ms, fenêtres à cadrer, marges) ; marges None = écran entier
        table = {
            'bureau': (lambda: (rails(), nav('dashboard')()), 2200, None),
            'dock': (dock_hover, 2000, (('dock', 'popup'), 40, 50)),
            'menu': (menu, 4500, (('popup', 'dock'), 60, 40)),
            'lateral': (rails, 2000, None),
            'haut': (nav('dashboard'), 2200, (('top',), 140, 60)),
            'recherche': (lambda: palette('cal')(), 2800, (('top',), 140, 60)),
            'reglages': (nav('settings'), 3000, (('top',), 140, 60)),
            'controle': (nav('controls'), 2500, (('top',), 140, 60)),
            'infobulle': (tooltip, 2600, (('popup', 'dock'), 80, 60)),
        }
        def palette(text, after=None):
            def run():
                b.navigate('palette')
                QTimer.singleShot(500, lambda: b.prefillPalette(text))
                if after:
                    QTimer.singleShot(1200, after)
            return run

        def files():
            b._file_timer.stop()
            b._file_items = [{'id': f'file:{i}', 'index': i, 'gen': 0, 'name': n, 'comment': 'C:\\Exemple\\Documents\\' + n,
                              'icon': 'draft', 'kind': 'file'}
                             for i, n in enumerate(['rapport.docx', 'rapport-annuel.pdf', 'rapports.xlsx'])]
            b._file_status = 'ok'
            b.fileChanged.emit()

        def sub(page):
            def run():
                b.navigate('controls')
                QTimer.singleShot(700, lambda: b.top.setProperty('controlsPage', page))
            return run

        def overview():
            b.shellEvent.emit('overview')
            QTimer.singleShot(600, lambda: b.overview.receive([
                {'hwnd': 100 + i, 'iconId': f'a{i}', 'title': f'{names[i]} — sample document', 'app': names[i],
                 'minimized': i == 3, 'width': 1600, 'height': 900, 'desktop': 0, 'active': i == 1} for i in range(5)]))

        def link():
            b.update_state({'state': dict(STATE, link={'enabled': True, 'incoming': {
                'state': 'request', 'requestId': 'r1', 'deviceId': 'd1', 'name': 'Alex’s phone', 'deviceType': 'phone',
                'fileCount': 2, 'total': 4200000,
                'fileList': [{'name': 'photo.jpg', 'size': 2100000}, {'name': 'notes.pdf', 'size': 2100000}]}})})

        for key, mode in (('media', 'media'), ('perf', 'performance'), ('espaces', 'access'), ('set_docks', 'settings:docks'),
                          ('set_media', 'settings:media'), ('set_link', 'settings:link'), ('audio', 'audio'), ('mixer', 'mixer'),
                          ('presse', 'clipboard'), ('capture', 'capture'), ('outils', 'tools')):
            table[key] = (nav(mode), 3000, (('top',), 60, 220 if key in ('perf', 'media') else 40))
        for page, key in (('wifi', 'wifi'), ('bluetooth', 'bluetooth'), ('sound', 'son')):
            table[key] = (sub(page), 3000, (('top',), 60, 40))
        def widgets():
            boxes = [('calendrier', 466, 70, 352, 352), ('meteo', 90, 70, 352, 168),
                     ('systeme', 842, 70, 352, 352), ('stockage', 1218, 70, 352, 168),
                     ('notes', 90, 254, 352, 352)]
            screen = app.primaryScreen().name()
            key = f'{screen}|{round(W / S)}x{round(H / S)}'
                      'geometry': {'screen': key, 'x': x, 'y': y, 'w': w_, 'h': h_,
                                   'nx': x * S / W, 'ny': y * S / H}}
                'state': {},
                      'geometry': {'screen': key, 'x': x, 'y': y, 'w': w_, 'h': h_, 'nx': x * S / W, 'ny': y * S / H}}
                     for n, x, y, w_, h_ in boxes]
            data = {'w-systeme': {}, 'w-stockage': {}}
            b.update_state({'state': dict(STATE, winjets={'editMode': False, 'packages': packages, 'instances': items, 'data': data})})

            def fill():
                feeds = b.winjets.feeds
                feeds._poll_disk()
                for key in ('Demo City', ''):
                    feeds._weather[key] = winjet_feeds.compute_weather()
                feeds._bump()
            QTimer.singleShot(1500, fill)

        def lock():
            small = wall.convert('RGBA').resize((W // 4, H // 4)).filter(ImageFilter.GaussianBlur(10))
            shot = QImage(small.tobytes(), small.width, small.height, QImage.Format_RGBA8888).copy()
            b.lockshots.shots = {str(i): shot for i in range(2)}
            b.lockshots.seq += 1
            b.lockshots.capture = lambda *a: None
            b.update_state({'state': dict(STATE, lock={'locked': True, 'failures': 0})})
            QTimer.singleShot(400, b.lockChanged.emit)
            QTimer.singleShot(900, lambda: [w.hide() for w in app.allWindows() if w.isVisible() and w.width() < 200 and w.x() > W / S / 2
                                            and w.y() > H / S / 2])

        def glass_rows():
            b.navigate('settings')
            QTimer.singleShot(1200, lambda: b.navigate('settings:personalisation'))

            def scroll():
                stack = [b.top.contentItem()]
                while stack:
                    item = stack.pop()
                    stack += item.childItems()
                    if item.objectName().startswith('glassStyle-'):
                        flick = item.parentItem()
                        while flick is not None and not flick.inherits('QQuickFlickable'):
                            flick = flick.parentItem()
                        y = item.mapToItem(flick.property('contentItem'), QPointF(0, 0)).y()
                        flick.setProperty('contentY', max(0, y - flick.height() * .55))
                        return
                rep['absent']['set_glass'] = 'glass style row not found'
            QTimer.singleShot(2800, scroll)

        table['set_glass'] = (glass_rows, 5000, (('top',), 60, 40))
        table['winjets'] = (widgets, 4000, None)
        table['lock'] = (lock, 3500, None)
        table['espace'] = (nav('workspace:apps'), 3500, (('top',), 60, 40))
        table['set_theme'] = (nav('settings:personalisation'), 3200, (('top',), 60, 40))
        table['palette_vide'] = (palette(''), 3000, (('top',), 140, 60))
        table['fichiers'] = (palette('>file rapport', files), 3200, (('top',), 60, 40))
        table['emojis'] = (palette('>emoji '), 3000, (('top',), 60, 40))
        table['fonds'] = (palette('>wallpaper '), 3500, (('top',), 60, 40))
        table['vue'] = (overview, 2500, None)
        table['fondsplein'] = (lambda: b.shellEvent.emit('wallpaper-switcher'), 3500, None)
        table['lien'] = (link, 2500, (('popup',), 40, 40))
        opened = set()
        queue = list(job['scenes'])

        def reset():
            b.closePanel()
            for event in list(opened):
                b.shellEvent.emit(event)
                opened.discard(event)
            b.update_state({'state': STATE})
            for w in app.allWindows():
                if w.isVisible() and w not in (b.top, b.dock,
                    b.social_win, b.bookmarks_win) and w.metaObject().className().startswith('DockMenu'):
                    w.hide()
            app.sendEvent(b.dock, QEvent(QEvent.Leave))
            b.shellEvent.emit('dockHide')

        def export(target):
            import shutil
            import bridge_glass
            target.mkdir(parents=True, exist_ok=True)
            tone = 'sombre' if b.dark else 'clair'
            shell = json.loads(Path(bridge_glass.SHELL_FILE).read_text(encoding='utf-8'))
            for i, screen in enumerate(shell.get('screens', [])):
                copy = target / f'blur-{tone}-{i}.png'
                shutil.copyfile(screen['png'], copy)
                screen['png'] = copy.as_posix()
            (target / f'shell-{tone}.json').write_text(json.dumps(shell), encoding='utf-8')
            palette_ = {k: v for k, v in b.adaptivePalette.items() if isinstance(v, str)}
            (target / f'palette-{tone}.json').write_text(json.dumps({'mode': 'auto', 'palette': palette_}), encoding='utf-8')

        def step():
            if not queue:
                if job.get('export'):
                    export(Path(job['export']))
                finish()
            name = queue.pop(0)
            reset()
            if name in ('vue', 'fondsplein'):
                opened.add('overview' if name == 'vue' else 'wallpaper-switcher')

            def act():
                t0 = time.perf_counter()
                action, wait, crop = table[name]
                try:
                    action()
                except Exception as error:
                    rep['absent'][name] = repr(error)[:200]
                    QTimer.singleShot(0, step)
                    return

                def grab():
                    try:
                        api[0] = b.dock.rendererInterface().graphicsApi()
                        image, boxes = compose()
                        missing = None
                        if name in ('menu', 'infobulle') and 'popup' not in boxes:
                            missing = 'fenêtre popup absente'
                        elif name in ('haut', 'recherche', 'reglages', 'controle') and 'top' not in boxes:
                            missing = 'panneau du haut absent'
                        elif name == 'dock' and 'dock' not in boxes:
                            missing = 'dock absent'
                        if missing:
                            rep['absent'][name] = missing
                        else:
                            if crop:
                                image = image.crop(around(boxes, *crop))
                            image.save(out / f'{name}.png')
                            rep['scenes'][name] = {'fenetres': {k: list(v) for k, v in boxes.items()},
                                                   's': round(time.perf_counter() - t0, 1)}
                    except Exception as error:
                        rep['absent'][name] = repr(error)[:200]
                    step()

                QTimer.singleShot(wait, grab)

            QTimer.singleShot(900, act)

        def start():
            b.pointer.stop()
            b._weather = {'temperature': '8°C', 'description': 'Partly cloudy', 'icon': 'partly_cloudy_day'}
            b.weather_at = time.monotonic()
            b.notify('weatherChanged')
            b.action = lambda *a, **k: None
            b.walltheme.update = lambda *a, **k: None
            b.walltheme.for_screen = lambda name: theme
            b.update_state({'state': STATE, 'bookmarksItems': {'items': bookmarks, 'version': 1}})
            b.theme_ready()
            rep['verre'] = {'style': b.glassStyle, 'fonds': b.glassBackdrops, 'glassOpacity': b.glassOpacity,
                'glassTintOpacity': round(b.glassTintOpacity, 3),
                            'dark': b.dark, 'uiScale': b.uiScale}
            rep['times']['demarrage'] = round(time.perf_counter() - started, 1)
            QTimer.singleShot(1500, step)

        QTimer.singleShot(1800, start)

    f.QQmlApplicationEngine.load = load
    sys.argv = ['frontend.py', '--preview', '--pipe', f'WinlestiaBanc{os.getpid()}']
    code = f.main()
    rep['absent']['demarrage'] = f'main() a rendu {code} : {f.QML_ISSUES[:5]}'
    finish(1)


# ---------------------------------------------------------------- processus parent
def run_hidden(args, env, log, timeout):
    """Lance `args` sur un bureau Win32 neuf, jamais affiché : ses fenêtres ne peuvent ni apparaître ni prendre le clavier."""
    user, kernel = ctypes.WinDLL('user32', use_last_error=True), ctypes.WinDLL('kernel32', use_last_error=True)
    user.CreateDesktopW.restype = wt.HANDLE
    user.CloseDesktop.argtypes = [wt.HANDLE]
    name = f'WinlestiaBanc{os.getpid()}'
    desktop = user.CreateDesktopW(name, None, None, 0, 0x10000000, None)
    if not desktop:
        raise ctypes.WinError(ctypes.get_last_error())

    class STARTUPINFO(ctypes.Structure):
        _fields_ = [('cb', wt.DWORD), ('lpReserved', wt.LPWSTR), ('lpDesktop', wt.LPWSTR), ('lpTitle', wt.LPWSTR),
                    ('dwX', wt.DWORD), ('dwY', wt.DWORD), ('dwXSize', wt.DWORD), ('dwYSize', wt.DWORD),
                    ('dwXCountChars', wt.DWORD), ('dwYCountChars', wt.DWORD), ('dwFillAttribute', wt.DWORD),
                    ('dwFlags', wt.DWORD), ('wShowWindow', wt.WORD), ('cbReserved2', wt.WORD),
                    ('lpReserved2', ctypes.c_void_p), ('hStdInput', wt.HANDLE), ('hStdOutput', wt.HANDLE),
                    ('hStdError', wt.HANDLE)]

    class PROCESS_INFORMATION(ctypes.Structure):
        _fields_ = [('hProcess', wt.HANDLE), ('hThread', wt.HANDLE), ('dwProcessId', wt.DWORD), ('dwThreadId', wt.DWORD)]

    import msvcrt

    with open(log, 'wb') as stream:
        handle = msvcrt.get_osfhandle(stream.fileno())
        os.set_handle_inheritable(handle, True)
        si = STARTUPINFO()
        si.cb = ctypes.sizeof(si)
        si.lpDesktop = 'winsta0\\' + name
        si.dwFlags = 0x100  # STARTF_USESTDHANDLES
        si.hStdOutput = si.hStdError = handle
        pi = PROCESS_INFORMATION()
        block = ctypes.create_unicode_buffer(''.join(f'{k}={v}\0' for k, v in env.items()) + '\0')
        ok = kernel.CreateProcessW(None, ctypes.create_unicode_buffer(subprocess.list2cmdline(args)), None, None, True,
                                   0x08000000 | 0x400, block, None, ctypes.byref(si), ctypes.byref(pi))
        if not ok:
            raise ctypes.WinError(ctypes.get_last_error())
        kernel.WaitForSingleObject.argtypes = [wt.HANDLE, wt.DWORD]
        if kernel.WaitForSingleObject(pi.hProcess, timeout * 1000):
            kernel.TerminateProcess(wt.HANDLE(pi.hProcess), 3)
        kernel.CloseHandle(wt.HANDLE(pi.hProcess))
        kernel.CloseHandle(wt.HANDLE(pi.hThread))
    user.CloseDesktop(desktop)


def render(args):
    w, h = map(int, args.size.split('x'))
    failures = 0
    for name in args.wall.split(','):
        fond(name, w, h)
        for n in WALLS:
            fond(n, 640, 360)
        out = Path(args.out).resolve() / f'{name}-{args.style}'
        out.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='wl-render-', ignore_cleanup_errors=True) as temp:
            job = Path(temp) / 'job.json'
            report = out / 'report.json'
            report.unlink(missing_ok=True)
            job.write_text(json.dumps({'root': str(REPO), 'out': str(out), 'w': w, 'h': h, 'fond': name, 'theme': args.theme,
                                       'scale': args.scale, 'export': args.export, 'scenes': args.scene.split(','),
                                       'report': str(report)}), encoding='utf-8')
            env = dict(os.environ, LOCALAPPDATA=temp, APPDATA=temp, USERPROFILE=temp, USERNAME='Alex',
                       WINLESTIA_DATA_DIR=str(Path(temp) / 'data'), WINLESTIA_GLASS_STYLE=args.style,
                       QSG_RHI_BACKEND='d3d11', QT_QPA_PLATFORM='windows', QT_ENABLE_HIGHDPI_SCALING='0',
                       WINLESTIA_NO_WARMRENDER='1', PYTHONDONTWRITEBYTECODE='1', PYTHONUTF8='1')
            if args.scale != 1:
                env.update(QT_ENABLE_HIGHDPI_SCALING='1', QT_SCALE_FACTOR=str(args.scale))
            env.pop('QT_QUICK_BACKEND', None)
            env.pop('PYTHONPATH', None)
            Path(env['WINLESTIA_DATA_DIR']).mkdir()
            run_hidden([sys.executable, '-B', str(Path(__file__).resolve()), '--child', str(job)], env, out / 'log.txt', 280)
        if not report.exists():
            print(f'{name}: FAILED (see {out / "log.txt"})')
            failures += 1
            continue
        r = json.loads(report.read_text(encoding='utf-8'))
        failures += bool(r['absent'])
        print(f'{name}: {len(r["scenes"])} scenes ; missing={r["absent"]} ; glass={r.get("verre", {}).get("style")} ; qml={r["qml"][:4]}')
    return failures


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--out', required=True)
    p.add_argument('--scene', default='bureau,dock,menu,haut,recherche,controle')
    p.add_argument('--wall', default='aurora')
    p.add_argument('--style', default='profond')
    p.add_argument('--theme')
    p.add_argument('--size', default='2880x1620')
    p.add_argument('--scale', type=float, default=1.5)
    p.add_argument('--export', help='folder receiving the glass shell and palette used by render_files.py')
    sys.exit(render(p.parse_args()))


if __name__ == '__main__':
    if sys.argv[1:2] == ['--child']:
        child(sys.argv[2])
    else:
        main()
