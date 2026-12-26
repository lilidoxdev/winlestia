"""Dessine les compagnons du dock en pixels : une planche par personnage, 12 images par rangée, sans lissage.

Rangées : personnage entier (36 x 36), tête seule (36 x 36), mains agrippées au bord du dock (36 x 16).

Chaque volume est éclairé depuis le haut à gauche puis ramené à une rampe de sept tons choisis à la main ; visages, mains et emblèmes
sont posés au pixel près. Sortie : src/frontend/assets/compagnons/<app>.png
Images : 0 calme, 1 clin, 2-5 travaille, 6-7 question, 8-9 content, 10-11 dort.
"""
from pathlib import Path
import sys
import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

N, S, FRAMES = 36, 8, 12
ZOOM = 8  # la planche est enregistree agrandie : le dock la reduit a la taille exacte voulue par l'ecran
HANDS = 16
OUT = Path(__file__).resolve().parents[1] / 'src/frontend/assets/compagnons'


def rgb(h):
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def ramp(text):
    return np.array([rgb(h) for h in text.split()], float)


# Du contour à l'éclat, avec un glissement de teinte (ombres froides, lumières chaudes).
R = {
    'codex': ramp('16206b 2338b0 2f55dc 4478f5 6a9dff 9cc4ff dcecff'),
    'claude': ramp('5a1d1c 8f3428 b84a35 d9694b ee8a68 fbb08f ffe0cc'),
    'opencode': ramp('34364a 5d6078 8688a0 aeb0c4 d0d2de eaebf2 ffffff'),
    'antigravity': ramp('06382f 0b5b47 118058 24ab62 55d06c 9aec82 e2ffc0'),
    'cursor': ramp('1b1b2a 32323f 4a4a59 666675 868694 aaaab6 dcdce4'),
    'copilot': ramp('2a1668 4427a8 6a3bdc 8d5cf4 b184ff d3b2ff f4e6ff'),
    'copilot2': ramp('17246f 2440b8 3462ea 4f8bff 7db1ff b0d4ff e6f3ff'),
    'copilot3': ramp('5a1660 93298e c544b4 ea6acb ff94da ffc0e8 ffeaf8'),
    'grok': ramp('3a3f58 6e7590 9aa1b8 c2c8d8 e0e4ee f3f5fa ffffff'),
    'metal': ramp('262838 484b60 6d7088 9598ae bcbecf dcdee8 ffffff'),
}
SCREEN = {  # cadre, fond, reflet, lueur, trait
    'codex': ('0d1550', '0a0f33', '1a2560', '1d5f8f', '66f0ff'),
    'claude': ('3a0f12', '230a0e', '43191b', '8a5540', 'ffe3bd'),
    'opencode': ('2a2c3c', '0b0d14', '20232f', '5b6070', 'ffffff'),
    'antigravity': ('053029', '05201f', '0e3d37', '2f7f3f', 'c6ff62'),
    'cursor': ('101018', '08080e', '1f1f2b', '7a6a50', 'ffe8c4'),
    'copilot': ('1a1560', '090b28', '1c2055', '1f6a94', '74eaff'),
    'grok': ('2c3044', '08090f', '1e212e', '5a6072', 'ffffff'),
}


def canvas():
    im = Image.new('L', (N * S, N * S))
    return im, ImageDraw.Draw(im)


def ell(d, x0, y0, x1, y1):
    d.ellipse([x0 * S, y0 * S, x1 * S - 1, y1 * S - 1], fill=255)


def box(d, x0, y0, x1, y1, r=0):
    d.rounded_rectangle([x0 * S, y0 * S, x1 * S - 1, y1 * S - 1], r * S, fill=255)


def poly(d, pts):
    d.polygon([(x * S, y * S) for x, y in pts], fill=255)


