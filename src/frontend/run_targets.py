# Python 3.12 / Windows 11. Chemins, adresses et commandes saisis dans le lanceur, à la manière de Win+R.
# Analyse seule : rien n'est ouvert ici et aucune saisie ne passe par un interpréteur de commandes. Pendant la frappe,
# aucun partage réseau n'est contacté et seuls les disques fixes et les disques en mémoire sont interrogés.
import ctypes, functools, os, re, stat

# Les commandes avec arguments partent par le type « run » de bridge_palette.py (os.startfile, sans interpréteur).
RUN_WITH_ARGUMENTS = True

LOCAL_DRIVES = (3, 6)  # DRIVE_FIXED, DRIVE_RAMDISK
NO_DRIVE = 1
COMMAND_EXT = ('.com', '.exe', '.bat', '.cmd')
NAMED_EXT = COMMAND_EXT + ('.msc', '.cpl')  # Win+R exige l'extension pour les consoles et le Panneau de configuration
RUN_EXT = NAMED_EXT + ('.msi', '.vbs', '.scr')
# Agissent sur la session sans rien demander : jamais proposés. L'extinction passe par la ligne de session, qui confirme.
NEVER_RUN = frozenset(('logoff', 'tsdiscon', 'shutdown'))
LINKS = (stat.IO_REPARSE_TAG_SYMLINK, stat.IO_REPARSE_TAG_MOUNT_POINT)

URL = re.compile(r'(?:https?://[^\s/?#]+\S*|mailto:[^\s@]+@\S+)', re.I)
DOMAIN = re.compile(
    r'(?:[a-z0-9à-ÿ](?:[a-z0-9à-ÿ-]*[a-z0-9à-ÿ])?\.)+'
    r'(?:fr|com|net|org|io|eu|be|ch|ca|de|es|it|uk|ru|us|info|dev|app|gov|edu|tv|me|co|ai|gg|рф)'
    r'(?::\d{1,5})?(?:[/?#]\S*)?',
    re.I,
)
SETTINGS = re.compile(r'ms-settings:[a-z0-9-]+', re.I)
SHELL = re.compile(r'shell:(::\{[0-9a-f-]{36}\}|[\w. ]+)(?:\\[^<>"|?*]*)?', re.I)
UNC = re.compile(r'[\\/]{2}[^\\/?.*<>|"\s][^\\/<>|"?*]*(?:[\\/][^<>|"?*]*)?')
DRIVE = re.compile(r'[a-z]:(?:[\\/][^<>|"?*]*)?', re.I)
VARIABLE = re.compile(r'%([^%\\/]+)%')
COMMAND = re.compile(r'(?:"([^"]+)"|(\S+))(?:\s+(.*))?')

_offered = set()


def offer(target=None):
    # Seule la cible de la dernière recherche peut être ouverte : le pont la vérifie avant os.startfile.
    _offered.clear()
    if target:
        _offered.add(target)


def offered(target):
    return target in _offered


def drive_type(letter):
    # Lit la table des lecteurs de Windows, sans accéder au support ni au serveur.
    return ctypes.windll.kernel32.GetDriveTypeW(letter + ':\\')


def system_dirs():
    root = os.environ.get('SystemRoot', 'C:\\Windows')
    return [os.path.join(root, 'System32'), root]


def app_path(name):
    # « App Paths » : les programmes que Win+R trouve sans qu'ils soient dans PATH.
    import winreg
    for hive in (winreg.HKEY_CURRENT_USER, winreg.HKEY_LOCAL_MACHINE):
        try:
            value = winreg.QueryValue(hive, 'Software\\Microsoft\\Windows\\CurrentVersion\\App Paths\\' + name)
        except OSError:
            continue
        if value:
            return os.path.expandvars(value.strip().strip('"'))
    return None


@functools.lru_cache(maxsize=1)
def shell_names():
    # Noms acceptés après « shell: » sur ce PC.
    import winreg
    names = set()
    try:
        with winreg.OpenKey(
            winreg.HKEY_LOCAL_MACHINE, r'SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\FolderDescriptions'
        ) as root:
            for index in range(winreg.QueryInfoKey(root)[0]):
                try:
                    with winreg.OpenKey(root, winreg.EnumKey(root, index)) as folder:
                        names.add(winreg.QueryValueEx(folder, 'Name')[0].lower())
                except OSError:
                    continue
    except OSError:
        pass
    return frozenset(names)


def probe(path):
    # 'dir', 'file', 'unverified' (non interrogé) ou None (absent). Les liens sont repérés composant par composant,
    # avant d'être suivis : l'un d'eux peut mener à un partage.
    if path[:2] in ('\\\\', '//'):
        return 'unverified'
    kind = drive_type(path[0])
    if kind == NO_DRIVE:
        return None
    if kind not in LOCAL_DRIVES:
        return 'unverified'
    current, info = path[:2] + '\\', None
    try:
        for part in [''] + [p for p in re.split(r'[\\/]+', path[2:]) if p]:
            current = os.path.join(current, part) if part else current
            info = os.lstat(current)
            if getattr(info, 'st_reparse_tag', 0) in LINKS:
                return 'unverified'
    except (OSError, ValueError):
        return None
    return 'dir' if stat.S_ISDIR(info.st_mode) else 'file'


