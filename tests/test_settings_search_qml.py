# Recherche des paramètres : un résultat « raccourci » ou « réseau social » ouvre la page qui contient la ligne.
import pytest
from PySide6.QtCore import QMetaObject

from test_dashboard_fit_qml import settle, walk
from test_qml_runtime import bridge, fautes, messages, open_mode, qapp, shell  # noqa: F401


@pytest.mark.parametrize('word,page', (('zorglubraccourci', 'raccourcis'),
                                       ('zorglubreseau', 'panneaux')))
def test_search_result_opens_its_page(qapp, bridge, shell, word, page):
    root, journal = shell
    start = len(journal)
    state = bridge._state
    saved = {k: state[k] for k in ('settings', 'social') if k in state}
    state['settings'] = {**state.get('settings', {}),
                         'shortcuts': [{'id': 'essai', 'label': 'zorglubraccourci', 'group': 'Essai', 'combo': 'Win+Z',
                                       'defaultCombo': 'Win+Z', 'configurable': True, 'active': True}]}
    state['social'] = {**state.get('social', {}), 'networks': [{'id': 'essai', 'name': 'zorglubreseau'}]}
    bridge.settingsChanged.emit()
    bridge.socialChanged.emit()
    try:
        open_mode(root, 'settings')
        settle(qapp)
        nodes = list(walk(root.contentItem()))
        settings = next(i for i in nodes if i.metaObject().className().startswith('SettingsRoot'))
        search = next(i for i in nodes if i.objectName() == 'navSearch')
        search.setProperty('text', word)
        settle(qapp, .6)
        result = next(i for i in walk(root.contentItem()) if i.objectName().startswith('navResult-'))
        QMetaObject.invokeMethod(result, 'activate')
        settle(qapp, 1.2)
        assert settings.property('current') == page
        assert not fautes(journal, start), fautes(journal, start)
    finally:
        open_mode(root, 'close')
        for key in ('settings', 'social'):
            state.pop(key, None)
        state.update(saved)
        bridge.settingsChanged.emit()
        bridge.socialChanged.emit()
        settle(qapp, .5)
