# Python 3.12 / capture_keys.py / Texte, clavier et historique de l'éditeur de capture (mélangé à CaptureEditor).
from PySide6.QtCore import Qt
from PySide6.QtGui import QGuiApplication
import capture_render as render

CTRL, SHIFT, ALT = 0x04000000, 0x02000000, 0x08000000
TOOL_KEYS = {'v': 'select', 'r': 'rectangle', 'o': 'ellipse', 'l': 'line', 'a': 'arrow', 'p': 'pen', 'h': 'highlighter',
             't': 'text', 'n': 'step', 'b': 'pixelate', 's': 'spotlight', 'c': 'crop'}


def _mods(value):
    return int(getattr(value, 'value', value) or 0)


class KeysMixin:
    # --- texte -----------------------------------------------------------------------------------------------------------
    def _start_text(self, obj, opened=False):
        if not opened:
            self.doc.begin()
        self.editing = obj['id']
        self._refit(obj)
        self.changed.emit()

    def _refit(self, obj):
        w, h = render.measure_text(obj.get('text', ''), obj['style']['size'])
        g = obj['geometry']
        obj['geometry'] = {'x': g['x'], 'y': g['y'], 'w': w, 'h': h}
        self._dirty_obj(obj)

    def finish_text(self):
        obj = self.doc.get(self.editing)
        self.editing = None
        if obj and not obj.get('text', '').strip():
            if any(o['id'] == obj['id'] for o in self.doc._base[0]):  # texte existant vidé : l'objet disparaît (annulable)
                self.doc.objects.remove(obj)
                self.doc.selected = None
                self.doc.commit()
            else:  # nouveau texte jamais saisi : aucun objet, aucune entrée d'historique
                self.doc.abort()
        else:
            self.doc.commit()
        self._dirty_obj(obj)
        self.changed.emit()

    def set_text(self, text):
        """Contenu courant du TextEdit QML : la saisie (AltGr, touches mortes, IME, collage) est faite par Qt, pas ici."""
        obj = self.doc.get(self.editing) if self.editing is not None else None
        if obj and obj.get('text', '') != text:
            obj['text'] = text
            self._refit(obj)
            self.changed.emit()

    # --- clavier ---------------------------------------------------------------------------------------------------------
    def escape(self):
        if self.help:
            self.help = False
        elif self.pick:
            self.pick = False
        elif self.editing is not None:
            self.finish_text()
        elif self.drag and self.phase == 'edit':
            self.doc.abort()
            self.drag = None
            self._dirty_all()
        elif self.doc.selected and self.phase == 'edit':
            self._dirty_obj(self.doc.current())
            self.doc.select(None)
        elif self.phase == 'edit':
            return self.back_to_selection()
        else:
            self.action.emit('close')
            return
        self.changed.emit()

    def undo(self):
        if self.editing is not None:
            self.finish_text()
        if self.phase == 'edit' and self.doc.undo():
            self._dirty_all()
            self.changed.emit()

    def redo(self):
        if self.editing is not None:
            self.finish_text()
        if self.phase == 'edit' and self.doc.redo():
            self._dirty_all()
            self.changed.emit()

    def key(self, key, text='', mods=0):
        """Retourne vrai si la touche a été consommée."""
        m = _mods(mods)
        shift = m & SHIFT
        # AltGr = Ctrl+Alt sous Windows : avec un caractère imprimable ce n'est pas un raccourci (@ # [ ] { } sur AZERTY)
        altgr = bool(m & CTRL and m & ALT and text and text.isprintable() and not text.isspace())
        ctrl = bool(m & CTRL) and not altgr
        if key == Qt.Key_Escape:
            self.escape()
            return True
        if self.editing is not None:
            return False  # le TextEdit a le focus ; Échap est traité plus haut
        if self.help and text != '?':
            self.help = False
            self.changed.emit()
            return True
        edit = self.phase == 'edit'
        if ctrl:
            return self._ctrl_key(key, shift, edit)
        if text == '?':
            self.help = not self.help
            self.changed.emit()
            return True
        low = text.lower()
        if not edit:
            if key in (Qt.Key_Space, Qt.Key_Return, Qt.Key_Enter):
                self.take_all()
            elif low == 'r':
                self.repeat_last()
            elif low == 'c' and self.pointer:
                self.copy_hex()
            elif low == 'f':
                self.toggle_frame()
            else:
                return False
            return True
        if key in (Qt.Key_Return, Qt.Key_Enter):
            self.action.emit('copy')
        elif key in (Qt.Key_Delete, Qt.Key_Backspace):
            self._dirty_obj(self.doc.current())
            self.doc.delete()
            self._dirty_all()
            self.changed.emit()
        elif key in (Qt.Key_Left, Qt.Key_Right, Qt.Key_Up, Qt.Key_Down):
            step = 10.0 if shift else 1.0
            dx = {Qt.Key_Left: -step, Qt.Key_Right: step}.get(key, 0.0)
            dy = {Qt.Key_Up: -step, Qt.Key_Down: step}.get(key, 0.0)
            self._nudge(dx, dy)
        elif low in TOOL_KEYS:
            self.set_tool(TOOL_KEYS[low])
        elif low == 'f':
            self.toggle_frame()
        elif low in ('[', ']') or key in (Qt.Key_PageUp, Qt.Key_PageDown):
            where = 'up' if low == ']' or key == Qt.Key_PageUp else 'down'
            self.doc.reorder('front' if shift and where == 'up' else 'back' if shift else where)
            self._dirty_all()
            self.changed.emit()
        else:
            return False
        return True

    def _ctrl_key(self, key, shift, edit):
        if key == Qt.Key_Z:
            self.redo() if shift else self.undo()
        elif key == Qt.Key_Y:
            self.redo()
        elif key == Qt.Key_C and edit:
            self.action.emit('copy')
        elif key == Qt.Key_S and edit:
            self.action.emit('save')
        elif key == Qt.Key_D and edit:
            self.doc.duplicate()
            self._dirty_all()
            self.changed.emit()
        else:
            return False
        return True

    def _nudge(self, dx, dy):
        if self.doc.current():
            self.doc.nudge(dx, dy)
            self._dirty_all()
        else:
            self.doc.begin()
            self.doc.move_crop(self.doc.crop, dx, dy, self.area)
            self.doc.commit()
            self._dirty_all()
        self.changed.emit()

    def copy_hex(self):
        if self.pointer:
            name = self.pixel_color(*self.pointer).name().upper()
            QGuiApplication.clipboard().setText(name)
            self.hexCopied.emit(name)
