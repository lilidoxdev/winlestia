# Python 3.12 / wallpaper_theme.py / Windows. Material You à partir du fond réellement affiché. Piloté par événements
# : le backend incrémente wallpaperRevision, on re-résout une fois (temporisé).
import json, subprocess, sys
from pathlib import Path
import os
from collections import OrderedDict
from concurrent.futures import ThreadPoolExecutor
from PySide6.QtCore import QObject, QTimer, Signal

import wallpaper_sources


def _in_process(request):
    import chromatic_palette  # repli : calcul dans le processus comme avant

    if request.get('op') == 'images':
        return chromatic_palette.palette_from_images(
            list(request['images']),
            background=request['background'],
            previous_dark=request.get('previous_dark'),
            slot=request.get('slot'),
            source=request.get('source', ''),
        )
    return chromatic_palette.generate_palette(request.get('path', ''), request['background'])


def _palette(request):
    # numpy/PIL/material_color_utilities restent hors du frontend résident : la palette est calculée dans un fils de
    # courte durée (palette_child.py) qui les libère en sortant.
    if getattr(sys, 'frozen', False):
        return _in_process(request)
    python = Path(sys.executable)
    python = python.with_name('python.exe') if python.with_name('python.exe').exists() else python
    try:
        done = subprocess.run(
            [str(python), str(Path(__file__).resolve().with_name('palette_child.py')), json.dumps(request)],
            stdin=subprocess.DEVNULL,
            capture_output=True,
            timeout=90,
            creationflags=0x08000000,
        )
    except (OSError, subprocess.TimeoutExpired):
        return _in_process(request)
    if done.returncode:
        if b'ModuleNotFoundError' in done.stderr or b'ImportError' in done.stderr:
            return _in_process(request)
        raise RuntimeError('palette child failed: ' + done.stderr.decode('utf-8', 'replace').strip()[-300:])
    return json.loads(done.stdout.decode('utf-8'))


def first_image(images):
    return str(images[0]) if images and images[0] else ''


def generate_palette(path='', background='#182025'):
    return _palette({'op': 'generate', 'path': path, 'background': background})