def volume(im, depth=5.0, bias=0.0, soft=1.0):
    """Masque et tons (1 à 6) d'un volume bombé : hauteur tirée de la distance au bord."""
    m = np.asarray(im) > 127
    dist = np.minimum(ndimage.distance_transform_edt(m) / S, depth) / depth
    h = np.sqrt(np.clip(1 - (1 - dist) ** 2, 0, 1)) * depth
    h = ndimage.gaussian_filter(h, soft * S * .6)
    gy, gx = np.gradient(h, 1 / S)
    n = np.stack([-gx, -gy, np.ones_like(gx)], -1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    light = np.array([-.5, -.68, .54])
    lum = n @ (light / np.linalg.norm(light))

    def down(a):
        return a.reshape(N, S, N, S).mean((1, 3))

    cover = down(m.astype(float))
    lum = down(np.where(m, lum, 0)) / np.maximum(cover, 1e-6) + bias
    tone = np.digitize(lum, [.02, .3, .55, .8, .955]) + 1
    return cover >= .5, tone


class Sprite:
    def __init__(self):
        self.p = np.zeros((N, N, 4), np.uint8)

    def put(self, mask, tone, table, outline=True):
        inner = ndimage.binary_erosion(mask, border_value=0)
        idx = np.where(inner | (not outline), tone, 0)
        # Contour allégé du côté de la lumière : il prend le deuxième ton au lieu du plus sombre.
        lit = np.zeros_like(mask)
        lit[:, :] = np.add.outer(np.arange(N), np.arange(N)) < self.centre(mask) - 3
        idx = np.where(mask & ~inner & lit & bool(outline), 1, idx)
        self.p[mask, :3] = table[idx][mask] if table.ndim == 2 else table[np.arange(N)[None, :].repeat(N, 0), idx][mask]
        self.p[mask, 3] = 255

    @staticmethod
    def centre(mask):
        ys, xs = np.nonzero(mask)
        return ys.mean() + xs.mean() if len(ys) else 0

    def dot(self, x, y, c):
        if 0 <= x < N and 0 <= y < N:
            self.p[y, x] = (*(rgb(c) if isinstance(c, str) else [int(v) for v in c]), 255)

    def art(self, x, y, rows, colors):
        for j, row in enumerate(rows):
            for i, ch in enumerate(row):
                if ch in colors:
                    self.dot(x + i, y + j, colors[ch])


def head(app, s, dy):
    """Forme de tête propre à chaque application. Renvoie la position de l'écran."""
    c = R[app]
    im, d = canvas()
    if app == 'codex':
        lobes = [(3, 10, 14, 21), (22, 10, 33, 21), (5, 4, 17, 16), (12, 1, 25, 14), (20, 4, 32, 16), (7, 12, 29, 24)]
        # Chaque lobe est ombré à part : la silhouette reste celle d'un nuage.
        for b in lobes:
            q, e = canvas()
            ell(e, b[0], b[1] + dy, b[2], b[3] + dy)
            s.put(*volume(q, 5.5), c, outline=False)
            ell(d, b[0], b[1] + dy, b[2], b[3] + dy)
        m, _ = volume(im)
        rim(s, m, c)
    elif app == 'claude':
        for k in range(12):
            if k == 6:
                continue
            a = np.radians(k * 30 - 90)
            q, e = canvas()
            for t in np.linspace(6, 13, 16):
                x, y = 18 + np.cos(a) * t * 1.1, 13 + np.sin(a) * t * .86 + dy
                r = 2.2 if t > 12 else 1.7
                ell(e, x - r, y - r, x + r, y + r)
            s.put(*volume(q, 2.3, .02, .5), c)
        ell(d, 7, 3.5 + dy, 29, 22.5 + dy)
        s.put(*volume(im, 6), c, outline=False)
    elif app == 'opencode':
        q, e = canvas()
        box(e, 17, 2 + dy, 19, 6 + dy)
        s.put(*volume(q, 1), R['metal'], outline=False)
        q, e = canvas()
        box(e, 15, 0 + dy, 21, 4 + dy, .6)
        s.put(*volume(q, 2), R['metal'])
        for x in (3, 29):
            q, e = canvas()
            box(e, x, 10 + dy, x + 4, 18 + dy, .5)
            s.put(*volume(q, 2), R['metal'])
        for b in ((8, 4, 28, 23), (6, 6, 30, 21)):
            box(d, b[0], b[1] + dy, b[2], b[3] + dy)
        s.put(*volume(im, 3.2, .03, .4), c)
    elif app == 'antigravity':
        poly(d, [(18, -.5 + dy), (21, 2 + dy), (25.5, 9 + dy), (30, 16.5 + dy), (34, 20.5 + dy), (33, 23 + dy), (26, 24 + dy),
                 (10, 24 + dy), (3, 23 + dy), (2, 20.5 + dy), (6, 16.5 + dy), (10.5, 9 + dy), (15, 2 + dy)])
        im = Image.fromarray(((ndimage.gaussian_filter(np.asarray(im).astype(float), 5)) > 127).astype(np.uint8) * 255)
        s.put(*volume(im, 6.5), c)
    elif app == 'cursor':
        poly(d, [(18, .5 + dy), (31, 6.5 + dy), (31, 18.5 + dy), (18, 24.5 + dy), (5, 18.5 + dy), (5, 6.5 + dy)])
        s.put(*volume(im, 3.6, 0, .5), c)
    elif app == 'copilot':
        ell(d, 5, 2 + dy, 31, 25 + dy)
        box(d, 5, 11 + dy, 31, 23 + dy, 6)
        table = np.empty((N, 7, 3))
        for x in range(N):
            table[x] = R['copilot2'] if x < 11 else R['copilot3'] if x > 26 else c
        # Passage d'une teinte à l'autre en trame, comme sur une vraie palette limitée.
        mask, tone = volume(im, 6.5)
        s.put(mask, tone, table)
        for y in range(N):
            for x, other in ((11, 'copilot2'), (12, 'copilot2'), (26, 'copilot3'), (25, 'copilot3')):
                if mask[y, x] and (x + y) % 2 == 0:
                    s.p[y, x, :3] = R[other][tone[y, x]]
    elif app == 'grok':
        ell(d, 7, 1 + dy, 29, 23 + dy)
        s.put(*volume(im, 8), c)
    x, y, w, h = 9, {'antigravity': 11, 'claude': 8, 'grok': 8}.get(app, 9), 18, 11
    return x, y + dy, w, h


def rim(s, mask, c):
    inner = ndimage.binary_erosion(mask)
    edge = mask & ~inner
    lit = np.add.outer(np.arange(N), np.arange(N)) < Sprite.centre(mask) - 3
    s.p[edge, :3] = np.where(lit[..., None], c[1], c[0])[edge]


def screen(app, s, at):
    x, y, w, h = at
    frame, glass, sheen, _, _ = SCREEN[app]
    c = R['copilot2' if app == 'copilot' else app]
    cut = 1 if app == 'opencode' else 2

    def inside(i, j, grow=0):
        cx, cy = min(i, w - 1 - i) + grow, min(j, h - 1 - j) + grow
        return cx >= 0 and cy >= 0 and cx + cy >= cut + (1 if grow else 0)

    for j in range(-1, h + 1):
        for i in range(-1, w + 1):
            if not inside(i, j):
                if inside(i, j, 1):
                    # Lèvre du cadre : claire en bas à droite, sombre en haut à gauche, l'écran paraît creusé.
                    s.dot(x + i, y + j, c[5] if i + j > (w + h) // 2 + 3 else c[1] if i + j < (w + h) // 2 - 3 else c[3])
            elif all(inside(i + p, j + q) for p, q in ((1, 0), (-1, 0), (0, 1), (0, -1))):
                s.dot(x + i, y + j, sheen if 4 <= i + j <= 6 or i + j == 8 else glass)
            else:
                s.dot(x + i, y + j, frame)


EYES = {  # œil gauche, œil droit (posés à trois pixels de l'axe)
    'codex': (['#..', '.#.', '..#', '.#.', '#..'], ['....', '....', '....', '....', '####']),
    'claude': (['##', '##', '##', '##'],) * 2,
    'opencode': (['###', '###', '###'],) * 2,
    'antigravity': (['.##.', '####', '####', '.##.'],) * 2,
    'cursor': (['#..', '.#.', '..#', '.#.', '#..'], ['..#', '.#.', '#..', '.#.', '..#']),
    'copilot': (['.##.', '#..#', '#..#', '.##.'],) * 2,
    'grok': (['##', '##', '##', '##'],) * 2,
}
HAPPY = (['.##.', '#..#'],) * 2
CLOSED = (['###'],) * 2
WIDE = (['.##.', '####', '####', '.##.'],) * 2


def face(app, s, at, mood, k):
    x, y, w, h = at
    glow, ink = SCREEN[app][3:]
    pen = {'#': ink}
    halo = '%02x%02x%02x' % tuple((3 * a + b) // 4 for a, b in zip(rgb(SCREEN[app][1]), rgb(ink)))

    def pair(eyes):
        for side, art in enumerate(eyes):
            aw, ah = len(art[0]), len(art)
            gap = 2 if aw == 4 else 3
            ex = 18 - gap - aw if side == 0 else 18 + gap
            ey = y + 2 + (4 - ah + 1) // 2
            # Halo d'un pixel sous le trait : l'écran éclaire vraiment.
            for j, row in enumerate(art):
                for i, ch in enumerate(row):
                    if ch == '#':
                        for a, b in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                            px, py = ex + i + a, ey + j + b
                            if x < px < x + w - 1 and y < py < y + h - 1 and tuple(s.p[py, px, :3]) != rgb(ink):
                                s.dot(px, py, halo)
            s.art(ex, ey, art, pen)

    smile = ['#..#', '.##.']
    if mood == 'calme':
        pair(EYES[app])
        if app == 'opencode':
            s.art(x + 7, y + 8, ['####'], pen)
        elif app != 'codex':
            s.art(x + 7, y + 7, smile, pen)
    elif mood == 'clin':
        pair(CLOSED)
        if app not in ('codex', 'opencode'):
            s.art(x + 7, y + 7, smile, pen)
    elif mood == 'travaille':
        # Lignes de code qui défilent : chacune a sa longueur et son retrait.
        lines = [(0, 7), (1, 5), (1, 8), (3, 5), (1, 4), (0, 9)]
        for r in range(3):
            a, b = lines[(r + k) % len(lines)]
            for i in range(b):
                s.dot(x + 3 + a + i, y + 2 + r * 2 + (h > 10), ink if i < 2 or r == 2 else glow)
            if r == 2:
                s.dot(x + 4 + a + b, y + 2 + r * 2 + (h > 10), ink if k % 2 else glow)
    elif mood == 'question':
        pair(WIDE)
        s.art(x + 8, y + 7, ['##', '##'], pen)
    elif mood == 'content':
        pair(HAPPY)
        s.art(x + 6, y + 6, ['######', '.####.'], pen)
    elif mood == 'dort':
        pair((['####'],) * 2)
        s.art(x + 8, y + 7 + k, ['##'], pen)


EMBLEM = {
    'codex': ['#...', '.#..', '#.##'], 'claude': ['#.#', '.#.', '#.#'], 'opencode': ['###', '#.#', '###'],
    'antigravity': ['.#.', '#.#', '#.#'], 'cursor': ['#..', '##.', '#.#'], 'copilot': ['##.##', '#.#.#', '##.##'],
    'grok': ['.##', '#.#', '##.'],
}


def body(app, s, dy, arms):
    """Petit corps rond, pieds et bras. `arms` : hauteur de chaque main (0 = le long du corps, 1 = clavier, 2 = levée)."""
    c = R[app]
    for x in (13, 19):
        if app == 'antigravity':
            break
        im, d = canvas()
        box(d, x, 32, x + 5, 36, 1.4)
        s.put(*volume(im, 2, -.08), c)
    if app == 'antigravity':
        for y, a, b, col in ((33, 14, 22, '55d06c'), (35, 16, 20, '24ab62')):
            for x in range(a, b):
                s.dot(x, y, col)
    im, d = canvas()
    ell(d, 11.4, 21 + dy, 24.6, 34 + dy)
    s.put(*volume(im, 5, -.05), c)
    for side, lift in enumerate(arms):
        im, d = canvas()
        out = -1 if side == 0 else 1
        cx = 18 + out * 6.6
        end = {0: (cx + out * 2.2, 30.4), 1: (cx + out * .4, 28.4), 2: (cx + out * 6.4, 21), 3: (cx + out * 7, 19.4)}[lift]
        for t in np.linspace(0, 1, 12):
            x, y = cx + (end[0] - cx) * t, 25.4 + (end[1] - 25.4) * t + dy
            r = 1.9 + .5 * t
            ell(d, x - r, y - r, x + r, y + r)
        s.put(*volume(im, 2.2, .02, .5), c)
    ink = '14161f' if app in ('opencode', 'grok') else 'ffffff'
    art = EMBLEM[app]
    s.art(18 - (len(art[0]) + 1) // 2, 27 + dy, art, {'#': ink})


def keyboard(app, s, k):
    glow, ink = SCREEN[app][3:]
    c = R['metal']
    for x in range(10, 26):
        s.dot(x, 31, c[5]), s.dot(x, 32, c[3]), s.dot(x, 33, c[2]), s.dot(x, 34, c[0])
    for x in range(11, 25, 2):
        s.dot(x, 32, c[1]), s.dot(x + 1, 33, c[1])
    for x in ((13, 21), (17, 23), (11, 19), (15, 24))[k % 4]:
        s.dot(x, 32, ink)


def extras(app, s, dy, front):
    if app == 'copilot':
        white, m = R['grok'], R['metal']
        if front:
            for x in (2, 29):
                im, d = canvas()
                box(d, x, 11 + dy, x + 5, 20 + dy, 2)
                s.put(*volume(im, 2.4), white)
        else:
            im, d = canvas()
            ell(d, 3, -.4 + dy, 33, 27 + dy)
            q = np.asarray(im).copy()
            im2, d2 = canvas()
            ell(d2, 5.2, 1.8 + dy, 30.8, 28 + dy)
            q[np.asarray(im2) > 0] = 0
            q[int((14 + dy) * S):] = 0
            mask, _ = volume(Image.fromarray(q))
            for y, x in zip(*np.nonzero(mask)):
                s.dot(x, y, white[5] if x + y < 24 else white[3])
    if app == 'grok':
        # Anneau en deux passes : l'arrière derrière la tête, l'avant sous le menton, d'un trait continu.
        for t in np.linspace(0, 2 * np.pi, 900):
            a = np.radians(-14)
            u, v = 17 * np.cos(t), 7.4 * np.sin(t)
            x, y = 18 + u * np.cos(a) - v * np.sin(a), 14.6 + dy + u * np.sin(a) + v * np.cos(a)
            if (v > 0) == front and 0 <= x < N and 0 <= y < N:
                s.dot(int(x), int(y), 'c9cfe6' if front and 6 < x < 15 else '7d84a3' if front else '4c5170')


def frame(app, mood, k):
    s = Sprite()
    dy = {'travaille': (0, 0, 1, 0)[k % 4], 'question': 0, 'content': (0, -1)[k % 2], 'dort': 1 + k % 2}.get(mood, 0)
    dy = max(dy, 0) if app in ('opencode', 'antigravity') else dy
    arms = {'travaille': ((1, 1),) * 4, 'question': ((0, 2), (0, 3)), 'content': ((2, 2), (3, 3))}.get(mood, ((0, 0),) * 4)[k]
    extras(app, s, dy, False)
    if mood in ('calme', 'clin', 'dort', 'travaille'):
        body(app, s, 0, arms)
        at = head(app, s, dy)
    else:
        body(app, s, 0, (0, 0))
        at = head(app, s, dy)
        # Les bras levés passent devant la tête.
        t = Sprite()
        body(app, t, 0, arms)
        keep = np.zeros((N, N), bool)
        for side, lift in enumerate(arms):
            if lift:
                keep[17:28, :11] |= side == 0
                keep[17:28, 25:] |= side == 1
        cut = keep & (t.p[..., 3] > 0)
        s.p[cut] = t.p[cut]
    screen(app, s, at)
    face(app, s, at, mood, k)
    extras(app, s, dy, True)
    if mood == 'travaille':
        keyboard(app, s, k)
    return s.p


def peek(app, mood, k):
    """La tête seule : le dock cache le menton."""
    s = Sprite()
    dy = 1 if mood == 'travaille' and k == 2 else 0
    extras(app, s, dy, False)
    at = head(app, s, dy)
    screen(app, s, at)
    face(app, s, at, mood, k)
    extras(app, s, dy, True)
    return s.p


def hands(app, mood, k):
    """Les mains, posées sur le bord du dock (bas de l'image) ; elles pianotent au travail et se lèvent pour appeler."""
    c = R[app]
    s = Sprite()
    # Hauteur de chaque main : 0 agrippée, 1-2 doigts qui pianotent, 3-4 levée.
    lifts = {'travaille': ((1, 0), (0, 0), (0, 1), (0, 0)),
        'question': ((0, 3), (0, 4)), 'content': ((3, 4), (4, 3))}.get(mood, ((0, 0),) * 2)[k]
    for side, lift in enumerate(lifts):
        im, d = canvas()
        if lift >= 3:
            cx, tip = (5, 3.4 if lift == 3 else 5) if side == 0 else (31, 3.4 if lift == 3 else 5)
            tip_x = cx + (0 if lift == 3 else -1.6 if side == 0 else 1.6)
            for t in np.linspace(0, 1, 14):
                x, y, r = cx + (tip_x - cx) * t, 17 + (tip - 17) * t, 1.9 + (1.1 if t > .85 else 0)
                ell(d, x - r, y - r, x + r, y + r)
            s.put(*volume(im, 2.4, .02, .5), c)
            continue
        x = 2 if side == 0 else 26
        box(d, x, 10 - lift, x + 8, 19, 2.6)
        s.put(*volume(im, 2.6, .06, .5), c)
        # Trois doigts repliés sur le bord.
        for fx in (x + 2, x + 5):
            for y in range(13 - lift, HANDS):
                s.dot(fx, y, c[1])
        for fx in (x + 1, x + 3, x + 6):
            s.dot(fx, 12 - lift, c[5])
    return s.p[:HANDS]


MOODS = [('calme', 0), ('clin', 0)] + [('travaille', k) for k in range(4)] + [('question', 0), ('question', 1), ('content', 0),
         ('content', 1), ('dort', 0), ('dort', 1)]


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for app in EYES:
        sheet = np.concatenate([np.concatenate([draw(app, *m) for m in MOODS], 1) for draw in (frame, peek, hands)])
        sheet = Image.fromarray(sheet, 'RGBA')
        sheet.resize((sheet.width * ZOOM, sheet.height * ZOOM), 0).save(OUT / f'{app}.png', optimize=True)
    if len(sys.argv) > 1:
        z, high = 5, 24
        proof = Image.new('RGB', (N * 7 * z + 70, (high + 3) * 7 * z), (44, 47, 62))
        for j, app in enumerate(EYES):
            sheet = Image.open(OUT / f'{app}.png')
            sheet = sheet.resize((sheet.width // ZOOM, sheet.height // ZOOM), 0)
            for i, (f, seen) in enumerate(((0, 18), (1, 18), (2, 19), (4, 19), (7, 22), (9, 22), (10, 16))):
                im = Image.new('RGBA', (N, high))
                im.alpha_composite(sheet.crop((f * N, N, f * N + N, N + seen)), (0, high - seen))
                im.alpha_composite(sheet.crop((f * N, 2 * N, f * N + N, 2 * N + HANDS)), (0, high - HANDS))
                big = im.resize((N * z, high * z), 0)
                proof.paste(big, (i * (N * z + 10), j * (high + 3) * z), big)
                proof.paste(im, (i * (N * z + 10), j * (high + 3) * z), im)
        proof.save(sys.argv[1])


if __name__ == '__main__':
    main()
