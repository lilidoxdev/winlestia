# Python 3.12 / capture_item.py / Élément QML peint (QQuickPaintedItem) : affiche l'éditeur de capture, relaie souris et clavier.
import functools
import traceback
from PySide6.QtCore import Property, QObject, QRectF, Signal, Slot, Qt, qWarning
from PySide6.QtGui import QCursor
from PySide6.QtQuick import QQuickPaintedItem
import capture_editor as ce
from capture_chrome import paint_overlay
import capture_render as render
from capture_theme import set_theme


def _guard(default=None):
    """Une exception dans un gestionnaire d'événement est journalisée (frontend.log) au lieu de remonter à Qt ; la capture reste
    utilisable."""
    def wrap(fn):
        @functools.wraps(fn)
        def run(self, *args):
            try:
                return fn(self, *args)
            except Exception:
                qWarning('capture: ' + traceback.format_exc())
                return default
        return run
    return wrap


def _width_level(editor):
    sel = editor.doc.current()
    kind = sel['type'] if sel else editor.tool
    style = sel['style'] if sel else editor.style
    if kind == 'pixelate':
        return int(style['level']) - 1
    return min(range(3), key=lambda i: abs(ce.WIDTH_LEVELS[i] - style['width']))


class CaptureCanvas(QQuickPaintedItem):
    stateChanged = Signal()
    editorChanged = Signal()
    hexCopied = Signal(str)

    def __init__(self, parent=None):
        super().__init__(parent)
        self._editor = None
        self._pal = {}
        self.setAcceptedMouseButtons(Qt.LeftButton)
        self.setAcceptHoverEvents(True)
        self.setOpaquePainting(False)

    # --- liaison avec l'éditeur --------------------------------------------------------------------------------------
    def _get_editor(self):
        return self._editor

    def _set_editor(self, editor):
        if editor is self._editor:
            return
        if self._editor:
            for signal, slot in self._links():
                signal.disconnect(slot)
        self._editor = editor
        if editor:
            for signal, slot in self._links():
                signal.connect(slot)
        self.editorChanged.emit()
        self.stateChanged.emit()
        self.update()

    def _links(self):
        ed = self._editor
        return ((ed.dirty, self._on_dirty), (ed.changed, self.stateChanged), (ed.hexCopied, self.hexCopied))

    def _on_dirty(self, rect):
        self.update(rect.toAlignedRect())

    editor = Property(QObject, _get_editor, _set_editor, notify=editorChanged)

    @Slot('QVariantMap')
    def setPalette(self, palette):
        self._pal = dict(palette)
        set_theme(self._pal)
        ed = self._editor
        if ed is not None and palette.get('ink') and not ed.ink_chosen and ed.style.get('color') != palette['ink']:
            ed.style['color'] = str(palette['ink'])
        self.update()

    def paint(self, painter):
        ed = self._editor
        if ed is None or (ed.phase == 'edit' and ed.crop is None):
            return
        clip = painter.clipBoundingRect()
        if clip.isEmpty():
            clip = QRectF(0, 0, self.width(), self.height())
        paint_overlay(painter, ed, clip, self._pal)

    # --- état pour QML -----------------------------------------------------------------------------------------------
    def _read(self, getter, default):
        return getter(self._editor) if self._editor else default

    def _style_kind(self):
        sel = self._editor.doc.current() if self._editor else None
        return sel['type'] if sel else (self._editor.tool if self._editor else 'select')

    phase = Property(str, lambda s: s._read(lambda e: e.phase, 'select'), notify=stateChanged)
    tool = Property(str, lambda s: s._read(lambda e: e.tool, 'select'), notify=stateChanged)
    styleKind = Property(str, _style_kind, notify=stateChanged)
    ink = Property(str, lambda s: s._read(lambda e: e.style['color'], '#ab4938'), notify=stateChanged)
    fill = Property(bool, lambda s: s._read(lambda e: bool(e.style['fill']), False), notify=stateChanged)
    textBg = Property(bool, lambda s: s._read(lambda e: bool(e.style['bg']), False), notify=stateChanged)
    textSize = Property(int, lambda s: s._read(lambda e: int(e.style['size']), 22), notify=stateChanged)
    widthLevel = Property(int, lambda s: s._read(_width_level, 1), notify=stateChanged)
    canUndo = Property(bool, lambda s: s._read(lambda e: bool(e.doc.undo_stack) and not e.doc.in_gesture, False), notify=stateChanged)
    canRedo = Property(bool, lambda s: s._read(lambda e: bool(e.doc.redo_stack) and not e.doc.in_gesture, False), notify=stateChanged)
    frameOn = Property(bool, lambda s: s._read(lambda e: e.frame, False), notify=stateChanged)
    editing = Property(bool, lambda s: s._read(lambda e: e.editing is not None, False), notify=stateChanged)
    picking = Property(bool, lambda s: s._read(lambda e: e.pick, False), notify=stateChanged)
    helpOn = Property(bool, lambda s: s._read(lambda e: e.help, False), notify=stateChanged)
    cropRect = Property(QRectF, lambda s: s._read(lambda e: QRectF(*e.crop) if e.crop else QRectF(), QRectF()), notify=stateChanged)

    def _edit_obj(self):
        ed = self._editor
        return ed.doc.get(ed.editing) if ed is not None and ed.editing is not None else None

    def _edit_geom(self):
        obj = self._edit_obj()
        g = obj['geometry'] if obj else None
        return QRectF(g['x'], g['y'], g['w'], g['h']) if g else QRectF()

    def _edit_color(self):
        obj = self._edit_obj()
        if not obj:
            return '#000000'
        color = obj['style']['color']
        return render.contrast(color).name() if obj['style'].get('bg') else color

    def _edit_bg(self):
        obj = self._edit_obj()
        return obj['style']['color'] if obj and obj['style'].get('bg') else 'transparent'

    editText = Property(str, lambda s: (s._edit_obj() or {}).get('text', ''), notify=stateChanged)
    editGeom = Property(QRectF, _edit_geom, notify=stateChanged)
    editColor = Property(str, _edit_color, notify=stateChanged)
    editBg = Property(str, _edit_bg, notify=stateChanged)
    editSize = Property(int, lambda s: int((s._edit_obj() or {'style': {'size': 22}})['style']['size']), notify=stateChanged)
    editPad = Property(float, lambda s: render.TEXT_PAD, constant=True)
    editFont = Property(str, lambda s: render.text_font(20).family(), notify=stateChanged)

    @Slot(str)
    def setEditText(self, text):
        if self._editor is not None:
            self._editor.set_text(text)

    @Slot()
    def finishText(self):
        if self._editor is not None and self._editor.editing is not None:
            self._editor.finish_text()

    # --- commandes depuis QML ----------------------------------------------------------------------------------------
    @Slot(str)
    def setTool(self, tool):
        self._editor.set_tool(tool)

    @Slot(str)
    def setInk(self, color):
        self._editor.set_style(color=color)

    @Slot(int)
    def setWidthLevel(self, level):
        self._editor.set_width_level(level)

    @Slot(bool)
    def setFill(self, value):
        self._editor.set_style(fill=value)

    @Slot(bool)
    def setTextBg(self, value):
        self._editor.set_style(bg=value)

    @Slot(int)
    def setTextSize(self, size):
        self._editor.set_style(size=size)

    @Slot('QVariantList')
    def setFrameColors(self, colors):
        self._editor.frame_colors = [str(c) for c in colors]
        self._editor._dirty_all()

    @Slot()
    def toggleFrame(self):
        self._editor.toggle_frame()

    @Slot()
    def startPick(self):
        self._editor.pick = True
        self._editor.changed.emit()

    @Slot()
    def toggleHelp(self):
        self._editor.help = not self._editor.help
        self._editor.changed.emit()

    @Slot()
    @_guard()
    def undo(self):
        self._editor.undo()

    @Slot()
    @_guard()
    def redo(self):
        self._editor.redo()

    @Slot(str)
    @_guard()
    def act(self, name):
        self._editor.action.emit(name)

    @Slot(int, str, int, result=bool)
    @_guard(False)
    def handleKey(self, key, text, mods):
        return bool(self._editor and self._editor.key(key, text, mods))

    # --- événements ----------------------------------------------------------------------------------------------------
    def _point(self, event):
        p = event.position()
        return p.x(), p.y()

    def _cursor(self, x, y):
        self.setCursor(QCursor(self._editor.cursor_at(x, y)))

    @_guard()
    def mousePressEvent(self, event):
        if not self._editor:
            return
        x, y = self._point(event)
        self._editor.press(x, y, event.modifiers())
        event.accept()
        self._cursor(x, y)

    @_guard()
    def mouseMoveEvent(self, event):
        if self._editor:
            self._editor.move(*self._point(event), event.modifiers())

    @_guard()
    def mouseReleaseEvent(self, event):
        if self._editor:
            x, y = self._point(event)
            self._editor.release(x, y, event.modifiers())
            self._cursor(x, y)

    @_guard()
    def mouseDoubleClickEvent(self, event):
        if self._editor:
            self._editor.double_click(*self._point(event))
            event.accept()

    @_guard()
    def hoverMoveEvent(self, event):
        if self._editor:
            x, y = self._point(event)
            self._editor.move(x, y, event.modifiers())
            self._cursor(x, y)

    @_guard()
    def hoverLeaveEvent(self, event):
        if self._editor:
            self._editor.leave()

    @_guard()
    def wheelEvent(self, event):
        if self._editor:
            self._editor.wheel(event.angleDelta().y(), event.modifiers())
            event.accept()
