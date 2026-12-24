# Python 3.12 / surface_geometry.py / Qt 6. Une seule silhouette pleine porte tous les fonds du shell.
from PySide6.QtCore import QObject, QTimer, QRectF, Qt, Slot
from PySide6.QtGui import QPainterPath, QTransform, QRegion
from functools import lru_cache
from PySide6.QtWidgets import QApplication
from sync_throttle import delay_ms
from time import monotonic
import panel_profile


def panel_path(width, height, attached=True):
    p = QPainterPath()
    if width < 1 or height < 1:
        return p
    if not attached:
        p.addRoundedRect(QRectF(20, 0, max(1, width - 40), height), 24, 24)
        return p
    shoulder = min(20, height / 2)
    radius = min(25, height / 2)
    p.moveTo(0, 0)
    p.lineTo(width, 0)
    p.quadTo(width - 20, 0, width - 20, shoulder)
    p.lineTo(width - 20, height - radius)
    p.quadTo(width - 20, height, width - 20 - radius, height)
    p.lineTo(20 + radius, height)
    p.quadTo(20, height, 20, height - radius)
    p.lineTo(20, shoulder)
    p.quadTo(20, 0, 0, 0)
    p.closeSubpath()
    return p


def static_dock_path(width, height, thickness):
    # Barre fixe pleine largeur : le rectangle de la fenêtre (posée sur la bande basse du cadre, qui la prolonge sans couture)
    # plus un raccord concave contre chaque bande latérale, juste au-dessus du haut de la barre. `thickness` = bande latérale
    # (0 : cadre coupé, pas de raccord). Les raccords sortent de la fenêtre par le haut : seul ce tracé les porte.
    p = QPainterPath()
    if width < 1 or height < 1:
        return p
    p.addRect(QRectF(0, 0, width, height))
    t = max(0, thickness)
    f = min(26, height / 2)
    if t > 0 and width > 2 * (t + f):
        p.moveTo(t, 0)
        p.lineTo(t + f, 0)
        p.quadTo(t, 0, t, -f)
        p.closeSubpath()
        p.moveTo(width - t, 0)
        p.lineTo(width - t - f, 0)
        p.quadTo(width - t, 0, width - t, -f)
        p.closeSubpath()
    p.setFillRule(Qt.WindingFill)
    return p


def dock_path(width, height, attached=True):
    p = QPainterPath()
    if width < 1 or height < 1:
        return p
    if isinstance(attached, str) and attached.startswith('static:'):
        return static_dock_path(width, height, float(attached.split(':', 1)[1] or 0))
    if not attached:
        p.addRoundedRect(QRectF(4, 4, width - 8, height - 8), (height - 8) / 2, (height - 8) / 2)
        return p
    r = min(26, height / 2)
    p.moveTo(0, height)
    p.quadTo(r, height, r, height - r)
    p.lineTo(r, r)
    p.quadTo(r, 0, 2 * r, 0)
    p.lineTo(width - 2 * r, 0)
    p.quadTo(width - r, 0, width - r, r)
    p.lineTo(width - r, height - r)
    p.quadTo(width - r, height, width, height)
    p.closeSubpath()
    return p


PILL_FILLET = 26
PILL_RADIUS = 24
PILL_OVERLAP = 2


