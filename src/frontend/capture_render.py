# Python 3.12 / capture_render.py / Rendu unique des annotations (QPainter) : utilisé par l'aperçu à l'écran ET par l'export en pixels
# physiques.
import math
from PySide6.QtCore import QPointF, QRect, QRectF, Qt
from PySide6.QtGui import QBrush, QColor, QFont, QFontMetricsF, QGuiApplication, QImage, QPainter, QPainterPath, QPen, QPolygonF
import capture_geometry as geo
from capture_errors import CaptureError
from capture_theme import THEME, shadow

TEXT_PAD = 6.0
PIXEL_BLOCKS = {1: 8, 2: 14, 3: 22}  # taille d'un bloc de flou, en pixels logiques : assez grande pour rendre un texte illisible
SPOT_DIM = 150


class RenderContext:
    """Ce dont le rendu a besoin : image source physique, échelle physique/logique, numéros de pastilles, zone de capture."""

    def __init__(self, source, scale, steps, crop):
        self.source, self.scale, self.steps, self.crop = source, scale, steps, crop


def text_font(size):
    font = QFont(THEME['font']) if THEME['font'] else QFont(QGuiApplication.font())
    font.setPixelSize(max(6, int(size)))
    return font


def measure_text(text, size):
    """Boîte (largeur, hauteur) logique d'un texte multi-ligne, marges comprises."""
    metrics = QFontMetricsF(text_font(size))
    lines = (text or '').split('\n')
    width = max(metrics.horizontalAdvance(line) for line in lines)
    return max(width, size * 0.5) + 2 * TEXT_PAD, metrics.lineSpacing() * len(lines) + 2 * TEXT_PAD


def contrast(color):
    c = QColor(color)
    return QColor(THEME['dark']) if (0.299 * c.red() + 0.587 * c.green() + 0.114 * c.blue()) > 150 else QColor(THEME['light'])


def smooth_path(points):
    path = QPainterPath(QPointF(*points[0]))
    if len(points) == 2:
        path.lineTo(QPointF(*points[1]))
    for i in range(1, len(points) - 1):
        mid = QPointF((points[i][0] + points[i + 1][0]) / 2, (points[i][1] + points[i + 1][1]) / 2)
        path.quadTo(QPointF(*points[i]), mid)
    if len(points) > 2:
        path.lineTo(QPointF(*points[-1]))
    return path


