"""motionScale 0 (Windows animations off): panels still reach their final state, loops stop, glass stays."""
import os
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent

SCRIPT = r'''
import sys
sys.path[:0] = [sys.argv[1], sys.argv[1] + '/tests']
import _isolate  # noqa: F401
from types import SimpleNamespace
from PySide6.QtCore import QUrl
from PySide6.QtWidgets import QApplication
from PySide6.QtQml import QQmlApplicationEngine, QQmlComponent
from PySide6.QtTest import QTest
from frontend import Bridge, ROOT
app = QApplication([])
bridge = Bridge(SimpleNamespace(pipe='WinLestiaMotionTest', backend_pid=0, preview=True))
bridge.update_state({'state': {'settings': {'motionScale': 1}}})
engine = QQmlApplicationEngine()
engine.addImportPath(str(ROOT / 'qml'))
engine.rootContext().setContextProperty('Bridge', bridge)
component = QQmlComponent(engine)
component.setData(b"""
import QtQuick
import qs.config
import "winjets"
Item {
    id: root
    property int done: 0
    property real shown: 0
    readonly property bool reduced: Appearance.reducedMotion
    readonly property bool light: Appearance.reducedEffects
    readonly property int shortest: Math.min(Appearance.anim.durations.expressiveFastEffects, WinjetTheme.motionFast)
    readonly property int longest: Math.max(Appearance.anim.durations.extraLarge, WinjetTheme.motionSlow)
    function play() { anim.restart() }
    NumberAnimation { id: anim; target: root; property: "shown"; to: 1
        duration: Appearance.anim.durations.expressiveDefaultSpatial; onFinished: root.done++ }
}
""", QUrl.fromLocalFile(str(ROOT / 'qml/motion_probe.qml')))
item = component.create()
assert item is not None, component.errorString()
assert not item.property('reduced') and item.property('shortest') == 150
bridge.update_state({'state': {'settings': {'motionScale': 0}}})   # live change
QTest.qWait(50)
assert item.property('reduced') and not item.property('light')
assert 1 <= item.property('shortest') and item.property('longest') <= 10
item.play()
QTest.qWait(200)
assert item.property('shown') == 1 and item.property('done') == 1
print('OK', flush=True)
from quitter import quitter
quitter(0)
'''


def test_reduced_motion_reaches_final_state(tmp_path):
    env = dict(os.environ, QT_QPA_PLATFORM='offscreen', WINLESTIA_DATA_DIR=str(tmp_path))
    run = subprocess.run([sys.executable, '-c', SCRIPT, str(HERE.parent)], env=env, capture_output=True,
                         text=True, timeout=90)
    assert 'OK' in run.stdout, run.stderr[-3000:]


def test_every_endless_loop_stops():
    for path in (HERE.parent / 'qml').rglob('*.qml'):
        lines = path.read_text(encoding='utf-8').splitlines()
        for number, line in enumerate(lines):
            if 'Animation.Infinite' not in line or 'id: spinAnim' in lines[number - 4]:
                continue   # the vinyl spin is gated on vinyl.spinning
            around = ' '.join(lines[max(0, number - 6):number + 3])
            assert 'reducedMotion' in around or 'reduced' in around, f'{path.name}:{number + 1}'