def pill_path(width, height, attached=False):
    # Bloc de la Pilule (fenêtre = le bloc). `attached` : False (flottant, rectangle arrondi) ou "bord[:s][:e]" où bord
    # = top|right|bottom|left est la bande de cadre contre laquelle le bloc repose, s/e = le bloc touche aussi la bande
    # perpendiculaire du côté début (haut/gauche) / fin (bas/droite). True = "top:e" (ancien coin haut droit).
    # Attaché : le bloc déborde de PILL_OVERLAP px dans la bande (aucune couture) ; raccord concave avec la bande de chaque
    # côté, ou, contre une bande perpendiculaire, comme l'ancien coin haut droit (raccord concave le long de cette bande).
    # Les raccords sortent de la fenêtre : seul ce tracé les porte. Tracé canonique (bande en haut) puis transformé.
    p = QPainterPath()
    if width < 1 or height < 1:
        return p
    if not attached:
        p.addRoundedRect(QRectF(0, 0, width, height), PILL_RADIUS, PILL_RADIUS)
        return p
    if attached is True:
        attached = 'top:e'
    edge, *flags = attached.split(':')
    start, end = 's' in flags, 'e' in flags
    horizontal = edge in ('top', 'bottom')
    w, h = (width, height) if horizontal else (height, width)
    rf = min(PILL_FILLET, h / 2)
    rb = min(PILL_RADIUS, h / 2, w / 2)
    fb = min(PILL_FILLET, h)
    f, o = PILL_FILLET, PILL_OVERLAP
    p.moveTo(-o if start else -f, -o)
    if end:
        p.lineTo(w + o, -o)
        p.lineTo(w + o, h + fb)
        p.lineTo(w, h + fb)
        p.quadTo(w, h, w - fb, h)
    else:
        p.lineTo(w + f, -o)
        p.lineTo(w + f, 0)
        p.quadTo(w, 0, w, rf)
        p.lineTo(w, h - rb)
        p.quadTo(w, h, w - rb, h)
    if start:
        p.lineTo(fb, h)
        p.quadTo(0, h, 0, h + fb)
        p.lineTo(-o, h + fb)
    else:
        p.lineTo(rb, h)
        p.quadTo(0, h, 0, h - rb)
        p.lineTo(0, rf)
        p.quadTo(0, 0, -f, 0)
    p.closeSubpath()
    # Transformations : bas = miroir vertical ; gauche = transposition ; droite = transposition puis miroir horizontal.
    # Un miroir inverse le sens du contour : on le renverse (même sens que l'anneau du cadre, cf. rail_path).
    if edge == 'bottom':
        return QTransform(1, 0, 0, -1, 0, height).map(p).toReversed()
    if edge == 'left':
        return QTransform(0, 1, 1, 0, 0, 0).map(p).toReversed()
    if edge == 'right':
        return QTransform(0, 1, -1, 0, width, 0).map(p)
    return p


RAIL_RADIUS = 26


def rail_path(width, height, attached=True, side='right'):
    # Panneau du bord droit : la silhouette du dock transposée ((X,Y)->(Y,X)) pour que sa base repose sur la bande de
    # cadre droite, coins convexes à gauche (largeur x hauteur = taille de la fenêtre).
    # Attaché : recouvre la bande de 2 px pour que l'union n'ait aucune couture fine entre la bosse et le cadre.
    # La transposition inverse le contour : on le renverse pour que son sens corresponde à l'anneau du cadre (sinon
    # WindingFill annule la bande sous une bosse qui glisse).
    if not attached:
        # Flottant (sans contour) : rayon fixe. La transposition du dock donnerait un rayon = bosse/2, une ellipse géante
        # quand le tiroir s'ouvre. Les logos, le tiroir et le chevron tiennent tous dans ce seul rectangle arrondi.
        p = QPainterPath()
        if width >= 1 and height >= 1:
            r = max(0, min(RAIL_RADIUS, (width - 8) / 2, (height - 8) / 2))
            p.addRoundedRect(QRectF(4, 4, width - 8, height - 8), r, r)
        return p
    path = QTransform(0, 1, 1, 0, 0, 0).map(dock_path(height, width + (2 if attached else 0), attached)).toReversed()
    # Bord gauche : miroir horizontal (x -> largeur-x, la base recouvre la bande de 2 px à x=-2) ; le miroir inverse à
    # nouveau le sens, donc on renverse une fois de plus.
    return QTransform(-1, 0, 0, 1, width, 0).map(path).toReversed() if side == 'left' else path


@lru_cache(maxsize=24)
def frame_path(width, height, thickness):
    outer = QPainterPath()
    outer.addRect(QRectF(0, 0, width, height))
    inner = QPainterPath()
    inner.addRoundedRect(QRectF(thickness, thickness, width - 2 * thickness, height - 2 * thickness), 26, 26)
    outer.addPath(inner.toReversed())
    outer.setFillRule(Qt.WindingFill)
    return outer