def pixelate_image(source, phys_rect, block):
    """Moyenne par blocs puis agrandissement sans lissage : l'information d'origine est détruite, pas seulement floutée."""
    sub = source.copy(phys_rect).convertToFormat(QImage.Format_ARGB32_Premultiplied)
    w, h = sub.width(), sub.height()
    block = max(2, min(block, max(w, h) // 2 or 2))
    small = sub.scaled(max(1, math.ceil(w / block)), max(1, math.ceil(h / block)), Qt.IgnoreAspectRatio, Qt.SmoothTransformation)
    return small.scaled(w, h, Qt.IgnoreAspectRatio, Qt.FastTransformation)


def _pen(color, width, cap=Qt.RoundCap):
    pen = QPen(QColor(color), width)
    pen.setCapStyle(cap)
    pen.setJoinStyle(Qt.RoundJoin)
    return pen


def _fill_color(style):
    c = QColor(style['color'])
    c.setAlphaF(0.32)
    return c


def _arrow_head(x1, y1, x2, y2, width):
    angle = math.atan2(y2 - y1, x2 - x1)
    size = max(12.0, width * 4.5)
    spread = math.radians(26)
    return QPolygonF(
        [QPointF(x2, y2)]
        + [QPointF(x2 - size * math.cos(angle + s * spread), y2 - size * math.sin(angle + s * spread)) for s in (1, -1)]
    )


def paint_spotlights(painter, spots, crop):
    area = QPainterPath()
    area.addRect(QRectF(*crop))
    holes = QPainterPath()
    for obj in spots:
        x, y, w, h = geo.bounds('spotlight', obj['geometry'])
        holes.addRoundedRect(QRectF(x, y, w, h), 8, 8)
    painter.fillPath(area.subtracted(holes), shadow(SPOT_DIM))


def paint_object(painter, obj, ctx):
    kind, g, style = obj['type'], obj['geometry'], obj['style']
    width = geo.stroke_width(kind, style)
    if kind in ('rectangle', 'ellipse'):
        rect = QRectF(g['x'], g['y'], g['w'], g['h'])
        painter.setBrush(_fill_color(style) if style.get('fill') else Qt.NoBrush)
        painter.setPen(_pen(style['color'], width))
        painter.drawRect(rect) if kind == 'rectangle' else painter.drawEllipse(rect)
    elif kind in ('line', 'arrow'):
        painter.setPen(_pen(style['color'], width))
        painter.drawLine(QPointF(g['x1'], g['y1']), QPointF(g['x2'], g['y2']))
        if kind == 'arrow':
            painter.setPen(Qt.NoPen)
            painter.setBrush(QColor(style['color']))
            painter.drawPolygon(_arrow_head(g['x1'], g['y1'], g['x2'], g['y2'], width))
    elif kind in ('pen', 'highlighter'):
        color = QColor(style['color'])
        if kind == 'highlighter':
            color.setAlphaF(0.38)
        pts = g['points']
        painter.setBrush(Qt.NoBrush)
        if len(pts) == 1:
            painter.setPen(Qt.NoPen)
            painter.setBrush(color)
            painter.drawEllipse(QPointF(*pts[0]), width / 2, width / 2)
        else:
            painter.setPen(_pen(color, width, Qt.FlatCap if kind == 'highlighter' else Qt.RoundCap))
            painter.drawPath(smooth_path(pts))
    elif kind == 'text':
        _paint_text(painter, obj)
    elif kind == 'step':
        rect = QRectF(g['x'], g['y'], g['w'], g['h'])
        painter.setPen(_pen(contrast(style['color']), max(1.5, g['w'] / 14)))
        painter.setBrush(QColor(style['color']))
        painter.drawEllipse(rect)
        font = text_font(g['h'] * 0.55)
        font.setBold(True)
        painter.setFont(font)
        painter.drawText(rect, Qt.AlignCenter, str(ctx.steps.get(obj['id'], 1)))
    elif kind == 'pixelate':
        _paint_pixelate(painter, g, style, ctx)


def _paint_text(painter, obj):
    g, style = obj['geometry'], obj['style']
    rect = QRectF(g['x'], g['y'], g['w'], g['h'])
    ink = QColor(style['color'])
    if style.get('bg'):
        painter.setPen(Qt.NoPen)
        painter.setBrush(ink)
        painter.drawRoundedRect(rect, 6, 6)
        ink = contrast(ink)
    painter.setPen(ink)
    painter.setFont(text_font(style.get('size', 22)))
    flags = int(Qt.AlignLeft | Qt.AlignTop | Qt.TextDontClip)
    painter.drawText(rect.adjusted(TEXT_PAD, TEXT_PAD, -TEXT_PAD, -TEXT_PAD), flags, obj.get('text', ''))


_PIXELATED = {}


def _paint_pixelate(painter, g, style, ctx):
    """Zone arrondie vers l'extérieur (aucune bande d'un pixel non masquée) ; résultat gardé par géométrie + niveau."""
    sx, sy = ctx.scale
    x0, y0 = math.floor(g['x'] * sx), math.floor(g['y'] * sy)
    x1, y1 = math.ceil((g['x'] + g['w']) * sx), math.ceil((g['y'] + g['h']) * sy)
    phys = QRect(x0, y0, x1 - x0, y1 - y0).intersected(ctx.source.rect())
    if phys.width() < 1 or phys.height() < 1:
        return
    block = round(PIXEL_BLOCKS.get(int(style.get('level', 2)), 14) * max(sx, sy))
    key = (ctx.source.cacheKey(), phys.x(), phys.y(), phys.width(), phys.height(), block)
    image = _PIXELATED.get(key)
    if image is None:
        if len(_PIXELATED) >= 12:
            _PIXELATED.clear()
        image = _PIXELATED[key] = pixelate_image(ctx.source, phys, block)
    painter.drawImage(QRectF(phys.x() / sx, phys.y() / sy, phys.width() / sx, phys.height() / sy), image)


def paint_objects(painter, doc, ctx, clip=None, skip=None):
    """Dessine tous les objets, du plus bas au plus haut, découpés à la zone de capture. `clip` : zone à repeindre (économie)."""
    painter.save()
    painter.setRenderHint(QPainter.Antialiasing)
    painter.setRenderHint(QPainter.TextAntialiasing)
    if ctx.crop:
        painter.setClipRect(QRectF(*ctx.crop), Qt.IntersectClip)
    spots = [o for o in doc.objects if o['type'] == 'spotlight']
    spot_drawn = False
    for obj in doc.objects:
        if obj['id'] == skip:
            continue
        if clip is not None:
            bx, by, bw, bh = geo.bounds(obj['type'], obj['geometry'])
            pad = geo.stroke_width(obj['type'], obj['style']) + 12
            if not clip.intersects(QRectF(bx - pad, by - pad, bw + 2 * pad, bh + 2 * pad)) and obj['type'] != 'spotlight':
                continue
        if obj['type'] == 'spotlight':
            if not spot_drawn:
                paint_spotlights(painter, spots, ctx.crop)
                spot_drawn = True
            continue
        painter.setBrush(Qt.NoBrush)
        paint_object(painter, obj, ctx)
    painter.restore()


def make_context(image, logical_size, doc, crop):
    return RenderContext(image, (image.width() / logical_size[0], image.height() / logical_size[1]), doc.step_numbers(), crop)


def render_content(image, doc, crop, logical_size):
    """Image finale de la zone (pixels physiques, annotations comprises), sans cadre."""
    ctx = make_context(image, logical_size, doc, crop)
    sx, sy = ctx.scale
    x, y, w, h = crop
    phys = QRect(round(x * sx), round(y * sy), round(w * sx), round(h * sy)).intersected(image.rect())
    if phys.width() < 2 or phys.height() < 2:
        raise CaptureError('Sélectionne une zone plus grande.')
    out = QImage(phys.size(), QImage.Format_ARGB32_Premultiplied)
    painter = QPainter(out)
    painter.drawImage(0, 0, image, phys.x(), phys.y(), phys.width(), phys.height())
    painter.scale(sx, sy)
    painter.translate(-phys.x() / sx, -phys.y() / sy)
    paint_objects(painter, doc, ctx)
    painter.end()
    result = out.convertToFormat(QImage.Format_RGB32)
    result.setDevicePixelRatio(1)
    return result
