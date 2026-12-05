# Python 3.12 / capture_editor.py / Éditeur de capture : phases sélection/édition, outils, gestes souris, clavier (sans dépendance QML).
from PySide6.QtCore import QObject, QRectF, Qt, Signal
from PySide6.QtGui import QColor, QGuiApplication
import capture_document as cd
import capture_geometry as geo
import capture_render as render
import capture_windows as wins
from capture_keys import ALT, CTRL, SHIFT, TOOL_KEYS, KeysMixin, _mods  # noqa: F401

SQUARE_TOOLS = ('rectangle', 'ellipse', 'pixelate', 'spotlight')
WIDTH_LEVELS = (3, 6, 10)
HIT_TOL, HANDLE_TOL, MIN_DRAG = 6.0, 9.0, 4.0
CURSORS = {'nw': Qt.SizeFDiagCursor, 'se': Qt.SizeFDiagCursor, 'ne': Qt.SizeBDiagCursor, 'sw': Qt.SizeBDiagCursor,
           'n': Qt.SizeVerCursor, 's': Qt.SizeVerCursor, 'e': Qt.SizeHorCursor, 'w': Qt.SizeHorCursor, 'p1': Qt.SizeAllCursor,
           'p2': Qt.SizeAllCursor}


class CaptureEditor(KeysMixin, QObject):
    dirty = Signal(QRectF)  # zone logique à repeindre
    changed = Signal()  # état visible par QML (outil, style, phase, pile d'historique…)
    action = Signal(str)  # copy | save | pin | ocr | close
    hexCopied = Signal(str)

    def __init__(self, image, size, windows=(), last_region=None, ocr=False, parent=None):
        super().__init__(parent)
        self.image, self.size = image, (float(size[0]), float(size[1]))
        self.scale = (image.width() / self.size[0], image.height() / self.size[1])
        self.doc, self.windows, self.last_region, self.ocr = cd.Document(), list(windows), last_region, ocr
        self.phase, self.tool, self.style = 'select', 'select', dict(cd.DEFAULT_STYLE)
        self.pointer = self.hover = self.preview = self.drag = self.editing = None
        self.frame, self.frame_colors, self.pick, self.help, self.loupe_prev = False, [], False, False, None
        self.ink_chosen = False

    # --- utilitaires ------------------------------------------------------------------------------------------------
    @property
    def area(self):
        return (0.0, 0.0, self.size[0], self.size[1])

    @property
    def crop(self):
        return self.doc.crop

    def pixel_color(self, x, y):
        ix = max(0, min(self.image.width() - 1, int(x * self.scale[0])))
        iy = max(0, min(self.image.height() - 1, int(y * self.scale[1])))
        return QColor(self.image.pixel(ix, iy))

    def _dirty_all(self):
        self.dirty.emit(QRectF(*self.area))

    def _dirty_rect(self, rect, pad=18.0):
        self.dirty.emit(QRectF(rect[0] - pad, rect[1] - pad, rect[2] + 2 * pad, rect[3] + 2 * pad))

    def _dirty_obj(self, obj):
        if obj:
            self._dirty_rect(geo.bounds(obj['type'], obj['geometry']), 18.0 + geo.stroke_width(obj['type'], obj['style']))

    def _dirty_pointer(self):
        from capture_chrome import loupe_rect

        rect = loupe_rect(self.pointer, self.area) if self.pointer and self.phase == 'select' or self.pick and self.pointer else None
        for r in (self.loupe_prev, rect):
            if r:
                self._dirty_rect(r, 6)
        self.loupe_prev = rect

    def _ink(self):
        return self.style['color']

    # --- phases ----------------------------------------------------------------------------------------------------------
    def enter_edit(self, rect):
        x, y, w, h = geo.clamp_rect(rect, self.area)
        if w < cd.MIN_CROP or h < cd.MIN_CROP:
            return
        self.doc.crop = (x, y, w, h)
        self.phase, self.preview, self.drag, self.hover = 'edit', None, None, None
        self._dirty_all()
        self.changed.emit()
        if self.ocr:
            self.action.emit('ocr')

    def back_to_selection(self):
        self.doc.selected, self.doc.crop = None, None
        self.phase, self.preview = 'select', None
        self._dirty_all()
        self.changed.emit()

    def take_all(self):
        self.enter_edit(self.area)

    def repeat_last(self):
        if self.last_region:
            self.enter_edit(self.last_region)

    # --- souris ----------------------------------------------------------------------------------------------------------
    def press(self, x, y, mods=0):
        self.pointer = (x, y)
        m = _mods(mods)
        if self.phase == 'select':
            self.drag, self.preview = {'kind': 'region', 'x0': x, 'y0': y}, None
            return
        if self.pick:
            return self._pick_color(x, y)
        if self.editing is not None:
            obj = self.doc.get(self.editing)
            if obj and geo.rect_contains(geo.bounds('text', obj['geometry']), x, y, 4):
                return
            self.finish_text()
        doc, tool = self.doc, ('select' if m & CTRL else self.tool)
        sel = doc.current()
        handle = doc.handle_at(sel, x, y, HANDLE_TOL) if sel else None
        if handle:
            return self._start(('resize', sel['id'], handle), sel['geometry'], x, y)
        handle = self.crop_handle_at(x, y)
        if handle:
            return self._start(('crop', None, handle), None, x, y)
        if tool == 'crop':
            if geo.rect_contains(doc.crop, x, y):
                self._start(('cropmove', None, None), None, x, y)
            return
        obj = doc.hit(x, y, HIT_TOL)
        if tool == 'select':
            doc.select(obj['id'] if obj else None)
            self._dirty_all() if not obj else self._dirty_obj(obj)
            if obj:
                self._start(('move', obj['id'], None), obj['geometry'], x, y)
            self.changed.emit()
            return
        if obj and obj['id'] == doc.selected:
            return self._start(('move', obj['id'], None), obj['geometry'], x, y)
        if obj and tool == 'text' and obj['type'] == 'text':
            doc.select(obj['id'])
            return self._start_text(obj)
        if geo.rect_contains(doc.crop, x, y):
            self._create(tool, x, y)

    def _start(self, what, base, x, y):
        kind, oid, handle = what
        self.doc.begin()
        self.drag = {'kind': kind, 'id': oid, 'handle': handle, 'base': dict(base) if base is not None else self.doc.crop,
                     'x0': x, 'y0': y}

    def crop_handle_at(self, x, y):
        best, best_d = None, HANDLE_TOL
        for name, (hx, hy) in geo.rect_handles(self.doc.crop).items():
            d = max(abs(hx - x), abs(hy - y))
            if d <= best_d:
                best, best_d = name, d
        return best

    def _create(self, tool, x, y):
        doc = self.doc
        doc.begin()
        style = dict(self.style)
        if tool in SQUARE_TOOLS:
            obj = doc.add(tool, {'x': x, 'y': y, 'w': 0.0, 'h': 0.0}, style)
        elif tool in geo.LINE_TYPES:
            obj = doc.add(tool, {'x1': x, 'y1': y, 'x2': x, 'y2': y}, style)
        elif tool in geo.PATH_TYPES:
            obj = doc.add(tool, {'points': ((x, y),)}, style)
        elif tool == 'step':
            d = 18.0 + 3 * style['width']
            obj = doc.add('step', {'x': x - d / 2, 'y': y - d / 2, 'w': d, 'h': d}, style)
        else:  # text : le geste reste ouvert pendant toute la frappe
            obj = doc.add('text', {'x': x, 'y': y, 'w': 0.0, 'h': 0.0}, style, '')
            self._start_text(obj, opened=True)
            return
        self.drag = {'kind': 'create', 'id': obj['id'], 'tool': tool, 'x0': x, 'y0': y}
        self.changed.emit()

    def move(self, x, y, mods=0):
        self.pointer = (x, y)
        m, d = _mods(mods), self.drag
        if self.phase == 'select':
            if d:
                self.preview = geo.norm_rect(d['x0'], d['y0'], x, y)
                self._dirty_all()
            else:
                found = wins.window_at(self.windows, x, y)
                if found != self.hover:
                    for r in (self.hover, found):
                        if r:
                            self._dirty_rect(r[:4], 6)
                    self.hover = found
            return self._dirty_pointer()
        if self.pick:
            return self._dirty_pointer()
        if not d:
            return
        doc, kind = self.doc, d['kind']
        obj = doc.get(d['id']) if d['id'] else None
        before = geo.bounds(obj['type'], obj['geometry']) if obj else None
        if kind == 'crop':
            doc.resize_crop(d['base'], d['handle'], x, y, self.area)
            self._dirty_all()
        elif kind == 'cropmove':
            doc.move_crop(d['base'], x - d['x0'], y - d['y0'], self.area)
            self._dirty_all()
        elif kind == 'move':
            doc.move_from(d['id'], d['base'], x - d['x0'], y - d['y0'])
        elif kind == 'resize':
            self._resize(obj, d, x, y, m & SHIFT)
        elif kind == 'create':
            self._grow(obj, d, x, y, m & SHIFT)
        if obj:
            self._dirty_rect(before, 18.0 + geo.stroke_width(obj['type'], obj['style']))
            self._dirty_obj(obj)

    def _resize(self, obj, d, x, y, shift):
        if obj['type'] in geo.LINE_TYPES and shift:
            g = d['base']
            ox, oy = (g['x2'], g['y2']) if d['handle'] == 'p1' else (g['x1'], g['y1'])
            x, y = geo.constrain_angle(ox, oy, x, y)
        self.doc.resize_from(obj['id'], d['base'], d['handle'], x, y, bool(shift))
        if obj['type'] == 'text':
            old = d['base']['h'] or 1.0
            size = max(8, min(160, round(obj['style']['size'] * obj['geometry']['h'] / old)))
            obj['style']['size'] = size
            self._refit(obj)

    def _grow(self, obj, d, x, y, shift):
        kind, x0, y0 = obj['type'], d['x0'], d['y0']
        if kind in geo.PATH_TYPES:
            pts = obj['geometry']['points']
            if len(pts) < 4000 and (abs(pts[-1][0] - x) + abs(pts[-1][1] - y) >= 1.2):
                obj['geometry'] = {'points': pts + ((x, y),)}
        elif kind in geo.LINE_TYPES:
            if shift:
                x, y = geo.constrain_angle(x0, y0, x, y)
            obj['geometry'] = {'x1': x0, 'y1': y0, 'x2': x, 'y2': y}
        elif kind == 'step':
            g = obj['geometry']
            obj['geometry'] = {'x': x - g['w'] / 2, 'y': y - g['h'] / 2, 'w': g['w'], 'h': g['h']}
        else:
            if shift:
                x, y = geo.constrain_square(x0, y0, x, y)
            r = geo.norm_rect(x0, y0, x, y)
            obj['geometry'] = {'x': r[0], 'y': r[1], 'w': r[2], 'h': r[3]}

    def release(self, x, y, mods=0):
        d, self.drag = self.drag, None
        if not d:
            return
        if self.phase == 'select':
            r = geo.norm_rect(d['x0'], d['y0'], x, y)
            click = r[2] < MIN_DRAG and r[3] < MIN_DRAG
            self.preview = None
            self._dirty_all()
            if not click:
                return self.enter_edit(r)
            if self.hover:
                self.enter_edit(self.hover[:4])
            return
        doc = self.doc
        if d['kind'] == 'create':
            obj = doc.get(d['id'])
            g = obj['geometry']
            if obj['type'] in geo.PATH_TYPES:
                moved = len(g['points']) > 1
                if moved:
                    obj['geometry'] = {'points': geo.simplify(g['points'])}
            elif obj['type'] == 'step':
                moved = True
            else:
                bx, by, bw, bh = geo.bounds(obj['type'], g)
                moved = max(bw, bh) >= MIN_DRAG
            if not moved:
                self._dirty_obj(obj)
                doc.abort()
                self.changed.emit()
                return
        doc.commit()
        self._dirty_all() if d['kind'] in ('crop', 'cropmove') else self._dirty_obj(doc.current())
        self.changed.emit()

    def leave(self):
        self.pointer = None
        self._dirty_pointer()

    def double_click(self, x, y):
        if self.phase != 'edit' or self.editing is not None:
            return
        obj = self.doc.hit(x, y, HIT_TOL)
        if obj and obj['type'] == 'text':
            self.doc.select(obj['id'])
            self.doc.begin()
            self._start_text(obj, opened=True)
        elif obj:
            self.doc.select(obj['id'])
            self.changed.emit()
        elif self.tool not in ('step', 'text') and geo.rect_contains(self.doc.crop, x, y):
            self.action.emit('copy')

    def cursor_at(self, x, y):
        if self.phase == 'select' or self.pick:
            return Qt.CrossCursor
        sel = self.doc.current()
        handle = (self.doc.handle_at(sel, x, y, HANDLE_TOL) if sel else None) or self.crop_handle_at(x, y)
        if handle:
            return CURSORS[handle]
        if sel and self.doc.hit(x, y, HIT_TOL) is sel:
            return Qt.SizeAllCursor
        return Qt.IBeamCursor if self.tool == 'text' else Qt.CrossCursor

    def wheel(self, delta, mods=0):
        if self.phase != 'edit':
            return
        sel = self.doc.current()
        kind = sel['type'] if sel else self.tool
        up = 1 if delta > 0 else -1
        if kind == 'text':
            self.set_style(size=max(8, min(160, self.style['size'] + 2 * up)))
        elif kind == 'pixelate':
            self.set_style(level=max(1, min(3, self.style['level'] + up)))
        else:
            self.set_style(width=max(1, min(40, self.style['width'] + up)))

    # --- style -------------------------------------------------------------------------------------------------------------
    def set_style(self, **changes):
        self.ink_chosen = self.ink_chosen or 'color' in changes
        self.style.update(changes)
        obj = self.doc.current()
        if obj and self.phase == 'edit':
            relevant = {k: v for k, v in changes.items() if k in ('color', 'width', 'fill', 'size', 'bg', 'level')}
            if self.editing is None:
                self.doc.set_style(**relevant)
            else:
                obj['style'].update(relevant)
            if obj['type'] == 'text':
                self._refit(obj)
            elif obj['type'] == 'step' and 'width' in relevant:
                g, d = obj['geometry'], 18.0 + 3 * relevant['width']
                cx, cy = g['x'] + g['w'] / 2, g['y'] + g['h'] / 2
                obj['geometry'] = {'x': cx - d / 2, 'y': cy - d / 2, 'w': d, 'h': d}
            self._dirty_obj(obj)
        self.changed.emit()

    def set_width_level(self, level):
        kind = self.doc.current()['type'] if self.doc.current() else self.tool
        self.set_style(level=level + 1) if kind == 'pixelate' else self.set_style(width=WIDTH_LEVELS[level])

    def _pick_color(self, x, y):
        self.pick = False
        self.set_style(color=self.pixel_color(x, y).name())
        self._dirty_pointer()

    def set_tool(self, tool):
        if self.editing is not None:
            self.finish_text()
        self.tool = tool
        if tool not in ('select', 'crop') and self.doc.current() and self.doc.current()['type'] != tool:
            self.doc.select(None)
            self._dirty_all()
        self.changed.emit()

    def toggle_frame(self):
        self.frame = not self.frame
        self._dirty_all()
        self.changed.emit()
