"""Rend la vue Alt+Tab (src/frontend/qml/AltTab.qml) avec des fenêtres fictives : python render_alttab.py <sortie.png>.

Le banc hors écran des tests donne la vue et l'emplacement de chaque miniature ; DWM étant simulé, les fenêtres sont posées ensuite."""
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
sys.path[:0] = [str(ROOT / 'tests'), str(HERE)]

import render_shell as shell  # noqa: E402

W, H = 2560, 1440
CSS = '''*{box-sizing:border-box;margin:0}body{width:1400px;height:760px;font:22px Rubik,"Segoe UI",sans-serif;overflow:hidden}
.bar{height:56px;display:flex;align-items:center;padding:0 24px;gap:12px;font-size:18px}
.row{height:18px;border-radius:9px;margin:20px 0}h1{font-size:54px;margin:24px 0 12px}p{line-height:1.6}'''


def lines(colours, widths):
    return ''.join(f'<div class="row" style="width:{w}%;background:{colours[i % len(colours)]}"></div>' for i, w in enumerate(widths))


PAGES = {
    'browser': '<body style="background:#fff;color:#20242c"><div class="bar" style="background:#e8edf5">'
               '<div style="background:#fff;border-radius:18px;padding:7px 24px;width:560px">example.org/lakes</div></div>'
               '<div style="height:330px;background:url(%WALL%) center/cover"></div><div style="padding:0 80px">'
               '<h1>Ten quiet lakes</h1><p>A walking guide for the first days of spring.</p>'
               + lines(['#dfe4ec'], [92, 85, 60]) + '</div>',
    'code': '<body style="background:#1c1f2b;color:#c8cfe0"><div class="bar" style="background:#262a39">garden.py</div>'
            '<div style="padding:12px 56px">' + lines(['#7aa2f7', '#9ece6a', '#bb9af7', '#5b6382'],
                                                    [30, 52, 44, 61, 25, 48, 70, 38, 55, 20, 46, 33, 58, 28, 40, 36, 22]) + '</div>',
    'music': '<body style="background:#17251f;color:#eef6f1"><div style="display:flex;gap:64px;padding:110px 100px;align-items:center">'
             '<div style="width:500px;height:500px;border-radius:28px;background:url(%WALL%) center/cover"></div>'
             '<div style="flex:1"><h1>Northern Lights</h1><p>The Demo Quartet</p>'
             + lines(['#4fd08b'], [70]) + lines(['#2c4339'], [90, 80, 86, 64]) + '</div></div>',
    'notes': '<body style="background:#fbf6e6;color:#3a3324"><div style="padding:50px 90px"><h1>Weekend</h1>'
             '<p>Water the plants</p><p>Call the bookshop</p><p>Bread, tea, lemons</p>'
             + lines(['#e6dcbd'], [88, 74, 82, 50, 78, 66]) + '</div>',
    'terminal': '<body style="background:#11131a;color:#b9f0c8;font:24px Consolas,monospace"><div style="padding:44px;line-height:1.7">'
                '&gt; build garden<br>checking sources<br>compiling 12 files<br>12 files done<br>&gt; _</div>',
}
WINDOWS = [('Lakes to visit', 'Browser', 'browser', 1), ('Studio', 'Files', None, 0), ('garden.py', 'Code editor', 'code', 2),
           ('Northern Lights', 'Music', 'music', 3), ('Weekend', 'Notes', 'notes', 6), ('garden', 'Terminal', 'terminal', 7)]
COLOURS = ['#e0a100', '#1a73e8', '#0a7e8c', '#1aa34a', '#5b5bd6', '#64707d', '#2f80ed', '#202830']


