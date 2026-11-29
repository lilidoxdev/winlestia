"""Profilage opt-in du démarrage : WINLESTIA_PROFILE_STARTUP=1 (ou WINLESTIA_PROFILE_PANELS=1), lu une fois à l'import.

Ce module n'importe que la bibliothèque standard : il peut être importé avant PySide6 (t0 = import du module).
Désactivé, mark()/hook_window() retournent immédiatement : aucune connexion de signal, aucun minuteur.
Activé : repères en ms cumulés depuis t0, une ligne au premier frameSwapped, une ligne tardive (palette finie ou ~5 s),
écrites dans frontend.log via panel_profile._write. t_py0 = âge du processus à la première ligne Python.
"""
from __future__ import annotations
import os
import time

_T0 = time.perf_counter()
ENABLED = os.environ.get('WINLESTIA_PROFILE_STARTUP') == '1' or os.environ.get('WINLESTIA_PROFILE_PANELS') == '1'
LATE_MS = 5000
ORDER = ('imports_qt', 'imports_app', 'qapp', 'fonts', 'bridge', 'pipe', 'qml_load', 'shown', 'first_frame', 'palette')

_marks = {}
_state = {'t_py0': None, 'first': False, 'late': False, 'window': None, 'emit': None}


def _process_age_ms():
    """Temps (ms) entre la création du processus et l'import de ce module ; None si indisponible."""
    try:
        import ctypes
        from ctypes import wintypes

        k32 = ctypes.WinDLL('kernel32')
        k32.GetCurrentProcess.restype = wintypes.HANDLE
        k32.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
        created, _x, _k, _u = (wintypes.FILETIME() for _ in range(4))
        if not k32.GetProcessTimes(k32.GetCurrentProcess(), *(ctypes.byref(v) for v in (created, _x, _k, _u))):
            return None
        now = wintypes.FILETIME()
        k32.GetSystemTimeAsFileTime(ctypes.byref(now))
        to_int = lambda f: (f.dwHighDateTime << 32) | f.dwLowDateTime
        return max(0.0, (to_int(now) - to_int(created)) / 10000.0)
    except Exception:
        return None


if ENABLED:
    _state['t_py0'] = _process_age_ms()


def format_line(marks, t_py0=None, tag='startup'):
    """Ligne unique : `startup t_py0=..ms imports_qt=..ms ...` (décalages cumulés en ms, repères absents omis). Pure."""
    parts = [tag]
    if t_py0 is not None:
        parts.append(f't_py0={t_py0:.0f}ms')
    parts.extend(f'{name}={marks[name]:.0f}ms' for name in ORDER if name in marks)
    return ' '.join(parts)


def mark(name):
    """Enregistre le repère (premier appel gagnant). Rappelle la ligne tardive si la palette arrive après la première image."""
    if not ENABLED or name in _marks:
        return
    _marks[name] = (time.perf_counter() - _T0) * 1000.0
    if name == 'palette' and _state['first']:
        _emit_late()


def _write(line):
    emit = _state['emit']
    if emit is None:
        import panel_profile

        emit = panel_profile._write
    emit(line)


def _emit_late():
    if _state['late']:
        return
    _state['late'] = True
    _write(format_line(_marks, _state['t_py0'], 'startup-late'))


def _on_frame():
    if _state['first']:
        return
    _state['first'] = True
    window, _state['window'] = _state['window'], None
    try:
        window.frameSwapped.disconnect(_on_frame)
    except (AttributeError, RuntimeError, TypeError):
        pass
    mark('first_frame')
    _write(format_line(_marks, _state['t_py0']))
    if 'palette' in _marks:
        _state['late'] = True
        return
    try:
        from PySide6.QtCore import QTimer

        QTimer.singleShot(max(0, LATE_MS - int(_marks['first_frame'])), _emit_late)
    except Exception:
        pass


def hook_window(window):
    """Branche, une seule fois, 'shown' (visibleChanged) et 'first_frame' (frameSwapped) sur la fenêtre principale."""
    if not ENABLED or _state['window'] is not None or _state['first']:
        return
    try:
        _state['window'] = window
        window.frameSwapped.connect(_on_frame)
        if window.isVisible():
            mark('shown')
        else:
            window.visibleChanged.connect(_on_visible)
    except (AttributeError, RuntimeError):
        _state['window'] = None


def _on_visible(visible):
    if visible and 'shown' not in _marks:
        mark('shown')