def expand(text):
    # %VARIABLE% et ~ seulement : os.path.expandvars toucherait aussi aux « $ » (C:\$Recycle.Bin).
    environment = {key.upper(): value for key, value in os.environ.items()}
    text = VARIABLE.sub(lambda m: environment.get(m.group(1).upper(), m.group(0)), text)
    if text == '~' or text.startswith(('~\\', '~/')):
        text = os.path.expanduser(text)
    return text


@functools.lru_cache(maxsize=4)
def _path_dirs(value):
    found = []
    for entry in value.split(os.pathsep):
        folder = expand(entry.strip().strip('"'))
        if DRIVE.fullmatch(folder) and probe(folder) == 'dir':
            found.append(folder)
    return tuple(found)


@functools.lru_cache(maxsize=256)
def _listing(folder, modified):
    # Exécutables d'un dossier, relus quand sa date de modification change : un appel disque par dossier et par frappe,
    # au lieu d'un par dossier et par extension.
    try:
        with os.scandir(folder) as found:
            return frozenset(f.name.lower() for f in found if f.name.lower().endswith(NAMED_EXT) and f.is_file())
    except OSError:
        return frozenset()


def never_run(path):
    # Nom de base, avec ou sans extension ; Windows ignore les points et espaces finaux.
    stem, extension = os.path.splitext(os.path.basename(path.replace('/', '\\')).lower().rstrip(' .'))
    return (stem if extension in NAMED_EXT else stem + extension) in NEVER_RUN


def resolve(token):
    # Chemin complet de l'exécutable désigné par le premier mot, ou None. Ni le dossier courant ni les dossiers réseau
    # de PATH ne sont consultés.
    token = expand(token)
    if DRIVE.fullmatch(token):
        ok = not never_run(token) and token.lower().endswith(RUN_EXT) and probe(token) == 'file'
        return os.path.normpath(token) if ok else None
    if not re.fullmatch(r'[A-Za-z0-9_.+-]{2,64}', token) or token.endswith('.'):
        return None
    if never_run(token):
        return None
    extension = os.path.splitext(token.lower())[1]
    names = [token] if extension in NAMED_EXT else [token + e for e in COMMAND_EXT]
    for folder in [*system_dirs(), *_path_dirs(os.environ.get('PATH', ''))]:
        try:
            listing = _listing(folder, os.stat(folder).st_mtime_ns)
        except OSError:
            continue
        for name in names:
            if name.lower() in listing:
                return os.path.join(folder, name)
    for name in names:
        path = app_path(name)
        if path and DRIVE.fullmatch(path) and probe(path) == 'file':
            return path
    return None


def detect(raw, language='fr'):
    # Ligne « Ouvrir » ou « Exécuter » correspondant à la saisie, ou None.
    from search import tr
    text = raw.strip()
    if not text or len(text) > 2048 or any(ord(c) < 32 for c in text):
        return None

    def row(target, verb, comment, icon, label=None):
        sentence = tr('Exécuter %1', language) if verb == 'run' else tr('Ouvrir %1', language)
        return {
            'id': target,
            'name': sentence.replace('%1', label or target),
            'comment': comment,
            'icon': icon,
            'kind': 'setting',  # le pont ouvre l'identifiant avec os.startfile, après settings_uri_known()
        }

    plain = text[1:-1].strip() if len(text) > 1 and text[0] == text[-1] == '"' else text
    if URL.fullmatch(plain):
        return row(plain, 'open', tr('Adresse Internet', language), 'language')
    if SETTINGS.fullmatch(plain):
        return row(plain, 'run', tr('Commande Windows', language), 'settings')
    shell = SHELL.fullmatch(plain)
    if shell:
        name = shell.group(1).lower()
        if name.startswith('::') or name in shell_names():
            return row(plain, 'open', tr('Dossier', language), 'folder_open')
        return None
    path = expand(plain)
    if UNC.fullmatch(path) or DRIVE.fullmatch(path):
        path = os.path.normpath(path + '\\' if len(path) == 2 else path)
        if never_run(path):
            return None
        found = probe(path)
        if found == 'unverified':
            comment = 'Partage réseau, non vérifié' if path.startswith('\\\\') else 'Emplacement non vérifié'
            return row(path, 'open', tr(comment, language), 'folder_open')
        if found == 'dir':
            return row(path, 'open', tr('Dossier', language), 'folder_open')
        if found == 'file':
            if path.lower().endswith(RUN_EXT):
                return row(path, 'run', tr('Commande Windows', language), 'terminal')
            return row(path, 'open', tr('Fichier', language), 'draft')
    match = COMMAND.fullmatch(text)
    arguments = (match.group(3) or '').strip() if match else ''
    if match and (RUN_WITH_ARGUMENTS or not arguments):
        target = resolve(match.group(1) or match.group(2))
        if target:
            if not arguments:
                return row(target, 'run', target, 'terminal', text)
            if RUN_WITH_ARGUMENTS:
                return {**row(target, 'run', target, 'terminal', text), 'kind': 'run', 'arguments': arguments}
            return None
    if DOMAIN.fullmatch(plain):
        return row('https://' + plain, 'open', tr('Adresse Internet', language), 'language', plain)
    return None
