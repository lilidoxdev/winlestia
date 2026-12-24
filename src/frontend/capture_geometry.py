# Python 3.12 / capture_geometry.py / Géométrie pure (sans Qt) des annotations de capture : bornes, poignées, déplacement,
# redimensionnement, tests de clic.
import math

HANDLES = ('nw', 'n', 'ne', 'e', 'se', 's', 'sw', 'w')
RECT_TYPES = ('rectangle', 'ellipse', 'pixelate', 'spotlight', 'text', 'step')
LINE_TYPES = ('line', 'arrow')
PATH_TYPES = ('pen', 'highlighter')
STROKED = ('rectangle', 'ellipse', 'spotlight', 'line', 'arrow', 'pen', 'highlighter')


def norm_rect(x0, y0, x1, y1):
    return (min(x0, x1), min(y0, y1), abs(x1 - x0), abs(y1 - y0))


def rect_contains(rect, x, y, pad=0.0):
    rx, ry, rw, rh = rect
    return rx - pad <= x <= rx + rw + pad and ry - pad <= y <= ry + rh + pad


def rect_handles(rect):
    x, y, w, h = rect
    cx, cy = x + w / 2, y + h / 2
    return {
        'nw': (x, y), 'n': (cx, y), 'ne': (x + w, y), 'e': (x + w, cy),
        'se': (x + w, y + h), 's': (cx, y + h), 'sw': (x, y + h), 'w': (x, cy),
    }


def resize_rect(rect, handle, px, py, keep_ratio=False):
    """Déplace la poignée vers (px, py) ; le côté ou coin opposé reste ancré. Le résultat est normalisé (retournement permis)."""
    x, y, w, h = rect
    x0, y0, x1, y1 = x, y, x + w, y + h
    if 'w' in handle:
        x0 = px
    if 'e' in handle:
        x1 = px
    if 'n' in handle:
        y0 = py
    if 's' in handle:
        y1 = py
    if keep_ratio and len(handle) == 2 and w > 0 and h > 0:
        ax = x + w if 'w' in handle else x
        ay = y + h if 'n' in handle else y
        k = max(abs(px - ax) / w, abs(py - ay) / h)
        x0, x1 = ax, ax + math.copysign(w * k, px - ax)
        y0, y1 = ay, ay + math.copysign(h * k, py - ay)
    return norm_rect(x0, y0, x1, y1)


def bounds(kind, g):
    if kind in LINE_TYPES:
        return norm_rect(g['x1'], g['y1'], g['x2'], g['y2'])
    if kind in PATH_TYPES:
        xs = [p[0] for p in g['points']]
        ys = [p[1] for p in g['points']]
        return (min(xs), min(ys), max(xs) - min(xs), max(ys) - min(ys))
    return (g['x'], g['y'], g['w'], g['h'])


def translate(kind, g, dx, dy):
    if kind in LINE_TYPES:
        return {'x1': g['x1'] + dx, 'y1': g['y1'] + dy, 'x2': g['x2'] + dx, 'y2': g['y2'] + dy}
    if kind in PATH_TYPES:
        return {'points': tuple((x + dx, y + dy) for x, y in g['points'])}
    return {'x': g['x'] + dx, 'y': g['y'] + dy, 'w': g['w'], 'h': g['h']}


def handles_for(kind, g):
    if kind in LINE_TYPES:
        return {'p1': (g['x1'], g['y1']), 'p2': (g['x2'], g['y2'])}
    return rect_handles(bounds(kind, g))


def resize(kind, g, handle, px, py, keep_ratio=False):
    """Nouvelle géométrie quand la poignée `handle` est tirée vers (px, py)."""
    if kind in LINE_TYPES:
        out = dict(g)
        out['x1' if handle == 'p1' else 'x2'] = px
        out['y1' if handle == 'p1' else 'y2'] = py
        return out
    keep = keep_ratio or kind == 'step'
    new = resize_rect(bounds(kind, g), handle, px, py, keep)
    if kind in PATH_TYPES:
        ox, oy, ow, oh = bounds(kind, g)
        sx = new[2] / ow if ow else 1.0
        sy = new[3] / oh if oh else 1.0
        return {'points': tuple((new[0] + (x - ox) * sx, new[1] + (y - oy) * sy) for x, y in g['points'])}
    return {'x': new[0], 'y': new[1], 'w': max(new[2], 1.0), 'h': max(new[3], 1.0)}


