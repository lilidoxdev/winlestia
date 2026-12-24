# Python 3.12 / capture_chrome.py / Habillage de l'éditeur à l'écran : voile, poignées, loupe, fenêtre survolée, curseur de texte.
from PySide6.QtCore import QPointF, QRect, QRectF, Qt
from PySide6.QtGui import QColor, QFontMetricsF, QImage, QPainter, QPainterPath, QPen
import capture_frame as frame
import capture_geometry as geo
import capture_render as render

LOUPE_PIXELS, LOUPE_ZOOM, LOUPE_INFO = 11, 15, 42
LOUPE_SIZE = (LOUPE_PIXELS * LOUPE_ZOOM, LOUPE_PIXELS * LOUPE_ZOOM + LOUPE_INFO)
DEFAULT_PALETTE = {'accent': '#9d4d3a', 'onAccent': '#ffffff', 'surface': '#1d1b1a', 'onSurface': '#f0e0db', 'scrim': '#000000',
                   'ui': 1.0, 'frame': []}


def loupe_rect(pointer, area, gap=22.0):
    """Cadre (x, y, l, h) de la loupe : en bas à droite du pointeur, retourné s'il sortirait de l'écran."""
    w, h = LOUPE_SIZE
    x, y = pointer[0] + gap, pointer[1] + gap
    if x + w > area[2]:
        x = pointer[0] - gap - w
    if y + h > area[3]:
        y = pointer[1] - gap - h
    return (max(0.0, x), max(0.0, y), float(w), float(h))


def _color(value, alpha=None):
    c = QColor(value)
    if alpha is not None:
        c.setAlphaF(alpha)
    return c


def _chip(painter, rect, text, pal, size=12):
    font = render.text_font(size * pal['ui'])
    metrics = QFontMetricsF(font)
    w, h = metrics.horizontalAdvance(text) + 14, metrics.height() + 6
    chip = QRectF(rect.x(), rect.y(), w, h)
    painter.setPen(Qt.NoPen)
    painter.setBrush(_color(pal['surface'], 0.92))
    painter.drawRoundedRect(chip, h / 2, h / 2)
    painter.setPen(_color(pal['onSurface']))
    painter.setFont(font)
    painter.drawText(chip, int(Qt.AlignCenter | Qt.TextDontClip), text)


def _dim(painter, area, hole, pal, clip):
    path = QPainterPath()
    path.addRect(QRectF(*area))
    if hole:
        path.addRect(QRectF(*hole))
    painter.save()
    painter.setClipRect(clip, Qt.IntersectClip)
    painter.fillPath(path, _color(pal['scrim'], 0.53))  # remplissage pair-impair : le trou reste net
    painter.restore()


def _handles(painter, rect, pal, names=None):
    s = 5.0 * pal['ui']
    painter.setPen(QPen(_color(pal['accent']), 1.6))
    painter.setBrush(_color(pal['surface']))
    for name, (hx, hy) in rect.items():
        painter.drawRoundedRect(QRectF(hx - s, hy - s, 2 * s, 2 * s), 2, 2)


def paint_loupe(painter, ed, pal):
    px, py = ed.pointer
    x, y, w, h = loupe_rect(ed.pointer, ed.area)
    sx, sy = ed.scale
    ix, iy = int(px * sx), int(py * sy)
    half = LOUPE_PIXELS // 2
    painter.save()
    painter.setRenderHint(QPainter.Antialiasing, False)
    painter.setPen(Qt.NoPen)
    painter.setBrush(_color(pal['surface']))
    painter.drawRoundedRect(QRectF(x - 3, y - 3, w + 6, h + 6), 8, 8)
    view = QRectF(x, y, w, w)
    sample = ed.image.copy(QRect(ix - half, iy - half, LOUPE_PIXELS, LOUPE_PIXELS)).convertToFormat(QImage.Format_RGB32)
    painter.drawImage(view, sample)
    painter.setPen(QPen(QColor(0, 0, 0, 38), 1))
    for i in range(1, LOUPE_PIXELS):
        painter.drawLine(QPointF(x + i * LOUPE_ZOOM, y), QPointF(x + i * LOUPE_ZOOM, y + w))
        painter.drawLine(QPointF(x, y + i * LOUPE_ZOOM), QPointF(x + w, y + i * LOUPE_ZOOM))
    painter.setBrush(Qt.NoBrush)
    painter.setPen(QPen(_color(pal['accent']), 2))
    painter.drawRect(QRectF(x + half * LOUPE_ZOOM, y + half * LOUPE_ZOOM, LOUPE_ZOOM, LOUPE_ZOOM))
    color = ed.pixel_color(px, py)
    painter.setPen(Qt.NoPen)
    painter.setBrush(color)
    painter.drawRoundedRect(QRectF(x + 6, y + w + 8, 14, 14), 3, 3)
    painter.setPen(_color(pal['onSurface']))
    font = render.text_font(10 * pal['ui'])
    painter.setFont(font)
    shown = ed.preview or (ed.hover[:4] if ed.hover else None)
    size = f'{round(shown[2] * sx)} × {round(shown[3] * sy)}' if shown else f'{round(px * sx)}, {round(py * sy)}'
    painter.drawText(QRectF(x + 26, y + w + 4, w - 26, 18), Qt.AlignLeft | Qt.AlignVCenter | Qt.TextDontClip, f'{color.name().upper()} · C')
    painter.drawText(QRectF(x + 6, y + w + 22, w - 6, 18), Qt.AlignLeft | Qt.AlignVCenter | Qt.TextDontClip, size)
    painter.restore()


