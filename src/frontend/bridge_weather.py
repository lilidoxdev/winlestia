"""Météo Open-Meteo : requête en tâche de fond et choix de la ville."""
from __future__ import annotations
import json
import threading
import urllib.parse
import urllib.request
import time
from app_state import CONFIG
from atomicfile import write_text as atomic_write_text
from PySide6.QtCore import QCoreApplication, Slot
from PySide6.QtWidgets import QInputDialog, QLineEdit

REFRESH_S = 900


class WeatherMixin:
    """Météo Open-Meteo : requête en tâche de fond et choix de la ville."""

    @Slot()
    def refreshWeather(self):
        # weather_at vaut 0 tant qu'aucun relevé n'a réussi : l'horloge monotone part de l'allumage du PC, la comparer à 0
        # bloquerait la météo pendant le premier quart d'heure.
        if self.weather_busy or (self.weather_at and time.monotonic() - self.weather_at < REFRESH_S):
            return
        self.weather_busy = True
        city_asked = self.city

        def fetch():
            try:

                def read(url):
                    with urllib.request.urlopen(url, timeout=8) as response:
                        return json.load(response)

                city = city_asked
                if not city:
                    geo = read('https://wttr.in/?format=j1')['nearest_area'][0]
                    city = geo['areaName'][0]['value']
                results = read(
                    'https://geocoding-api.open-meteo.com/v1/search?'
                    + urllib.parse.urlencode({'name': city, 'count': 1, 'language': 'en'})
                ).get('results', [])
                if not results:
                    raise ValueError('Ville introuvable')
                location = results[0]
                data = read(
                    'https://api.open-meteo.com/v1/forecast?'
                    + urllib.parse.urlencode(
                        {
                            'latitude': location['latitude'],
                            'longitude': location['longitude'],
                            'current': 'temperature_2m,weather_code',
                            'timezone': 'auto',
                        }
                    )
                )['current']
                code = data['weather_code']
                icon = (
                    'sunny'
                    if code == 0
                    else 'partly_cloudy_day'
                    if code < 3
                    else 'cloud'
                    if code == 3
                    else 'foggy'
                    if code < 50
                    else 'rainy'
                    if code < 70
                    else 'weather_snowy'
                    if code < 80
                    else 'thunderstorm'
                    if code >= 95
                    else 'rainy'
                )
                self.weatherResult.emit(
                    {
                        'temperature': f"{round(data['temperature_2m'])}°C",
                        'description': location['name'],
                        'icon': icon,
                        'asked': city_asked,
                    }
                )
            except Exception:
                self.weatherResult.emit(
                    {'description': 'Météo indisponible · réessayer', 'failed': True, 'asked': city_asked}
                )

        threading.Thread(target=fetch, daemon=True).start()

    @Slot(dict)
    def weather_ready(self, value):
        self.weather_busy = False
        if value.get('asked', self.city) != self.city:
            # La ville a changé pendant la requête : ce relevé ne vaut plus rien.
            self.weather_at = 0
            self.refreshWeather()
            return
        # Un échec ne compte pas comme un relevé : la prochaine demande repart aussitôt.
        self.weather_at = 0 if value.get('failed') else time.monotonic()
        self._weather = value
        self.notify('weatherChanged')

    @Slot()
    def chooseCity(self):
        self.modal = True
        try:
            city, ok = QInputDialog.getText(
                None,
                QCoreApplication.translate('', 'Météo · Open-Meteo'),
                QCoreApplication.translate('', 'Ville, pays'),
                QLineEdit.Normal,
                self.city,
            )
            if ok and city.strip():
                self.city = city.strip()[:120]
                atomic_write_text(CONFIG / 'weather.json', json.dumps({'city': self.city}))
                self.weather_at = 0
                self.refreshWeather()
        finally:
            self.modal = False
