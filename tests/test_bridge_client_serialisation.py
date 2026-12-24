"""Un argument non sérialisable fait échouer son appel, jamais le fil de communication ni la connexion."""
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / 'src' / 'frontend'))

from PySide6.QtQml import QJSEngine  # noqa: E402
from PySide6.QtCore import QCoreApplication, Qt  # noqa: E402

import bridge_client  # noqa: E402
from bridge_winjets import WinjetsBridge  # noqa: E402


def test_unserialisable_argument_is_reported_and_thread_survives(monkeypatch, capsys):
    client = bridge_client.PipeClient('essai-inexistant')
    sent, opened = [], []

    class Connection:
        def __enter__(self):
            opened.append(1)
            return self

        def __exit__(self, *_):
            return False

        def write(self, payload):
            sent.append(payload)
            client.stopping = True

        def readline(self, _):
            return b'{}\n'

    monkeypatch.setattr(bridge_client, 'open', lambda *a, **k: Connection(), raising=False)
    monkeypatch.setattr(bridge_client.io, 'BufferedReader', lambda raw, size: raw)
    client.commands.put({'command': 'mauvais', 'args': {'value': object()}})
    client.commands.put({'command': 'bon', 'args': {}})
    client.run()  # synchrone : sans le correctif, TypeError sort d'ici (le fil mourrait)
    assert len(sent) == 1 and b'"bon"' in sent[0]
    assert len(opened) == 1, 'la connexion ne doit pas être rouverte (le moteur la traiterait comme une perte)'
    assert 'mauvais' in capsys.readouterr().err


def test_winjet_set_state_converts_js_values():
    QCoreApplication.instance() or QCoreApplication([])
    engine = QJSEngine()
    calls = []

    class Target:
        class bridge:
            @staticmethod
            def action(name, args):
                calls.append(args)

    WinjetsBridge.setState(Target(), 'w1', 'liste', engine.evaluate('[1, {"a": 2}]'))
    assert calls[0]['value'] == [1, {'a': 2}]


def test_state_reaches_the_slot_without_conversion():
    """Le même objet arrive : `Signal(dict)` le convertirait en QVariantMap aller et retour à chaque réponse."""
    QCoreApplication.instance() or QCoreApplication([])
    client = bridge_client.PipeClient('essai-inexistant')
    received = []
    client.received.connect(received.append, Qt.QueuedConnection)
    message = {'state': {'zeta': [{'valeur': 2 ** 40, 'vide': None}], 'alpha': 1.5}}
    client.received.emit(message)
    QCoreApplication.processEvents()
    assert received and received[0] is message
