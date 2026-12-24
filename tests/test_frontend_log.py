"""frontend.log est plafonné (une seule archive) et le gestionnaire de messages Qt ne lève jamais."""
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / 'src' / 'frontend'))

import app_state  # noqa: E402


@pytest.fixture
def log(tmp_path, monkeypatch):
    monkeypatch.setattr(app_state, 'CONFIG', tmp_path)
    monkeypatch.setattr(app_state, 'LOG_LIMIT', 100)
    monkeypatch.setattr(app_state, 'SHUTTING_DOWN', False)
    monkeypatch.setattr(app_state, 'QML_ISSUES', [])
    return tmp_path / 'frontend.log'


def test_log_rotates_into_a_single_archive(log):
    log.write_text('a' * 100, encoding='utf-8')
    app_state.append_log('suite\n')
    archive = log.with_name('frontend.log.1')
    assert archive.read_text(encoding='utf-8') == 'a' * 100
    assert log.read_text(encoding='utf-8') == 'suite\n'
    log.write_text('b' * 100, encoding='utf-8')
    app_state.message_handler(0, None, 'après')
    assert archive.read_text(encoding='utf-8') == 'b' * 100
    assert 'après' in log.read_text(encoding='utf-8')
    assert sorted(p.name for p in log.parent.iterdir()) == ['frontend.log', 'frontend.log.1']


def test_log_rotates_while_held_open(log):
    log.write_text('a' * 100, encoding='utf-8')
    with log.open('a', encoding='utf-8') as crash:  # comme faulthandler dans app_main.enable_crash_log
        app_state.append_log('suite\n')
        crash.write('trace\n')
    assert log.with_name('frontend.log.1').stat().st_size == 100
    assert log.read_text(encoding='utf-8') == 'suite\ntrace\n'


def test_start_line_survives_several_rotations(log):
    """Le déploiement reconnaît le shell en cours à cette ligne, même après plusieurs renouvellements du journal."""
    starts = ''.join(f'00:00:00 démarrage frontend pid={pid} python\n' for pid in (1, 2, 3, 42, 5, 6))
    log.write_text(starts + 'a' * 100, encoding='utf-8')
    for _ in range(3):
        app_state.append_log('b' * 100 + '\n')
    text = log.read_text(encoding='utf-8')
    assert 'frontend pid=42 ' in text and 'pid=1 ' not in text
    assert text.count('frontend pid=') == 5
    assert text.endswith('b' * 100 + '\n')


def test_failed_write_never_raises_from_message_handler(log):
    log.mkdir()  # ouvrir un dossier en écriture échoue
    app_state.message_handler(1, None, 'avertissement')
    assert app_state.QML_ISSUES == ['avertissement']