def page(name, wall):
    source, target = shell.CACHE / f'alttab-{name}.html', shell.CACHE / f'alttab-{name}.png'
    source.write_text(f'<meta charset="utf-8"><style>{CSS}</style>' + PAGES[name].replace('%WALL%', wall.as_uri()), encoding='utf-8')
    edge = next(p for p in (Path(f'C:/{d}/Microsoft/Edge/Application/msedge.exe') for d in ('Program Files (x86)', 'Program Files'))
                if p.exists())
    subprocess.run([str(edge), '--headless=new', '--disable-gpu', '--hide-scrollbars', '--allow-file-access-from-files',
                    '--window-size=1400,760', f'--user-data-dir={shell.CACHE / "edge"}', f'--screenshot={target}', source.as_uri()],
                   check=True, capture_output=True, timeout=120)
    return target


def icon(index):
    from PIL import Image, ImageDraw
    image = Image.new('RGBA', (128, 128))
    d = ImageDraw.Draw(image)
    d.rounded_rectangle([8, 8, 120, 120], 28, fill=COLOURS[index])
    if index % 4 == 0:
        d.ellipse([38, 38, 90, 90], fill='white')
    elif index % 4 == 1:
        d.polygon([(64, 30), (98, 94), (30, 94)], fill='white')
    elif index % 4 == 2:
        d.rectangle([38, 38, 90, 90], fill='white')
    else:
        for top in (38, 58, 78):
            d.rounded_rectangle([32, top, 96, top + 12], 6, fill='white')
    path = shell.CACHE / f'alttab-icon{index}.png'
    image.save(path)
    return str(path)


def main(out):
    import pytest
    import test_alttab_qml as bench
    from PIL import Image, ImageFilter
    from PySide6.QtCore import QUrl
    from PySide6.QtGui import QFontDatabase
    from PySide6.QtWidgets import QApplication

    wall = shell.fond('aurora', W, H)
    soft = shell.CACHE / 'alttab-wall.png'
    Image.open(wall).convert('RGB').filter(ImageFilter.GaussianBlur(70)).save(soft)
    shots = [ROOT / 'docs/illustrations/v2-files-preview.webp' if name is None else page(name, wall) for _, _, name, _ in WINDOWS]
    with pytest.MonkeyPatch.context() as patch:
        patch.setattr(bench.FakeDwm, 'DwmQueryThumbnailSourceSize',
                      lambda self, thumb, ref: (ref._obj.__setitem__(0, 1400), ref._obj.__setitem__(1, 760), 0)[-1])
        QApplication.instance() or QApplication([])
        for font in [*(ROOT / 'src/frontend').rglob('*.ttf'), Path('C:/Windows/Fonts/segoeui.ttf')]:
            QFontDatabase.addApplicationFont(str(font))
        bridge, window, dwm, _ = bench.build(W, H, patch)
        bridge._test_size = (W, H)
        bench.glassy(bridge, False, QUrl.fromLocalFile(str(soft)).toString())
        bridge._state['settings']['customPalette'] = {'background': '#140f1c', 'text': '#ece4f2', 'primary': '#dcb8fb'}
        bridge._state['icons'] = {f'a{i}': icon(i) for *_, i in WINDOWS}
        bridge.settingsChanged.emit()
        bridge.iconsChanged.emit()
        items = [{'hwnd': str(1000 + n), 'title': title, 'app': app, 'iconId': f'a{i}', 'w': 1400, 'h': 760, 'minimized': False}
                 for n, (title, app, _, i) in enumerate(WINDOWS)]
        bridge.altTab.update({'id': 1, 'open': True, 'index': 1, 'sticky': True, 'screen': '', 'items': items})
        bench.QTest.qWait(1500)
        grab = shell.CACHE / 'alttab-grab.png'
        window.grabWindow().save(str(grab))
        image = Image.open(grab).convert('RGB')
        for source, box in dwm.live.values():
            left, top, right, bottom = box
            index = int(getattr(source, 'value', source)) - 1000
            image.paste(Image.open(shots[index]).convert('RGB').resize((right - left, bottom - top), Image.LANCZOS), (left, top))
    image.save(out)


if __name__ == '__main__':
    main(sys.argv[1])