class WallpaperTheme(QObject):
    changed = Signal()
    result = Signal(dict)

    def __init__(self, parent=None):
        super().__init__(parent)
        self.executor = ThreadPoolExecutor(max_workers=1, thread_name_prefix='Panneaux Palette')
        self.cache = OrderedDict()
        self.monitors = []
        self.signature = None
        self.closed = False
        self.generation = 0
        self.pending = False
        self.again = False
        self.client = None
        self.captures = OrderedDict()
        self.revision = None
        self.requested = set()
        self.suppressed = set()
        self.static_changed = False
        self.paths = None
        self.dark_state = OrderedDict()
        self.result.connect(self.accept)
        self.debounce = QTimer(self)
        self.debounce.setSingleShot(True)
        self.debounce.setInterval(300)
        self.debounce.timeout.connect(self.resolve)

    def update(self, monitors, revision=None, client=None):
        # Appelée à chaque message d'état ; coûte une comparaison de tuples. Un vrai changement (révision ou chemins
        # de moniteur) arme un unique délai de 300 ms.
        if self.closed:
            return
        if client is not None:
            self.client = client
        signature = (
            revision,
            tuple((m.get('name'), m.get('path'), m.get('modified'), m.get('background')) for m in monitors),
        )
        if signature == self.signature:
            return
        paths = tuple((m.get('name'), m.get('path')) for m in monitors)
        if self.paths is not None and paths != self.paths:
            # l'image Windows a changé (sélecteur, application Paramètres) : elle l'emporte maintenant sur une config
            # de fond animé qui n'a pas changé d'elle-même
            self.static_changed = True
        self.paths = paths
        self.signature = signature
        self.revision = revision
        self.monitors = monitors
        self.debounce.start()

    def captured(self, reply):
        # Réponse de la capture ponctuelle du backend sur l'hôte animé ; on la retient pour la révision courante et on
        # re-résout.
        if self.closed or not isinstance(reply, dict):
            return
        self.captures[reply.get('token')] = reply.get('path', '') if reply.get('ok') else ''
        self.captures.move_to_end(reply.get('token'))
        while len(self.captures) > 8:
            self.captures.popitem(last=False)
        self.debounce.start()

    def resolve(self):
        if self.closed:
            return
        if self.pending:
            self.again = True
            return
        self.pending = True
        self.generation += 1
        generation = self.generation
        monitors = list(self.monitors)
        revision = self.revision

        def work():
            results = {}
            try:
                sources = wallpaper_sources.resolve(monitors)
                if self.static_changed:
                    self.static_changed = False
                    self.suppressed |= {
                        s.key for s in sources.values() if s.provider not in ('Windows', 'Slideshow', 'Spotlight')
                    }
                for n, s in list(sources.items()):
                    if s.key in self.suppressed:
                        sources[n] = wallpaper_sources.windows_source(
                            wallpaper_sources.default_bases(),
                            next((m for m in monitors if m.get('name') == n), {'name': n}),
                            wallpaper_sources.background_type(),
                        )
                if len(self.suppressed) > 16:
                    self.suppressed.clear()
                for monitor in monitors or [{'name': ''}]:
                    name = monitor.get('name', '')
                    source = sources[name]
                    background = monitor.get('background', '#182025')
                    if source.needs_capture:
                        token = f'{source.key}:{revision}'
                        if token not in self.captures and token not in self.requested and self.client is not None:
                            self.requested.add(token)
                            self.client.commands.put(
                                {
                                    'command': 'wallpaperCapture',
                                    'args': dict(
                                        {'token': token},
                                        **(
                                            {
                                                'x': source.rect[0],
                                                'y': source.rect[1],
                                                'w': source.rect[2],
                                                'h': source.rect[3],
                                            }
                                            if source.rect
                                            else {}
                                        ),
                                    ),
                                }
                            )
                        shot = self.captures.get(token)
                        if shot:
                            source.images = [shot]
                            source.key = token
                            source.modified = wallpaper_sources._mtime(shot)
                        else:
                            source = wallpaper_sources.windows_source(
                                wallpaper_sources.default_bases(), monitor, 0
                            )  # jusqu'à l'arrivée de la capture (ou si elle est noire)
                    key = (source.key, source.modified, background)
                    if key not in self.cache:
                        images = wallpaper_sources.representative_images(source)
                        try:
                            self.cache[key] = self.analyze(images, background, source, name)
                        except Exception:
                            self.cache[key] = generate_palette('', background)
                        self.cache[key] = {**self.cache[key], 'image': first_image(images)}
                    cached = self.cache[key].get('image')
                    if cached is None or (cached and not os.path.isfile(cached)):
                        # Cache sans ce champ, ou image extraite disparue : une seule nouvelle extraction.
                        images = wallpaper_sources.representative_images(source)
                        self.cache[key] = {**self.cache[key], 'image': first_image(images)}
                    self.cache.move_to_end(key)
                    entry = dict(self.cache[key])
                    entry['provider'] = source.provider
                    # Image réellement posée, pour le verre (bridge_glass) ; une capture est déjà composée à l'écran.
                    entry['imageStamp'] = source.modified
                    entry['imageFit'] = (
                        'stretch' if source.needs_capture and source.images
                        else 'windows' if source.provider in ('Windows', 'Slideshow', 'Spotlight') else 'fill'
                    )
                    if source.provider not in ('Windows', 'Slideshow', 'Spotlight'):
                        entry['source'] = source.label
                    results[name] = entry
                while len(self.cache) > 24:
                    self.cache.popitem(last=False)
                if len(self.requested) > 32:
                    self.requested.clear()
            finally:
                if not self.closed:
                    self.result.emit({'generation': generation, 'themes': results})

        self.executor.submit(work)

    def analyze(self, images, background, source, slot=''):
        # Une ou plusieurs images -> palette_from_images dans le fils ; la mémoire d'hystérésis clair/sombre (par
        # emplacement de moniteur, <=16) reste ici et lui est transmise.
        images = [i for i in images if i]
        if not images:
            return generate_palette('', background)
        slot = str(slot)
        result = _palette(
            {
                'op': 'images',
                'images': [str(i) for i in images],
                'background': background,
                'slot': slot,
                'previous_dark': self.dark_state.get(slot),
                'source': source.label,
            }
        )
        self.dark_state.pop(slot, None)
        self.dark_state[slot] = result['dark']
        while len(self.dark_state) > 16:
            self.dark_state.popitem(last=False)
        return result

    def accept(self, result):
        self.pending = False
        again, self.again = self.again, False
        if (
            result['generation'] == self.generation
            and not self.closed
            and getattr(self, 'themes', {}) != result['themes']
        ):
            self.themes = result['themes']
            self.changed.emit()
        if again and not self.closed:
            self.debounce.start()

    def for_screen(self, name):
        themes = getattr(self, 'themes', {})
        return themes.get(name, next(iter(themes.values()), {}))

    def stop(self):
        self.closed = True
        self.debounce.stop()
        self.executor.shutdown(wait=False, cancel_futures=True)
