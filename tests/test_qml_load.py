"""Compile chaque fichier .qml du frontend, y compris ceux chargés à la demande : module absent, type inconnu
ou erreur de syntaxe font échouer le cas du fichier avec le message QML d'origine."""
from pathlib import Path

import pytest

pytest.importorskip('PySide6.QtQml')

from PySide6.QtCore import QUrl  # noqa: E402
from PySide6.QtQml import QQmlComponent, QQmlEngine  # noqa: E402
from PySide6.QtTest import QTest  # noqa: E402

from test_qml_runtime import FRONT, bridge, fautes, messages, pump, qapp  # noqa: E402,F401

QML = FRONT / 'qml'

# Fichiers inutilisés qui ne se chargent pas : {chemin relatif à qml/: raison}. Jamais de motif large.
EXCLUS = {
    'qs/components/filedialog/DialogButtons.qml': 'amont, typé FolderContents (ci-dessous) ; aucun utilisateur',
    'qs/components/containers/StyledWindow.qml': 'amont Linux (Quickshell.Wayland), aucun utilisateur',
    'qs/components/filedialog/FolderContents.qml': "amont (Caelestia.Models natif) ; FileDialog.qml du portage ne l'instancie pas",
    'qs/components/misc/CustomShortcut.qml': 'amont Linux (Quickshell.Hyprland), aucun utilisateur',
}

FICHIERS = sorted(p.relative_to(QML).as_posix() for p in QML.rglob('*.qml'))


@pytest.fixture(scope='module')
def engine(qapp, bridge):
    # bridge : enregistre les types Python (Winlestia.Capture) comme dans le shell réel.
    e = QQmlEngine()
    e.addImportPath(str(QML))
    yield e
    e.deleteLater()
    pump(qapp)


def test_exclusions_exist():
    assert FICHIERS
    assert set(EXCLUS) <= set(FICHIERS)


@pytest.mark.parametrize('fichier', [f for f in FICHIERS if f not in EXCLUS])
def test_qml_file_compiles(engine, fichier):
    comp = QQmlComponent(engine, QUrl.fromLocalFile(str(QML / fichier)))
    assert comp.isReady(), '\n'.join(e.toString() for e in comp.errors()) or comp.status()


def test_circular_indicator_starts_and_stops(qapp, engine, bridge, messages):
    engine.rootContext().setContextProperty('Bridge', bridge)
    debut = len(messages)
    comp = QQmlComponent(engine)
    comp.setData(
        b'import QtQuick\nimport QtQuick.Window\nimport qs.components.controls\n'
        b'Window { width: 100; height: 100; visible: true\n'
        b'    property Item spinner: s; readonly property int etat: s.animState\n'
        b'    CircularIndicator { id: s; running: false } }',
        QUrl.fromLocalFile(str(QML / 'SpinnerHarness.qml')),
    )
    window = comp.create()
    assert window is not None, [e.toString() for e in comp.errors()]
    spinner = window.property('spinner')
    stopped, running = 0, 1

    def wait(condition, ms=5000):
        for _ in range(ms // 20):
            QTest.qWait(20)
            if condition():
                return True
        return False

    assert window.property('etat') == stopped
    spinner.setProperty('running', True)
    assert window.property('etat') == running
    assert wait(lambda: spinner.property('progress') > 0)
    spinner.setProperty('running', False)
    assert wait(lambda: window.property('etat') == stopped)
    fige = spinner.property('progress')
    QTest.qWait(200)
    assert spinner.property('progress') == fige
    assert spinner.property('opacity') == 0

    # Masqué pendant qu'il tourne : plus aucune animation.
    spinner.setProperty('running', True)
    assert wait(lambda: spinner.property('progress') != fige)
    spinner.setProperty('visible', False)
    fige = spinner.property('progress')
    QTest.qWait(200)
    assert spinner.property('progress') == fige

    assert not fautes(messages, debut), fautes(messages, debut)
    window.close()
    window.deleteLater()
    pump(qapp)
