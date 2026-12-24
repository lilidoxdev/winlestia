# Chaque qsTr("...") des fichiers QML listés, chaque texte des Winjets intégrés et chaque littéral Python passé à la table
# doit avoir une traduction non vide dans toutes les langues.
import ast
import json
import re
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[1]
QML = ROOT / 'src' / 'frontend' / 'qml'
I18N = ROOT / 'src' / 'frontend' / 'i18n'
FRONTEND = ROOT / 'src' / 'frontend'
BUILTIN = ROOT / 'src' / 'winjets' / 'builtin'
LANGS = ('fr', 'en', 'es', 'ru')

# Fichiers dont tous les qsTr doivent être traduits (chemins relatifs à src/frontend/qml). Liste simple : on peut y ajouter des fichiers.
COVERED_QML = [
    'settings/PagePersonalisation.qml',
    'settings/OptionPreview.qml',
    'settings/SettingsIndex.qml',
    'Tutorial.qml',
    'TutorialCard.qml',
    'KeyCap.qml',
    'settings/SystemPreview.qml',
    'settings/PagePreview.qml',
    'settings/PageDocks.qml',
    'settings/PageShortcuts.qml',
    'settings/PageMedia.qml',
    'settings/PageApps.qml',
    'settings/PageFiles.qml',
    'settings/PageGeneral.qml',
    'settings/PageLock.qml',
    'DockClockPanel.qml',
]

# Littéral de chaîne QML (guillemets simples ou doubles, échappements compris) passé à qsTr(...).
_QSTR = re.compile(r"""\bqsTr\(\s*(?P<q>["'])(?P<body>(?:\\.|(?!(?P=q)).)*)(?P=q)\s*[,)]""", re.S)
_ESCAPES = {'n': '\n', 't': '\t', 'r': '\r', 'b': '\b', 'f': '\f', '0': '\0'}


def _unescape(body):
    return re.sub(
        r'\\(?:u([0-9a-fA-F]{4})|(.))',
        lambda m: chr(int(m.group(1), 16)) if m.group(1) else _ESCAPES.get(m.group(2), m.group(2)),
        body,
        flags=re.S,
    )


def extract_qstr(text):
    """Tous les littéraux passés à qsTr(), dans l'ordre, sans doublon."""
    seen = []
    # Un long texte peut être coupé en littéraux concaténés, un par ligne : on les recolle.
    text = re.sub(r'"[ \t]*\r?\n\s*\+ "', '', text)
    for m in _QSTR.finditer(text):
        s = _unescape(m.group('body'))
        if s not in seen:
            seen.append(s)
    return seen


def _tables():
    return {lang: json.loads((I18N / f'{lang}.json').read_text(encoding='utf-8')) for lang in LANGS}


def test_extract_handles_quotes_and_escapes():
    src = r'''a: qsTr("Dis \"bonjour\" %1") b: qsTr('l\'été') d: qsTr("deux\nlignes", "ctx")'''
    assert extract_qstr(src) == ['Dis "bonjour" %1', "l'été", 'deux\nlignes']


@pytest.mark.parametrize('rel', COVERED_QML)
def test_qml_strings_are_translated(rel):
    path = QML / rel
    assert path.exists(), rel
    keys = extract_qstr(path.read_text(encoding='utf-8'))
    tables = _tables()
    missing = [(lang, k) for lang in LANGS for k in keys if not str(tables[lang].get(k, '')).strip()]
    assert not missing, missing


@pytest.mark.parametrize('name', ['OptionPreview.qml', 'PagePersonalisation.qml'])
def test_no_hardcoded_colour(name):
    text = (QML / 'settings' / name).read_text(encoding='utf-8')
    assert not re.search(r'["\']#[0-9a-fA-F]{3,8}["\']', text)
    assert not re.search(r'#[0-9a-fA-F]{3,8}\b', text)
    # Qt.rgba / Qt.rgb avec des nombres littéraux seulement (Qt.alpha(palette, x) reste permis).
    assert not re.search(r'Qt\.rgba?\(\s*[0-9.]+\s*,', text)


# Symboles boursiers et sigles : identiques dans toutes les langues.
INVARIANT = {'AAPL', 'MSFT', '^GSPC', 'RAM'}
_WIDGET_KEYS = ('name', 'description', 'text', 'label', 'title', 'subtitle', 'trailing', 'placeholder', 'emptyText')


def extract_winjet(node):
    """Textes affichés d'un manifest.json / widget.json : hors icônes, symboles et gabarits sans mot."""
    seen = []

    def walk(o):
        if isinstance(o, list):
            for v in o:
                walk(v)
            return
        if not isinstance(o, dict):
            return
        for k, v in o.items():
            if k not in _WIDGET_KEYS or not isinstance(v, str):
                walk(v)
                continue
            # Dans une liste, title/subtitle/trailing nomment un champ des données ; les glyphes sont des noms d'icônes.
            if (o.get('type') == 'list' and k in ('title', 'subtitle', 'trailing')) or o.get('style') in ('icon', 'glyph'):
                continue
            if v not in INVARIANT and re.search(r'[^\W\d_]', re.sub(r'\{\{.*?\}\}', '', v)) and v not in seen:
                seen.append(v)

    walk(node)
    return seen


def extract_python(text):
    """Littéraux passés à QCoreApplication.translate('', ...) ou search.tr(...), branches conditionnelles comprises."""
    seen = []
    for call in ast.walk(ast.parse(text)):
        if not isinstance(call, ast.Call):
            continue
        name = getattr(call.func, 'attr', getattr(call.func, 'id', ''))
        index = {'translate': 1, 'tr': 0, '_tr': 0}.get(name)
        if index is None or len(call.args) <= index:
            continue
        if name == 'translate' and not (isinstance(call.args[0], ast.Constant) and call.args[0].value == ''):
            continue
        arg = call.args[index]
        branches = [arg.body, arg.orelse] if isinstance(arg, ast.IfExp) else getattr(arg, 'values', [arg])
        for node in branches:
            if isinstance(node, ast.Constant) and isinstance(node.value, str) and node.value not in seen:
                seen.append(node.value)
    return seen


def _missing(keys):
    tables = _tables()
    return [(lang, k) for lang in LANGS for k in keys if not str(tables[lang].get(k, '')).strip()]


@pytest.mark.parametrize('package', sorted(p.name for p in BUILTIN.iterdir() if (p / 'manifest.json').exists()))
def test_builtin_winjet_strings_are_translated(package):
    keys = []
    for name in ('manifest.json', 'widget.json'):
        keys += extract_winjet(json.loads((BUILTIN / package / name).read_text(encoding='utf-8')))
    missing = _missing(keys)
    assert not missing, missing


def test_python_strings_are_translated():
    keys = []
    for path in sorted(FRONTEND.glob('*.py')):
        keys += extract_python(path.read_text(encoding='utf-8-sig'))
    assert 'Sur batterie' in keys and 'Appairer' in keys
    missing = _missing(keys)
    assert not missing, sorted(set(missing))


def test_link_device_labels_go_through_the_table():
    source = (FRONTEND / 'bridge_link.py').read_text(encoding='utf-8')
    assert {'Appairer', 'Réception', 'Envoi'} <= set(extract_python(source))
