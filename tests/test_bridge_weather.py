"""Relevé météo du tableau de bord : fraîcheur, échec et changement de ville."""

import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'src' / 'frontend'))

import bridge_weather  # noqa: E402
from bridge_weather import WeatherMixin  # noqa: E402


class Fake(WeatherMixin):
    def __init__(self):
        self._weather = {}
        self.weather_busy = False
        self.weather_at = 0
        self.city = 'Paris'
        self.notified = []

    def notify(self, name):
        self.notified.append(name)


@pytest.fixture
def world(monkeypatch):
    started = []

    class Thread:
        def __init__(self, target, daemon):
            self.target = target

        def start(self):
            started.append(self.target)

    clock = {'now': 60.0}
    monkeypatch.setattr(bridge_weather.threading, 'Thread', Thread)
    monkeypatch.setattr(bridge_weather.time, 'monotonic', lambda: clock['now'])
    return Fake(), started, clock


def test_loads_right_after_boot(world):
    fake, started, _ = world
    fake.refreshWeather()
    assert len(started) == 1


def test_success_is_kept_fifteen_minutes(world):
    fake, started, clock = world
    fake.refreshWeather()
    fake.weather_ready({'temperature': '4°C', 'asked': 'Paris'})
    clock['now'] += 899
    fake.refreshWeather()
    assert len(started) == 1
    clock['now'] += 2
    fake.refreshWeather()
    assert len(started) == 2


def test_failure_can_be_retried_at_once(world):
    fake, started, _ = world
    fake.refreshWeather()
    fake.weather_ready({'description': 'x', 'failed': True, 'asked': 'Paris'})
    assert fake._weather['failed'] is True
    fake.refreshWeather()
    assert len(started) == 2


def test_no_second_request_while_busy(world):
    fake, started, _ = world
    fake.refreshWeather()
    fake.refreshWeather()
    assert len(started) == 1


def test_reading_of_the_previous_city_is_dropped(world):
    fake, started, _ = world
    fake.refreshWeather()
    fake.city = 'Lyon'
    fake.weather_ready({'temperature': '4°C', 'asked': 'Paris'})
    assert fake._weather == {}
    assert len(started) == 2


def test_network_error_reports_failure(world, monkeypatch):
    fake, started, _ = world
    sent = []

    class Result:
        emit = staticmethod(sent.append)

    fake.weatherResult = Result
    monkeypatch.setattr(bridge_weather.urllib.request, 'urlopen', lambda *a, **k: (_ for _ in ()).throw(OSError()))
    fake.refreshWeather()
    started[0]()
    assert sent[0]['failed'] is True and sent[0]['asked'] == 'Paris'
