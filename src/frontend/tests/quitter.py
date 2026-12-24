"""Sortie des scripts de test Qt : os._exit fait planter shiboken à la fermeture (fenêtre d'erreur Windows)."""
import os
import sys


def quitter(code):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.flush()
        except Exception:
            pass
    if sys.platform == 'win32':
        import ctypes
        from ctypes import wintypes

        kernel = ctypes.WinDLL('kernel32', use_last_error=True)
        kernel.GetCurrentProcess.restype = wintypes.HANDLE
        kernel.TerminateProcess.argtypes = (wintypes.HANDLE, wintypes.UINT)
        kernel.TerminateProcess(kernel.GetCurrentProcess(), code)
    os._exit(code)