def stroke_width(kind, style):
    width = float(style.get('width', 4))
    return max(14.0, width * 4) if kind == 'highlighter' else width


def constrain_square(x0, y0, x1, y1):
    dx, dy = x1 - x0, y1 - y0
    m = max(abs(dx), abs(dy))
    return x0 + math.copysign(m, dx), y0 + math.copysign(m, dy)


def constrain_angle(x0, y0, x1, y1):
    dx, dy = x1 - x0, y1 - y0
    r = math.hypot(dx, dy)
    a = round(math.atan2(dy, dx) / (math.pi / 4)) * (math.pi / 4)
    return x0 + r * math.cos(a), y0 + r * math.sin(a)


def distance_to_segment(px, py, x1, y1, x2, y2):
    dx, dy = x2 - x1, y2 - y1
    length = dx * dx + dy * dy
    t = 0.0 if length == 0 else max(0.0, min(1.0, ((px - x1) * dx + (py - y1) * dy) / length))
    return math.hypot(px - (x1 + t * dx), py - (y1 + t * dy))


def hit(kind, g, style, px, py, tol):
    """Vrai si (px, py) touche l'objet : bordure pour les formes vides, intérieur pour les formes pleines, texte, pastille, flou."""
    pad = tol + (stroke_width(kind, style) / 2 if kind in STROKED else 0)
    if kind in LINE_TYPES:
        return distance_to_segment(px, py, g['x1'], g['y1'], g['x2'], g['y2']) <= pad
    if kind in PATH_TYPES:
        pts = g['points']
        if len(pts) == 1:
            return math.hypot(px - pts[0][0], py - pts[0][1]) <= pad
        return any(distance_to_segment(px, py, a[0], a[1], b[0], b[1]) <= pad for a, b in zip(pts, pts[1:]))
    x, y, w, h = bounds(kind, g)
    if kind in ('text', 'step', 'pixelate'):
        return rect_contains((x, y, w, h), px, py, tol)
    filled = kind == 'rectangle' and style.get('fill') or kind == 'ellipse' and style.get('fill')
    if kind == 'ellipse':
        a, b = w / 2, h / 2
        if a <= 0 or b <= 0:
            return rect_contains((x, y, w, h), px, py, pad)
        d = math.hypot((px - x - a) / a, (py - y - b) / b)
        return d <= 1 + pad / min(a, b) if filled else abs(d - 1) * min(a, b) <= pad
    outer = rect_contains((x, y, w, h), px, py, pad)
    if filled or not outer:
        return outer
    return not rect_contains((x, y, w, h), px, py, -pad) or min(w, h) <= 2 * pad


def simplify(points, eps=0.8):
    """Ramer-Douglas-Peucker itératif : lisse un tracé à main levée sans perdre sa forme."""
    pts = list(points)
    if len(pts) < 3:
        return tuple(pts)
    keep = [False] * len(pts)
    keep[0] = keep[-1] = True
    stack = [(0, len(pts) - 1)]
    while stack:
        a, b = stack.pop()
        worst, index = 0.0, -1
        for i in range(a + 1, b):
            d = distance_to_segment(pts[i][0], pts[i][1], pts[a][0], pts[a][1], pts[b][0], pts[b][1])
            if d > worst:
                worst, index = d, i
        if worst > eps and index > 0:
            keep[index] = True
            stack += [(a, index), (index, b)]
    return tuple(p for p, k in zip(pts, keep) if k)


def clamp_rect(rect, area):
    """Ramène `rect` dans `area` sans le redimensionner si possible."""
    x, y, w, h = rect
    ax, ay, aw, ah = area
    w, h = min(w, aw), min(h, ah)
    return (max(ax, min(x, ax + aw - w)), max(ay, min(y, ay + ah - h)), w, h)
