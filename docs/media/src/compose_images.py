"""Turns the renders of render_shell.py (and render_files.py) into the README WebP images.

Usage: python docs/media/src/compose_images.py <renders dir> [--files <shots dir>] [name ...]
<renders dir> is the --out directory of render_shell.py, <shots dir> is <work>/run/shots of render_files.py. No name = every image whose sources exist.
"""
import io
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
DOCS = HERE.parents[1]
OUT = DOCS / 'illustrations'
FONT = HERE / 'fonts' / 'Rubik.ttf'
MAX_WIDTH, MAX_BYTES = 2000, 300 * 1024


def save(image, path):
    image = image.convert('RGB')
    if image.width > MAX_WIDTH:
        image = image.resize((MAX_WIDTH, round(image.height * MAX_WIDTH / image.width)), Image.LANCZOS)
    for quality in (92, 88, 84, 80, 74, 68, 60):
        data = io.BytesIO()
        image.save(data, 'WEBP', quality=quality, method=6)
        if data.tell() <= MAX_BYTES:
            break
    path.write_bytes(data.getvalue())
    print(f'{path.name} {image.width}x{image.height} {data.tell() // 1024} KB q{quality}')


def banner(desktop):
    """Title card over a real render of the desktop."""
    image = desktop.convert('RGB').resize((2000, 1125), Image.LANCZOS).crop((0, 125, 2000, 1125)).convert('RGBA')
    shade = Image.new('RGBA', image.size, (0, 0, 0, 0))
    ImageDraw.Draw(shade).rounded_rectangle((500, 190, 1500, 740), 48, fill=(20, 12, 32, 190), outline=(231, 203, 251, 150), width=2)
    image.alpha_composite(shade)
    draw = ImageDraw.Draw(image)
    mark = Image.open(DOCS.parent / 'src/frontend/assets/winlestia-mark.png').convert('RGBA')
    mark.thumbnail((170, 170), Image.LANCZOS)
    image.alpha_composite(mark, (1000 - mark.width // 2, 235))
    for text, y, size, colour in (('Winlestia', 500, 150, '#ffffff'), ('A port of Caelestia for Windows 11', 625, 46, '#e9ddff'),
                                  ('Dashboard  \u00b7  Dock  \u00b7  Quick command  \u00b7  Open source', 692, 32, '#cdbbee')):
        draw.text((1000, y), text, font=ImageFont.truetype(str(FONT), size), fill=colour, anchor='mm')
    return image


def slideshow(images, path, hold=1800, fade=6):
    """Looping animation of full-screen renders with a short cross-fade."""
    stills = [image.convert('RGB').resize((960, 540), Image.LANCZOS) for image in images]
    frames, durations = [], []
    for i, still in enumerate(stills):
        frames.append(still)
        durations.append(hold)
        for step in range(1, fade):
            frames.append(Image.blend(still, stills[(i + 1) % len(stills)], step / fade))
            durations.append(70)
    frames[0].save(path, 'WEBP', save_all=True, append_images=frames[1:], duration=durations, loop=0, quality=80, method=4)
    print(f'{path.name} 960x540 {path.stat().st_size // 1024} KB {len(frames)} frames')


def grid(tiles, columns=2, gap=16, label_height=72, size=40):
    """tiles = [(label, image)], all the same size."""
    width, height = tiles[0][1].size
    rows = (len(tiles) + columns - 1) // columns
    canvas = Image.new('RGB', (columns * width + (columns + 1) * gap, rows * (height + label_height) + (rows + 1) * gap), '#17111f')
    draw = ImageDraw.Draw(canvas)
    font = ImageFont.truetype(str(FONT), size)
    for i, (label, image) in enumerate(tiles):
        x = gap + (i % columns) * (width + gap)
        y = gap + (i // columns) * (height + label_height + gap)
        draw.text((x + width // 2, y + label_height // 2), label, font=font, fill='#f1e9ff', anchor='mm')
        canvas.paste(image.convert('RGB'), (x, y + label_height))
    return canvas


def main():
    renders, names = Path(sys.argv[1]), sys.argv[2:]
    files = None
    if '--files' in names:
        at = names.index('--files')
        files = Path(names[at + 1])
        del names[at:at + 2]

    def shot(name):
        def build():
            if files is None:
                raise FileNotFoundError(2, 'no --files', name)
            return Image.open(files / f'{name}.png')
        return build

    def load(scene, wall='aurora', style='profond'):
        return Image.open(renders / f'{wall}-{style}' / f'{scene}.png')

    def single(scene):
        return lambda: load(scene)

    images = {
        'desktop': single('bureau'),
        'dock': single('dock'),
        'dock-menu': single('menu'),
        'dashboard': single('haut'),
        'settings-glass': single('set_glass'),
        'glass-styles': lambda: grid([(label, load('controle', style=style)) for label, style in
                                      (('Light', 'clair'), ('Frosted', 'givre'), ('Deep (default)', 'profond'),
                                       ('Classic', 'actuel'))]),
        'control-center': single('controle'),
        'search': single('recherche'),
        'your-space': single('espace'),
        'workspaces': single('espaces'),
        'lock-screen': single('lock'),
        'winjets': single('winjets'),
        'link': single('lien'),
        'media': single('media'),
        'performance': single('perf'),
        'tools': single('outils'),
        'wallpaper-switcher': single('fondsplein'),
        # Chaque fond est cadré sur le tableau de bord, pour que les couleurs qu'il donne restent lisibles.
        'palette': lambda: grid([(label, load('bureau', wall=wall).crop((850, 0, 2030, 775))) for label, wall in
                                 (('Aurora', 'aurora'), ('Teal', 'teal'), ('Warm', 'warm'))], columns=3, gap=32, label_height=110,
                                size=54),
        'banner': lambda: banner(load('lateral')),
        'files-light': shot('details-clair'),
        'files-preview': shot('details-apercu-sombre'),
        'files-dual-pane': shot('double-volet-sombre'),
        'files-menu': shot('menu-fond-sombre'),
    }
    OUT.mkdir(exist_ok=True)
    if not names or 'demo-preview' in names:
        slideshow([load('bureau'), load('winjets'), load('fondsplein'), load('bureau', wall='teal'), load('bureau', wall='warm'),
                   load('lock')], DOCS / 'media/demo-preview.webp')
    names = [n for n in names if n != 'demo-preview'] or ([None] if names else [])
    for name, build in images.items():
        if names and name not in names:
            continue
        try:
            image = build()
        except FileNotFoundError as error:
            print(f'{name}: missing render {Path(error.filename).name}')
            continue
        save(image, DOCS / 'media/banner.webp' if name == 'banner' else OUT / f'v2-{name}.webp')


if __name__ == '__main__':
    main()
