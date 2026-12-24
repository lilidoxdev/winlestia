# Python 3.12 / capture_frame.py / Option « Cadre » : dégradé issu de la palette du fond d'écran, coins arrondis, marge et ombre douce.
from PySide6.QtCore import QRectF, Qt
from PySide6.QtGui import QColor, QImage, QLinearGradient, QPainter, QPainterPath
from capture_theme import shadow

SHADOW_LAYERS = 14


def frame_metrics(width, height):
    """(marge, rayon, flou de l'ombre) en pixels logiques pour une zone de width x height."""
    margin = max(28.0, min(72.0, max(width, height) * 0.07))
    return margin, 14.0, 22.0


def gradient_colors(colors):
    """Au moins deux couleurs : à défaut de palette, un dégradé neutre."""
    cols = [QColor(c) for c in colors if QColor(c).isValid()]
    if len(cols) < 2:
        cols = (cols or [QColor('#4a5568')]) * 2
        cols[1] = cols[1].darker(160)
    return cols


def _gradient(rect, colors):
    cols = gradient_colors(colors)
    grad = QLinearGradient(rect.topLeft(), rect.bottomRight())
    for i, color in enumerate(cols):
        grad.setColorAt(i / (len(cols) - 1), color)
    return grad


def paint_shadow(painter, inner, radius, blur):
    """Ombre douce : couches translucides empilées, décalée vers le bas."""
    painter.setPen(Qt.NoPen)
    for i in range(SHADOW_LAYERS, 0, -1):
        spread = blur * i / SHADOW_LAYERS
        painter.setBrush(shadow(7))
        painter.drawRoundedRect(inner.adjusted(-spread, -spread / 2, spread, spread * 1.5).translated(0, blur * 0.35), radius + spread,
            radius + spread)


def paint_ring(painter, crop, colors):
    """Aperçu à l'écran : fond, ombre, et l'image de la zone reste visible dans le cadre arrondi (la capture est dessinée dessous)."""
    x, y, w, h = crop
    margin, radius, blur = frame_metrics(w, h)
    inner = QRectF(x, y, w, h)
    outer = inner.adjusted(-margin, -margin, margin, margin)
    painter.save()
    painter.setRenderHint(QPainter.Antialiasing)
    hole, ring = QPainterPath(), QPainterPath()
    hole.addRoundedRect(inner, radius, radius)
    ring.addRect(outer)
    painter.setClipPath(ring.subtracted(hole))
    painter.fillRect(outer, _gradient(outer, colors))
    paint_shadow(painter, inner, radius, blur)
    painter.restore()


def compose_frame(content, colors, scale):
    """Pose `content` (pixels physiques) sur le fond dégradé. `scale` : pixels physiques par pixel logique."""
    margin, radius, blur = frame_metrics(content.width() / scale, content.height() / scale)
    m = round(margin * scale)
    out = QImage(content.width() + 2 * m, content.height() + 2 * m, QImage.Format_ARGB32_Premultiplied)
    painter = QPainter(out)
    painter.setRenderHint(QPainter.Antialiasing)
    painter.fillRect(out.rect(), _gradient(QRectF(out.rect()), colors))
    painter.save()
    painter.scale(scale, scale)
    inner = QRectF(m / scale, m / scale, content.width() / scale, content.height() / scale)
    paint_shadow(painter, inner, radius, blur)
    painter.restore()
    path = QPainterPath()
    path.addRoundedRect(QRectF(m, m, content.width(), content.height()), radius * scale, radius * scale)
    painter.setClipPath(path)
    painter.drawImage(m, m, content)
    painter.end()
    result = out.convertToFormat(QImage.Format_RGB32)
    result.setDevicePixelRatio(1)
    return result