def shell_path(width, height, thickness, panel=None, dock=None, rail=None, left=None, dictation=None, pill=None):
    path = QPainterPath(frame_path(width, height, thickness)) if thickness else QPainterPath()
    path.setFillRule(Qt.WindingFill)
    for spec, builder in (
        (panel, panel_path),
        (dock, dock_path),
        (rail, rail_path),
        (left, lambda w, h, a: rail_path(w, h, a, 'left')),
        (dictation, dock_path),
        (pill, pill_path),
    ):
        if spec:
            x, y, w, h, attached = spec
            path.addPath(QTransform().translate(x, y).map(builder(w, h, attached)))
    return path


def path_commands(path, scale=1):
    path = QTransform().scale(scale, scale).map(path)
    commands = []
    index = 0
    while index < path.elementCount():
        point = path.elementAt(index)
        if point.isMoveTo():
            commands.append((0, point.x, point.y, 0, 0, 0, 0))
        elif point.isLineTo():
            commands.append((1, point.x, point.y, 0, 0, 0, 0))
        elif point.isCurveTo():
            second = path.elementAt(index + 1)
            last = path.elementAt(index + 2)
            commands.append((2, point.x, point.y, second.x, second.y, last.x, last.y))
            index += 2
        index += 1
    return commands


def svg_path(path):
    result = []
    for kind, *points in path_commands(path):
        letter = ('M', 'L', 'C')[kind]
        count = 6 if kind == 2 else 2
        result.append(letter + ' '.join(format(v, '.5f').rstrip('0').rstrip('.') or '0' for v in points[:count]))
    return ' '.join(result)


QML_PROPERTIES = ('offset', 'panelWidth', 'panelHeight', 'bumpWidth', 'bumpHeight', 'pillWidth', 'pillAttach')


