"""Signaux par section : une propriété QML du pont dont la valeur change doit émettre son signal, et rien ne part au repos."""
import copy
import os
import sys
import tempfile
from pathlib import Path
from types import SimpleNamespace

import pytest

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
os.environ.setdefault('WINLESTIA_DATA_DIR', tempfile.mkdtemp(prefix='wl-sections-'))

FRONT = Path(__file__).resolve().parent.parent / 'src' / 'frontend'
sys.path.insert(0, str(FRONT))

from PySide6.QtWidgets import QApplication  # noqa: E402

BASE = {
    'audioReadMs': 1.0,
    'diagnostics': {'cpuSeconds': 1},
    'settings': {'themeMode': 'dark'},
    'dark': True,
    'taskbarEnabled': True,
    'media': {'available': True, 'title': 'a', 'playing': True, 'position': 1.0, 'duration': 100.0},
    'controls': {'volume': 10},
    'audioMixer': {'ready': True},
}
# Une variation par clé d'état lue par le pont.
CHANGES = {
    'settings': {'themeMode': 'light', 'screenFrame': False, 'frameThickness': 20, 'glassOpacity': 0.5, 'dockVisible': False,
                 'bookmarksRailVisible': False, 'socialRailVisible': False, 'reducedEffects': True, 'dockAutoHide': False,
                 'dockFloating': True},
    'dark': False,
    'taskbarEnabled': False,
    'controls': {'volume': 20},
    'networkKind': 'ethernet',
    'audioMixer': {'ready': False},
    'quick': {'wifi': 1},
    'lock': {'locked': False, 'passwordSeq': 2},
    'social': {'muted': True},
    'bookmarks': {'busy': True},
    'link': {'enabled': True, 'name': 'pc'},
    'music': {'state': 'listening'},
    'peripherals': {'enabled': True},
    'virtualDesktops': {'count': 3},
    'trayMenu': {'active': True},
    'iconRevision': 4,
    'icons': {'a': 'b'},
    'performance': {'cpu': 1},
    'sysInfo': {'uptime': '2'},
    'taskbarStats': {'a': 1},
    'taskbarApps': [{'id': 'a'}],
    'runningApps': [{'id': 'a'}],
    'trayIcons': [{'id': 'a'}],
    'apps': [{'id': 'a', 'name': 'A'}],
    'favorites': [{'id': 'a', 'name': 'A'}],
    'recent': [{'id': 'a', 'name': 'A'}],
    'websites': [{'id': 'a', 'name': 'A'}],
    'profiles': [{'id': 'a', 'name': 'A'}],
    'clipboard': [{'id': 'a', 'text': 'x'}],
}


@pytest.fixture(scope='module')
def bridge():
    QApplication.instance() or QApplication([])
    import app_state
    from bridge_client import PipeClient
    from localization import Translator

    app_state.TRANSLATOR = app_state.TRANSLATOR or Translator(tempfile.mkdtemp(prefix='wl-lang-'))
    original = PipeClient.start
    PipeClient.start = lambda self, *a, **k: None
    from bridge import Bridge

    b = Bridge(SimpleNamespace(pipe='WinLestiaSectionsOffline', backend_pid=0, preview=True))
    PipeClient.start = original
    b.pointer.stop()
    b.action = lambda *a, **k: None
    yield b
    b.walltheme.stop()


def watched(bridge):
    """{propriété: (objet, nom du signal de notification)} pour les propriétés non constantes du pont et du lecteur."""
    found = {}
    for source in (bridge, bridge._player):
        meta = source.metaObject()
        for i in range(meta.propertyCount()):
            prop = meta.property(i)
            if prop.hasNotifySignal() and prop.name() != 'objectName':
                found[(source, prop.name())] = bytes(prop.notifySignal().name()).decode()
    return found


def emissions(bridge, state):
    """Envoie un état ; retourne les signaux émis et les propriétés qui ont changé sans être notifiées."""
    properties = watched(bridge)
    skip = {'pickX', 'pickY', 'position'}  # suivent le curseur / l'horloge
    before = {key: copy.deepcopy(key[0].property(key[1])) for key in properties if key[1] not in skip}
    seen, links = set(), []
    for source, signal in {(source, signal) for (source, _), signal in properties.items()} | {(bridge, 'changed')}:
        label = ('player.' if source is bridge._player else '') + signal
        slot = lambda *a, k=label: seen.add(k)  # noqa: E731
        getattr(source, signal).connect(slot)
        links.append((source, signal, slot))
    bridge.update_state({'state': copy.deepcopy(state)})
    for source, signal, slot in links:
        getattr(source, signal).disconnect(slot)
    missed = []
    for (source, name), value in before.items():
        label = ('player.' if source is bridge._player else '') + properties[(source, name)]
        now = source.property(name)
        if not isinstance(now, (str, int, float, bool, list, dict, type(None))):
            continue
        if now != value and label not in seen:
            missed.append(name)
    return seen, missed


def test_no_qml_property_notifies_on_the_global_signal(bridge):
    assert [name for (source, name), signal in watched(bridge).items() if source is bridge and signal == 'changed'] == []


@pytest.mark.parametrize('key', sorted(CHANGES))
def test_every_changed_value_is_notified(bridge, key):
    bridge.update_state({'state': copy.deepcopy(BASE)})
    _, missed = emissions(bridge, {**BASE, key: CHANGES[key]})
    assert missed == []
    _, missed = emissions(bridge, BASE)  # et au retour (clé retirée)
    assert missed == []


def test_rest_emits_nothing(bridge):
    bridge.update_state({'state': copy.deepcopy(BASE)})
    seen, _ = emissions(bridge, {**BASE, 'audioReadMs': 9.0, 'diagnostics': {'cpuSeconds': 2}})
    assert seen == set()


def test_playback_position_only_moves_progress(bridge):
    bridge.update_state({'state': copy.deepcopy(BASE)})
    seen, _ = emissions(bridge, {**BASE, 'media': {**BASE['media'], 'position': 2.0}})
    assert seen == {'player.positionUpdated'}


def test_a_section_change_stays_in_its_section(bridge):
    bridge.update_state({'state': copy.deepcopy(BASE)})
    seen, _ = emissions(bridge, {**BASE, 'social': {'muted': True}})
    assert seen == {'changed', 'socialChanged'}
    bridge.update_state({'state': copy.deepcopy(BASE)})
    seen, _ = emissions(bridge, {**BASE, 'media': {**BASE['media'], 'title': 'b'}})
    assert seen >= {'changed', 'player.changed'} and 'settingsChanged' not in seen and 'socialChanged' not in seen
