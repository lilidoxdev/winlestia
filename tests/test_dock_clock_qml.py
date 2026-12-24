# Panneau « date et heure » du dock : saisie (molette, clavier), bouclage, Annuler, demande envoyée, attente et refus.
# Aucun réglage réel : Bridge.action est remplacé, rien n'atteint le moteur.
import pytest
from PySide6.QtCore import Q_ARG, QCoreApplication, QDate, QDateTime, QMetaObject, QObject, QPoint, QPointF, Qt, QTime, QUrl
from PySide6.QtGui import QWheelEvent
from PySide6.QtQml import QJSValue, QQmlComponent
from PySide6.QtTest import QTest

from test_winjets_qml import FRONT, bridge, messages, moteur, pump, qapp  # noqa: F401


@pytest.fixture
def clock(qapp, bridge, moteur, monkeypatch, messages):
    sent = []
    monkeypatch.setattr(bridge, 'action', lambda name, args=None: sent.append((name, args.toVariant() if isinstance(args, QJSValue)
                                                                               else args)))

    def engine_state(**values):
        bridge._state.setdefault('settings', {})['clock'] = {'auto': False, 'busy': False, 'result': '', 'seq': 0, **values}
        bridge.settingsChanged.emit()

    engine_state()
    start = len(messages)
    component = QQmlComponent(moteur, QUrl.fromLocalFile(str(FRONT / 'qml' / 'DockClockPanel.qml')))
    window = component.create()
    assert window is not None, [e.toString() for e in component.errors()]
    # La souris réelle du poste ne doit pas fermer le panneau pendant le test.
    window.findChild(QObject, 'clockOutsideTimer').setProperty('interval', 3_600_000)
    window.setProperty('anchorX', 400)
    QMetaObject.invokeMethod(window, 'openAt', Qt.DirectConnection, *_args(400, 700))
    pump(qapp)
    yield window, sent, engine_state
    assert not [m for k, m in messages[start:] if k >= 1 and ('Error' in m or 'Binding loop' in m)], messages[start:]
    window.setProperty('visible', False)
    window.deleteLater()
    bridge._state['settings'].pop('clock', None)
    pump(qapp)


def _args(x, y):
    return Q_ARG('QVariant', x), Q_ARG('QVariant', y)


def item(window, name):
    def find(node):
        if node.objectName() == name:
            return node
        for child in node.childItems():
            found = find(child)
            if found:
                return found
        return None

    found = find(window.contentItem())
    assert found is not None, name
    return found


def press(qapp, window, name, *keys):
    item(window, name).forceActiveFocus()
    for key in keys:
        QTest.keyClick(window, key)
    pump(qapp)


def click(qapp, window, name):
    node = item(window, name)
    point = node.mapToScene(QPointF(node.width() / 2, node.height() / 2)).toPoint()
    QTest.mouseClick(window, Qt.LeftButton, Qt.NoModifier, point)
    pump(qapp)


def wheel(qapp, window, name, delta):
    node = item(window, name)
    point = node.mapToScene(QPointF(node.width() / 2, node.height() / 2))
    event = QWheelEvent(point, point, QPoint(), QPoint(0, delta), Qt.NoButton, Qt.NoModifier, Qt.NoScrollPhase, False)
    QCoreApplication.sendEvent(window, event)
    pump(qapp)


def test_open_reads_state_and_follows_the_clock(qapp, clock):
    window, sent, _ = clock
    assert window.isVisible() and [n for n, _ in sent] == ['clockRefresh']
    assert not window.property('edited')
    now = QDateTime.currentDateTime().time()
    assert window.property('hour') == now.hour()
    click(qapp, window, 'clockApply')
    assert [n for n, _ in sent] == ['clockRefresh']


def test_wheel_keys_and_typing_edit_and_wrap(qapp, clock):
    window, _, _ = clock
    press(qapp, window, 'clockHourBox', Qt.Key_2, Qt.Key_3)
    assert window.property('hour') == 23 and window.property('timeEdited') and not window.property('dateEdited')
    assert item(window, 'clockMinuteBox').hasActiveFocus(), 'les heures saisies doivent passer aux minutes'
    for key in (Qt.Key_5, Qt.Key_9):
        QTest.keyClick(window, key)
    assert window.property('minute') == 59
    wheel(qapp, window, 'clockHourBox', 120)
    assert window.property('hour') == 0
    wheel(qapp, window, 'clockHourBox', -120)
    assert window.property('hour') == 23
    press(qapp, window, 'clockMinuteBox', Qt.Key_Up)
    assert window.property('minute') == 0 and window.property('hour') == 23
    press(qapp, window, 'clockMinuteBox', Qt.Key_Down)
    assert window.property('minute') == 59
    press(qapp, window, 'clockHourBox', Qt.Key_7)
    assert window.property('hour') == 7 and item(window, 'clockMinuteBox').hasActiveFocus()