class SurfaceScene(QObject):
    def __init__(self, bridge):
        super().__init__(bridge)
        self.bridge = bridge
        self.paths = {}
        self.data = {}
        self.signature = None
        self.queued = False
        self.revision = 0
        self.last_run = 0.0
        self.stopped = False
        self.input_masks = {}
        self.pill_watched = None
        bridge.changed.connect(self.request)
        bridge.geometryChanged.connect(self.request)
        bridge.screensChanged.connect(self.request)
        bridge.frameChanged.connect(self.request)
        bridge.capture.changed.connect(self.request)
        for name in ('settingsChanged', 'pickChanged'):
            signal = getattr(bridge, name, None)
            if signal is not None:
                signal.connect(self.request)
        for window in (
            bridge.top,
            bridge.dock,
            getattr(bridge, 'social_win', None),
            getattr(bridge, 'bookmarks_win', None),
            getattr(bridge, 'dictation_win', None),
        ):
            if window:
                for signal in (
                    window.xChanged,
                    window.yChanged,
                    window.widthChanged,
                    window.heightChanged,
                    window.visibleChanged,
                ):
                    signal.connect(self.request)
                self.watch_properties(window)
        # Aucun minuteur répétitif ici : le filet lent de NativeGlass rappelle `request`.
        self.request()

    def watch_properties(self, window):
        """S'abonne aux propriétés QML lues par `refresh` (animations de la silhouette)."""
        meta = window.metaObject()
        own = self.metaObject()
        slot = own.method(own.indexOfSlot('request_slot()'))
        for name in QML_PROPERTIES:
            index = meta.indexOfProperty(name)
            if index >= 0 and meta.property(index).hasNotifySignal():
                QObject.connect(window, meta.property(index).notifySignal(), self, slot)

    @Slot()
    def request_slot(self):
        self.request()

    def request(self, *args):
        if not self.stopped and not self.queued:
            self.queued = True
            # Au plus une passe toutes les ~33 ms ; la dernière géométrie est toujours traitée (minuteur unique).
            QTimer.singleShot(delay_ms(self.last_run, live=getattr(self.bridge, 'surface_live', False) is True), self.refresh)

    def watch_pill(self):
        # La Pilule vit dans un Loader : sa fenêtre apparaît et disparaît, on s'abonne à sa géométrie à chaque nouvelle instance.
        window = getattr(self.bridge, 'pill_win', None)
        if window is self.pill_watched:
            return window
        self.pill_watched = window
        if window:
            for signal in (
                window.xChanged,
                window.yChanged,
                window.widthChanged,
                window.heightChanged,
                window.visibleChanged,
            ):
                signal.connect(self.request)
            self.watch_properties(window)
        return window

    def refresh(self):
        self.queued = False
        self.last_run = monotonic()
        if self.stopped:
            return
        bridge = self.bridge
        started = panel_profile.tick()
        pill_window = self.watch_pill()

        def view(window, dock=False):
            if not window or not window.isVisible():
                return None
            offset = float(window.property('offset') or 0) if dock else 0
            width = float(window.property('panelWidth') or window.width())
            height = float(window.property('panelHeight') or window.height()) if not dock else window.height()
            attached = bridge.frameEnabled and not bridge.screenFullscreen
            if dock and bridge.dockStatic and not bridge.dockFloating and not bridge.screenFullscreen:
                # Barre fixe : silhouette pleine largeur fusionnée à la bande basse (et aux bandes latérales si le cadre est actif).
                attached = 'static:%g' % (bridge.frameThickness if bridge.frameEnabled else 0)
            return (
                window.x() + (window.width() - width) / 2,
                window.y() + offset,
                width,
                height,
                attached,
            )

        def rail_view(window, side='right'):
            if not window or not window.isVisible():
                return None
            # La fenêtre a une taille fixe ; la bosse animée (bumpWidth/bumpHeight) est alignée sur son bord d'écran
            # et centrée verticalement dedans.
            bw = float(window.property('bumpWidth') or window.width())
            bh = float(window.property('bumpHeight') or window.height())
            offset = float(window.property('offset') or 0)
            x = window.x() + window.width() - bw + offset if side == 'right' else window.x() - offset
            return (
                x,
                window.y() + (window.height() - bh) / 2,
                bw,
                bh,
                bridge.frameEnabled and not bridge.screenFullscreen,
            )

        def dictation_view(window):
            # Pastille de dictée : silhouette du dock (mêmes jonctions concaves) dont la base glisse dans la bande du
            # bas ; la largeur suit pillWidth animé.
            if not window or not window.isVisible():
                return None
            width = float(window.property('pillWidth') or 0)
            offset = float(window.property('offset') or 0)
            return (
                (
                    window.x() + (window.width() - width) / 2,
                    window.y() + offset,
                    width,
                    window.height(),
                    # Barre fixe : la pastille de dictée flotte au-dessus de la barre au lieu de se fondre dans la bande.
                    bridge.frameEnabled and not bridge.screenFullscreen and not (bridge.dockStatic and not bridge.dockFloating),
                )
                if width >= 1
                else None
            )

        def pill_view(window):
            # Pilule : sa fenêtre est exactement le bloc du coin haut droit (taille animée), le fond est tracé ici.
            if not window or not window.isVisible() or window.width() < 1 or window.height() < 1:
                return None
            # Contours actifs (hors plein écran) : le bloc repose contre la bande de son bord (propriété pillAttach de la
            # fenêtre, fonction de sa position) et s'y raccorde ; sinon bloc flottant arrondi.
            attach = str(window.property('pillAttach') or '')
            return (
                window.x(),
                window.y(),
                window.width(),
                window.height(),
                attach if attach and bridge.frameEnabled and not bridge.screenFullscreen else False,
            )

        pill = pill_view(pill_window)
        top = view(bridge.top)
        dock = view(bridge.dock, True)
        rail = rail_view(getattr(bridge, 'social_win', None))
        left = rail_view(getattr(bridge, 'bookmarks_win', None), 'left')
        dictation = dictation_view(getattr(bridge, 'dictation_win', None))
        for window, spec, side in (
            (getattr(bridge, 'social_win', None), rail, 'right'),
            (getattr(bridge, 'bookmarks_win', None), left, 'left'),
        ):
            if window and not spec:
                self.input_masks.pop(int(window.winId()), None)
            if spec:
                # Le masque de saisie utilise la position de repos (offset 0) : il ne dépend jamais de la phase
                # d'animation du glissement et est réappliqué après chaque révélation.
                mask_x = window.width() - spec[2] if side == 'right' else 0
                mask_key = (
                    window.width(),
                    window.height(),
                    spec[4],
                    round(mask_x),
                    round(spec[1] - window.y()),
                    round(spec[2]),
                    round(spec[3]),
                )
                handle = int(window.winId())
                if self.input_masks.get(handle) != mask_key:
                    path = (
                        QTransform()
                        .translate(mask_x, spec[1] - window.y())
                        .map(rail_path(spec[2], spec[3], spec[4], side))
                    )
                    window.setMask(QRegion(path.toFillPolygon().toPolygon(), Qt.WindingFill))
                    self.input_masks[handle] = mask_key
        for window, spec, builder, is_dock in (
            (bridge.top, top, panel_path, False),
            (bridge.dock, dock, dock_path, True),
        ):
            if window and not spec and is_dock:
                self.input_masks.pop(
                    int(window.winId()), None
                )  # dock masqué : on oublie son masque, il est réappliqué à la prochaine apparition
            if window and spec:
                offset = spec[1] - window.y() if is_dock else 0
                mask_key = (window.width(), window.height(), round(spec[2]), round(spec[3]), spec[4], round(offset))
                handle = int(window.winId())
                if self.input_masks.get(handle) != mask_key:
                    path = (
                        QTransform()
                        .translate((window.width() - spec[2]) / 2, offset)
                        .map(builder(spec[2], spec[3], spec[4]))
                    )
                    window.setMask(QRegion(path.toFillPolygon().toPolygon(), Qt.WindingFill))
                    self.input_masks[handle] = mask_key
        displays = [
            (s.name(), s.geometry().x(), s.geometry().y(), s.geometry().width(), s.geometry().height())
            for s in QApplication.screens()
        ]
        signature = (
            tuple(displays),
            top,
            dock,
            rail,
            left,
            dictation,
            pill,
            bridge.frameEnabled,
            bridge.frameThickness,
            bridge.capture.busy,
            bridge.picking,
            tuple(bridge.fullscreen_names),
        )
        if signature == self.signature:
            panel_profile.tock('surfaces', started)
            return
        self.signature = signature
        paths = {}
        data = {}
        for name, x, y, w, h in displays:

            def local(spec):
                if spec and spec[0] < x + w and spec[0] + spec[2] > x and spec[1] < y + h and spec[1] + spec[3] > y:
                    return (spec[0] - x, spec[1] - y, *spec[2:])
                return None

            thickness = bridge.frameThickness if bridge.frameEnabled and name not in bridge.fullscreen_names else 0
            # En plein écran, ces fenêtres ne sont visibles que sur demande (Win, raccourci, clic) : elles gardent leur verre,
            # en forme flottante (épaisseur 0, sans jonction au cadre).
            path = (
                QPainterPath()
                if bridge.capture.busy or bridge.picking
                else shell_path(
                    w,
                    h,
                    thickness,
                    local(top),
                    local(dock),
                    local(rail),
                    local(left),
                    local(dictation),
                    local(pill),
                )
            )
            # Le rendu de courbes de Qt exige une silhouette normalisée pour les contours qui se chevauchent.
            simple = path.simplified()
            outline = svg_path(simple)
            paths[name] = simple
            data[name] = {
                'path': outline,
                'outline': outline,
                'visible': not path.isEmpty(),
                'components': (thickness, local(top), local(dock), local(rail), local(left), local(dictation), local(pill)),
                # Les mêmes, en listes : un tuple Python reste opaque pour QML (verre de ScreenFrame).
                'shapes': [thickness]
                + [list(v) if v else None for v in map(local, (top, dock, rail, left, dictation, pill))],
            }
        self.paths = paths
        self.data = data
        self.revision += 1
        panel_profile.tock('surfaces', started)
        bridge.surfaceChanged.emit()

    def stop(self):
        self.stopped = True
