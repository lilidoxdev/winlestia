"""Review fixes: bookmarks sync prompt, social rail extra rows, relative times of the recent files."""
import re
import sys
from pathlib import Path
from types import SimpleNamespace

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import _isolate  # noqa: E402,F401
from PySide6.QtCore import QCoreApplication

import bridge_actions
import winjet_feeds

QML = Path(__file__).resolve().parents[1] / 'qml'


def action(state, name, args):
    host = SimpleNamespace(_state=state, sent=[])
    host.__dict__['send'] = lambda *a: host.sent.append(a)
    try:
        bridge_actions.ActionMixin.action(host, name, args)
    except AttributeError:
        pass  # the transport of the real Bridge is absent here
    return host._state


def test_first_delete_forgets_the_known_sync_error():
    state = {'bookmarks': {'error': 'sync', 'busy': False}}
    assert 'error' not in action(state, 'bookmarksDeleteInBrowser', {'id': '1'})['bookmarks']


def test_confirmed_delete_keeps_the_state():
    state = {'bookmarks': {'error': 'sync'}}
    assert action(state, 'bookmarksDeleteInBrowser', {'id': '1', 'confirmSync': True})['bookmarks']['error'] == 'sync'


def test_social_rail_trims_extra_rows():
    text = (QML / 'SocialRail.qml').read_text(encoding='utf-8')
    assert re.search(r'while \(netModel\.count > next\.length\)\s*netModel\.remove', text)


def test_files_timer_runs_only_while_held(monkeypatch):
    QCoreApplication.instance() or QCoreApplication([])
    monkeypatch.setattr(winjet_feeds, 'recent_files', lambda raw: [])
    monkeypatch.setattr(winjet_feeds, 'known_folders', lambda: [])
    bridge = QCoreApplication.instance()
    feeds = winjet_feeds.WinjetFeeds(bridge)
    assert not feeds._files_timer.isActive()
    feeds.hold('files', '')
    feeds.hold('files', '')
    assert feeds._files_timer.isActive() and feeds._files_timer.interval() == 60_000
    feeds.release('files', '')
    assert feeds._files_timer.isActive()
    feeds.release('files', '')
    assert not feeds._files_timer.isActive()
