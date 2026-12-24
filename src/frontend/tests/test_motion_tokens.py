"""Motion comes from the Appearance.anim tokens: no literal easing or duration in QML outside ALLOWED."""
import re
from pathlib import Path

QML = Path(__file__).resolve().parents[1] / 'qml'
# (file, line fragment) -> reason
ALLOWED = {
    ('fx/Shockwave.qml', 'Easing.Linear'): 'shockwave keeps its own physics',
    ('LivePill.qml', 'Easing.Linear'): 'linear spin',
    ('LivePill.qml', 'Easing.OutQuad'): 'spin slowing to a stop',
    ('qs/modules/dashboard/Media.qml', 'duration: 16000'): 'linear spin period',
    ('Main.qml', 'panelHeightDuration: 260'): 'tuned together with heightCurve',
    ('WallpaperSwitcher.qml', 'holdDuration: 400'): 'wait for Windows to set the wallpaper, not an animation',
    ('WorkspaceOpenAnim.qml', 'browser.fx ?'): 'choreography timeline with stagger offsets',
}
EASING = re.compile(r'\bEasing\.(?!BezierSpline\b|InOutSine\b)[A-Z]\w*')
DURATION = re.compile(r'(?:\bduration|[a-z]Duration|\bdMedium)\s*:\s*(.*)')


def literal_duration(expression):
    expression = expression.split('//')[0]
    expression = re.sub(r'(Math\.min\([\w.]+, *\d+\)|[*/+-] *)(\d+(\.\d+)?)?', '', expression)  # multiples of a token, stagger offsets
    return any(float(n) > 1 for n in re.findall(r'(?<![\w.])\d+(?:\.\d+)?', expression))


def test_no_literal_motion():
    offenders, used = [], set()
    for path in sorted(QML.rglob('*.qml')):
        name = path.relative_to(QML).as_posix()
        for number, line in enumerate(path.read_text(encoding='utf-8').splitlines(), 1):
            duration = DURATION.search(line)
            if not (EASING.search(line) or duration and literal_duration(duration[1])):
                continue
            keys = [k for k in ALLOWED if k[0] == name and k[1] in line]
            used.update(keys)
            if not keys:
                offenders.append(f'{name}:{number}: {line.strip()}')
    assert not offenders, '\n'.join(offenders)
    assert used == set(ALLOWED), f'stale allow-list entries: {set(ALLOWED) - used}'
