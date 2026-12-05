# Python 3.12 / capture_document.py / Modèle pur (sans Qt) des annotations de capture : objets, sélection, historique par geste.
import capture_geometry as geo

TYPES = ('rectangle', 'ellipse', 'line', 'arrow', 'pen', 'highlighter', 'text', 'step', 'pixelate', 'spotlight')
DEFAULT_STYLE = {'color': '#ab4938', 'width': 4, 'fill': False, 'size': 22, 'bg': False, 'level': 2}
HISTORY_LIMIT = 100
MIN_CROP = 8.0


def _copy(obj):
    out = {'id': obj['id'], 'type': obj['type'], 'geometry': dict(obj['geometry']), 'style': dict(obj['style'])}
    if 'text' in obj:
        out['text'] = obj['text']
    return out


class Document:
    """Liste d'objets {id,type,geometry,style[,text]} du plus bas au plus haut, zone de capture (`crop`) et historique annuler/rétablir.
    Les points d'un tracé sont des tuples immuables : les instantanés de l'historique les partagent, la mémoire reste bornée."""

    def __init__(self):
        self.objects = []
        self.crop = None
        self.selected = None
        self.next_id = 1
        self.undo_stack = []
        self.redo_stack = []
        self._base = None
        self._depth = 0

    # --- historique : un geste = une entrée -------------------------------------------------------------------------
    def _snapshot(self):
        return ([_copy(o) for o in self.objects], self.crop, self.selected, self.next_id)

    def _restore(self, snap):
        self.objects = [_copy(o) for o in snap[0]]
        self.crop, self.selected, self.next_id = snap[1], snap[2], snap[3]

    @staticmethod
    def _same(a, b):
        return a[0] == b[0] and a[1] == b[1] and a[3] == b[3]

    def begin(self):
        if self._depth == 0:
            self._base = self._snapshot()
        self._depth += 1

    def commit(self):
        if self._depth == 0:
            return False
        self._depth -= 1
        if self._depth:
            return False
        base, self._base = self._base, None
        if self._same(base, self._snapshot()):
            return False
        self.undo_stack.append(base)
        del self.undo_stack[:-HISTORY_LIMIT]
        self.redo_stack.clear()
        return True

    def abort(self):
        """Abandonne le geste en cours sans trace dans l'historique."""
        if self._depth:
            self._restore(self._base)
            self._base, self._depth = None, 0

    @property
    def in_gesture(self):
        return self._depth > 0

    def undo(self):
        if self._depth or not self.undo_stack:
            return False
        self.redo_stack.append(self._snapshot())
        self._restore(self.undo_stack.pop())
        return True

    def redo(self):
        if self._depth or not self.redo_stack:
            return False
        self.undo_stack.append(self._snapshot())
        self._restore(self.redo_stack.pop())
        return True

    # --- objets ------------------------------------------------------------------------------------------------------
    def get(self, oid):
        return next((o for o in self.objects if o['id'] == oid), None)

    def current(self):
        return self.get(self.selected)

    def add(self, kind, geometry, style=None, text=None):
        if kind not in TYPES:
            raise ValueError(f'type inconnu : {kind}')
        self.begin()
        obj = {'id': self.next_id, 'type': kind, 'geometry': dict(geometry), 'style': {**DEFAULT_STYLE, **(style or {})}}
        if kind == 'text':
            obj['text'] = text or ''
        self.next_id += 1
        self.objects.append(obj)
        self.selected = obj['id']
        self.commit()
        return obj

    def step_numbers(self):
        """Numéros des pastilles : suite 1..n dans l'ordre de création, recalculée à chaque suppression."""
        steps = sorted((o for o in self.objects if o['type'] == 'step'), key=lambda o: o['id'])
        return {o['id']: i + 1 for i, o in enumerate(steps)}

    def hit(self, x, y, tol=6.0):
        for obj in reversed(self.objects):
            if geo.hit(obj['type'], obj['geometry'], obj['style'], x, y, tol):
                return obj
        return None

    def handle_at(self, obj, x, y, tol=8.0):
        best, best_d = None, tol
        for name, (hx, hy) in geo.handles_for(obj['type'], obj['geometry']).items():
            d = max(abs(hx - x), abs(hy - y))
            if d <= best_d:
                best, best_d = name, d
        return best

    def select(self, oid):
        self.selected = oid if self.get(oid) else None

    # --- modifications (chacune est un geste, ou s'insère dans le geste ouvert) -------------------------------------------
    def set_geometry(self, oid, geometry):
        obj = self.get(oid)
        if obj:
            obj['geometry'] = dict(geometry)

    def move_from(self, oid, base, dx, dy):
        obj = self.get(oid)
        if obj:
            obj['geometry'] = geo.translate(obj['type'], base, dx, dy)

    def resize_from(self, oid, base, handle, x, y, keep_ratio=False):
        obj = self.get(oid)
        if obj:
            obj['geometry'] = geo.resize(obj['type'], base, handle, x, y, keep_ratio)
            return obj['geometry']
        return None

    def nudge(self, dx, dy):
        obj = self.current()
        if not obj:
            return False
        self.begin()
        obj['geometry'] = geo.translate(obj['type'], obj['geometry'], dx, dy)
        self.commit()
        return True

    def delete(self):
        obj = self.current()
        if not obj:
            return False
        self.begin()
        self.objects = [o for o in self.objects if o['id'] != obj['id']]
        self.selected = None
        self.commit()
        return True

    def duplicate(self, offset=12.0):
        obj = self.current()
        if not obj:
            return None
        self.begin()
        copy = _copy(obj)
        copy['id'] = self.next_id
        self.next_id += 1
        copy['geometry'] = geo.translate(copy['type'], copy['geometry'], offset, offset)
        self.objects.append(copy)
        self.selected = copy['id']
        self.commit()
        return copy

    def reorder(self, where):
        """where : 'up', 'down', 'front', 'back' (ordre d'empilement de l'objet sélectionné)."""
        obj = self.current()
        if not obj:
            return False
        i = self.objects.index(obj)
        j = {'up': min(i + 1, len(self.objects) - 1), 'down': max(i - 1, 0), 'front': len(self.objects) - 1, 'back': 0}[where]
        if i == j:
            return False
        self.begin()
        self.objects.insert(j, self.objects.pop(i))
        self.commit()
        return True

    def set_style(self, **changes):
        obj = self.current()
        if not obj:
            return False
        self.begin()
        obj['style'].update(changes)
        self.commit()
        return True

    def set_text(self, oid, text):
        obj = self.get(oid)
        if obj and obj['type'] == 'text':
            obj['text'] = text

    # --- zone de capture (« crop ») --------------------------------------------------------------------------------------
    def set_crop(self, rect):
        self.begin()
        self.crop = tuple(float(v) for v in rect) if rect is not None else None
        self.commit()

    def resize_crop(self, base, handle, x, y, area):
        """Redimensionne la zone par une de ses 8 poignées, bornée à `area` (l'écran)."""
        ax, ay, aw, ah = area
        x, y = max(ax, min(ax + aw, x)), max(ay, min(ay + ah, y))
        rect = geo.resize_rect(base, handle, x, y)
        self.crop = rect if rect[2] >= MIN_CROP and rect[3] >= MIN_CROP else self.crop

    def move_crop(self, base, dx, dy, area):
        self.crop = geo.clamp_rect((base[0] + dx, base[1] + dy, base[2], base[3]), area)