def test_cancel_returns_to_the_live_clock(qapp, clock):
    window, _, _ = clock
    wheel(qapp, window, 'clockHourBox', 120)
    assert window.property('edited')
    click(qapp, window, 'clockCancel')
    assert not window.property('edited') and window.property('hour') == QDateTime.currentDateTime().time().hour()


def test_apply_sends_date_only_with_running_seconds_then_time_with_zero(qapp, clock):
    window, sent, engine_state = clock
    today = QDate.currentDate()
    press(qapp, window, 'clockCalendar', Qt.Key_Right)
    assert window.property('dateEdited') and not window.property('timeEdited')
    sent.clear()
    before = QDateTime.currentDateTime()
    click(qapp, window, 'clockApply')
    name, payload = sent[0]
    expected = today.addDays(1)
    assert name == 'clockSet' and payload['keepOffset'] is True
    assert (payload['year'], payload['month'], payload['day']) == (expected.year(), expected.month(), expected.day())
    assert abs(payload['second'] - before.time().second()) <= 2 or before.time().second() >= 58
    engine_state(result='declined', seq=1)
    pump(qapp)
    sent.clear()
    press(qapp, window, 'clockHourBox', Qt.Key_1, Qt.Key_0, Qt.Key_3, Qt.Key_0)
    QTest.keyClick(window, Qt.Key_Return)  # Entrée applique
    pump(qapp)
    assert [n for n, _ in sent] == ['clockSet']
    assert (sent[0][1]['hour'], sent[0][1]['minute'], sent[0][1]['second']) == (10, 30, 0)
    assert sent[0][1]['keepOffset'] is False


def test_busy_declined_failed_and_success(qapp, clock):
    window, sent, engine_state = clock
    wheel(qapp, window, 'clockHourBox', 120)
    hour = window.property('hour')
    status = item(window, 'clockStatus')
    for seq, (result, text) in enumerate((('declined', 'Autorisation refusée'), ('failed', "n'a pas pu")), start=1):
        sent.clear()
        click(qapp, window, 'clockApply')
        assert window.property('busy') and not item(window, 'clockApply').isEnabled()
        click(qapp, window, 'clockApply')
        wheel(qapp, window, 'clockHourBox', 120)
        assert [n for n, _ in sent] == ['clockSet'] and window.property('hour') == hour
        engine_state(busy=True, seq=seq - 1)
        pump(qapp)
        assert window.property('busy') and window.isVisible()
        engine_state(result=result, seq=seq)
        pump(qapp)
        assert not window.property('busy') and window.isVisible() and window.property('edited')
        assert window.property('outcome') == result and status.isVisible()
        assert text in status.property('text')
    click(qapp, window, 'clockApply')
    engine_state(result='ok', seq=3)
    pump(qapp)
    assert not window.isVisible() and not window.property('edited')


def test_automatic_switch_sends_and_stays_open(qapp, clock):
    window, sent, engine_state = clock
    sent.clear()
    click(qapp, window, 'clockAutoSwitch')
    assert sent == [('clockAuto', {'on': True})] and window.property('busy')
    assert item(window, 'clockAutoSwitch').property('checked')
    engine_state(auto=True, result='ok', seq=1)
    pump(qapp)
    assert window.isVisible() and not window.property('busy') and item(window, 'clockAutoSwitch').property('checked')


def test_reopening_clears_a_stale_outcome(qapp, clock):
    window, _, engine_state = clock
    wheel(qapp, window, 'clockHourBox', 120)
    click(qapp, window, 'clockApply')
    window.setProperty('visible', False)
    engine_state(result='failed', seq=1)
    pump(qapp)
    assert window.property('outcome') == 'failed'
    QMetaObject.invokeMethod(window, 'openAt', Qt.DirectConnection, *_args(400, 700))
    pump(qapp)
    assert window.property('outcome') == '' and not item(window, 'clockStatus').isVisible()


def test_weekend_days_are_dimmed_in_local_time(qapp, clock):
    # Poste à l'est de Greenwich : un jour lu en UTC griserait dimanche et lundi au lieu de samedi et dimanche.
    window, _, _ = clock
    june = QDateTime(QDate(2027, 6, 15), QTime(12, 0))
    QMetaObject.invokeMethod(window, 'pickDate', Qt.DirectConnection, Q_ARG('QVariant', june))
    QTest.qWait(400)
    pump(qapp)

    def walk(node):
        yield node
        for child in node.childItems():
            yield from walk(child)

    cells = [n for n in walk(item(window, 'clockCalendar')) if str(n.property('text')).isdigit()]
    cells.sort(key=lambda n: (round(n.mapToScene(QPointF()).y()), n.mapToScene(QPointF()).x()))
    color = {}
    for node in cells:
        color.setdefault(int(node.property('text')), node.property('color').name())
    # Juin 2027 : samedi 5, dimanche 6, lundi 7, mardi 8.
    assert color[5] == color[6] != color[7] == color[8], color