def paint_hover_window(painter, ed, pal):
    x, y, w, h, title = ed.hover
    rect = QRectF(x, y, w, h)
    painter.fillRect(rect, _color(pal['accent'], 0.2))
    painter.setPen(QPen(_color(pal['accent']), 3 * pal['ui']))
    painter.setBrush(Qt.NoBrush)
    painter.drawRect(rect)
    sx, sy = ed.scale
    _chip(painter, QRectF(x + 8, y + 8, 0, 0), f'{title[:40]}  ·  {round(w * sx)} × {round(h * sy)}' if title
        else f'{round(w * sx)} × {round(h * sy)}', pal)


def paint_selection(painter, ed, pal):
    obj = ed.doc.current()
    if not obj:
        return
    kind, g = obj['type'], obj['geometry']
    x, y, w, h = geo.bounds(kind, g)
    if kind not in geo.LINE_TYPES:
        painter.setPen(QPen(_color(pal['accent']), 1.2, Qt.DashLine))
        painter.setBrush(Qt.NoBrush)
        painter.drawRect(QRectF(x, y, w, h))
    _handles(painter, geo.handles_for(kind, g), pal)


def paint_overlay(painter, ed, clip, pal):
    """Tout le rendu à l'écran, dans l'ordre : voile, cadre, annotations (même rendu que l'export), poignées, loupe."""
    pal = {**DEFAULT_PALETTE, **pal}
    painter.setRenderHint(QPainter.Antialiasing)
    area = ed.area
    if ed.phase == 'select':
        hole = ed.preview
        _dim(painter, area, hole, pal, clip)
        if hole:
            painter.setPen(QPen(_color(pal['accent']), 2 * pal['ui']))
            painter.setBrush(Qt.NoBrush)
            painter.drawRect(QRectF(*hole))
        elif ed.hover:
            paint_hover_window(painter, ed, pal)
        if ed.pointer:
            paint_loupe(painter, ed, pal)
        return
    crop = ed.doc.crop
    x, y, w, h = crop
    focus = crop
    if ed.frame:
        margin = frame.frame_metrics(w, h)[0]
        focus = (x - margin, y - margin, w + 2 * margin, h + 2 * margin)
    _dim(painter, area, focus, pal, clip)
    if ed.frame:
        frame.paint_ring(painter, crop, ed.frame_colors or pal['frame'])
        path = QPainterPath()
        path.addRoundedRect(QRectF(*crop), frame.frame_metrics(w, h)[1], frame.frame_metrics(w, h)[1])
        painter.save()
        painter.setClipPath(path, Qt.IntersectClip)
    ctx = render.make_context(ed.image, ed.size, ed.doc, crop)
    render.paint_objects(painter, ed.doc, ctx, clip, skip=ed.editing)
    if ed.frame:
        painter.restore()
    painter.setPen(QPen(_color(pal['accent']), 1.5 * pal['ui']))
    painter.setBrush(Qt.NoBrush)
    painter.drawRect(QRectF(*crop))
    _handles(painter, geo.rect_handles(crop), pal)
    paint_selection(painter, ed, pal)
    sx, sy = ed.scale
    label_y = y - 30 * pal['ui'] if y > 34 * pal['ui'] else y + 6
    _chip(painter, QRectF(x, label_y, 0, 0), f'{round(w * sx)} × {round(h * sy)}', pal)
    if ed.pick and ed.pointer:
        paint_loupe(painter, ed, pal)
