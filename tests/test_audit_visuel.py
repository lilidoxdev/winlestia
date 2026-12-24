"""Défauts de l'audit visuel : dates par langue, verrouillage sur petit écran, texte sur voile noir, pluriels."""
import json
import re

import pytest

from test_qml_runtime import FRONT, bridge, messages, pump, qapp, shell  # noqa: F401  (fixtures)
from PySide6.QtQml import QQmlComponent, QQmlEngine
from PySide6.QtTest import QTest

import custom_palette

QML = FRONT / 'qml'


@pytest.mark.parametrize('lang, attendu', [
    ('fr', 'mercredi 23 déc.'), ('en', 'Wednesday Dec 23'), ('es', 'miércoles 23 dic'), ('ru', 'среда 23 дек.')])
def test_dates_follow_the_chosen_language(qapp, lang, attendu):
    source = (QML / 'qs/services/Time.qml').read_text(encoding='utf-8')
    function = re.search(r'\n    function formatDate\(.*?\n    \}\n', source, re.S).group(0)
    engine = QQmlEngine()
    engine.rootContext().setContextProperty('Bridge', {'language': lang})
    component = QQmlComponent(engine)
    component.setData(f'''import QtQml
QtObject {{
    {function}
    property string out: formatDate(new Date(2026, 11, 23, 12), "dddd d MMM")
}}'''.encode(), '')
    obj = component.create()
    assert obj, component.errorString()
    assert obj.property('out').rstrip('.') == attendu.rstrip('.')


@pytest.mark.parametrize('bg, text', [('#fbf1ef', '#221a1a'), ('#e8f0ee', '#10201d'), ('#ffffff', '#000000')])
def test_light_palette_text_is_readable_on_the_black_veil(bg, text):
    palette = custom_palette.make_palette({'background': bg, 'text': text})['palette']
    assert custom_palette.luminance(bg) > 0.35
    color = palette['m3inverseOnSurface']
    # .75 est la plus faible opacité passée à Colours.onVeil.
    faded = custom_palette.blend('#000000', color, .75)
    assert (custom_palette.luminance(faded) + .05) / .05 >= 4.5


@pytest.mark.parametrize('width, height', [(1280, 720), (1366, 768)])
def test_lock_content_fits_in_its_card(qapp, bridge, shell, width, height):
    bridge.update_state({'state': {'lock': {'locked': True, 'busy': False, 'error': '', 'user': 'Camille',
                                            'hasPassword': True}}})
    pump(qapp, 30)
    try:
        window = next(w for w in qapp.allWindows() if w.metaObject().className().startswith('LockScreen'))
        window.setWidth(width)
        window.setHeight(height)
        QTest.qWait(2500)  # laisse finir l’animation d’ouverture de la carte

        def walk(item):
            yield item
            for child in item.childItems():
                yield from walk(child)

        content = next(i for i in walk(window.contentItem())
                       if i.metaObject().className().startswith('LockContent'))
        # La carte finale vaut heightMult × hauteur d'écran (cible de l'animation d'ouverture).
        card = content.parentItem()
        card.setImplicitHeight(height * window.property('heightMult'))
        card.setImplicitWidth(height * window.property('heightMult') * window.property('ratio'))
        pump(qapp, 30)
        assert content.property('neededHeight') > 0
        assert content.property('neededHeight') <= content.height() + 1
        assert content.height() * content.property('fit') <= card.height()
    finally:
        bridge.update_state({'state': {'lock': {'locked': False}}})
        pump(qapp)


def test_window_count_is_a_real_plural_in_every_language():
    for name in ('DockMenu.qml', 'WindowOverview.qml'):
        source = (QML / name).read_text(encoding='utf-8')
        assert 'qsTr("%1 fenêtre")' in source and 'qsTr("%1 fenêtres")' in source
        assert 'fenêtre(s)")' not in source
    for lang in ('fr', 'en', 'es', 'ru'):
        table = json.loads((FRONT / 'i18n' / f'{lang}.json').read_text(encoding='utf-8'))
        assert table['%1 fenêtre'].strip() and table['%1 fenêtres'].strip()
