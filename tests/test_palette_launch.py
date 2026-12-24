"""Lancement d'un résultat du lanceur : seule la cible proposée part, et jamais sur le fil de l'interface."""

import os
import sys
import threading
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / 'src' / 'frontend'))

import bridge_palette  # noqa: E402

MIXIN = next(v for k, v in vars(bridge_palette).items() if k.endswith('Mixin') and hasattr(v, 'executeResult'))


class Fake(MIXIN):
    def __init__(self):
        self.closed = 0

    def closePanel(self):
        self.closed += 1


@pytest.fixture
def launched(monkeypatch):
    calls, done = [], threading.Event()

    def start(*args):
        calls.append((threading.current_thread(), args))
        done.set()

    monkeypatch.setattr(os, 'startfile', start, raising=False)
    return calls, done


def test_offered_command_starts_with_its_arguments_off_the_ui_thread(launched, monkeypatch):
    calls, done = launched
    monkeypatch.setattr(bridge_palette.run_targets, 'offered', lambda target: target == r'C:\x\cmd.exe')
    fake = Fake()
    fake.executeResult({'kind': 'run', 'id': r'C:\x\cmd.exe', 'arguments': '/k ipconfig'})
    assert done.wait(2)
    thread, args = calls[0]
    assert thread is not threading.current_thread()
    assert args == (r'C:\x\cmd.exe', 'open', '/k ipconfig', os.path.expanduser('~'))
    assert fake.closed == 1


def test_command_never_offered_is_refused(launched, monkeypatch):
    calls, done = launched
    monkeypatch.setattr(bridge_palette.run_targets, 'offered', lambda target: False)
    fake = Fake()
    fake.executeResult({'kind': 'run', 'id': r'C:\x\cmd.exe', 'arguments': '/c x'})
    assert not done.wait(0.1)
    assert calls == [] and fake.closed == 0
