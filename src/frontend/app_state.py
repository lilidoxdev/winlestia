"""Chemins, état global du processus (arrêt, erreurs QML, traducteur) et journal Qt du frontend."""
from __future__ import annotations
import os
import shutil
import threading
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent
BACKEND = ROOT.parent / 'Glass-v5'
CONFIG = (
    Path(
        os.environ.get('WINLESTIA_DATA_DIR')
        or (Path(os.environ.get('LOCALAPPDATA') or str(Path.home() / 'AppData' / 'Local')) / 'Panneaux')
    )
    / 'Caelestia'
)  # respecte WINLESTIA_DATA_DIR comme le backend
CONFIG.mkdir(parents=True, exist_ok=True)

SHUTTING_DOWN = False
QML_ISSUES = []
TRANSLATOR = None  # renseigné par app_main.main() ; lu par Bridge

LOG_LIMIT = 1024 * 1024  # octets ; au-delà, une seule archive frontend.log.1
_LOG_LOCK = threading.RLock()


def mark_shutting_down():
    """Coupe l'écriture du journal Qt pendant l'arrêt."""
    global SHUTTING_DOWN
    SHUTTING_DOWN = True


def rotate_log(path=None):
    """Archive le journal trop gros dans <nom>.1 puis le vide. Copie + troncature : le fichier reste ouvert par
    faulthandler pendant toute la vie du processus, Windows refuserait de le renommer."""
    try:
        path = Path(path or CONFIG / 'frontend.log')
        with _LOG_LOCK:
            if path.stat().st_size < LOG_LIMIT:
                return
            shutil.copyfile(path, path.with_name(path.name + '.1'))
            os.truncate(path, 0)
            # Garde les dernières lignes de lancement : installer/Deploy-Core.ps1 y reconnaît le shell en cours, même si
            # une autre commande (--verify, second lancement) a écrit la sienne après lui.
            start = [line for line in path.with_name(path.name + '.1').read_bytes().splitlines() if b'frontend pid=' in line]
            if start:
                with path.open('ab') as stream:
                    stream.write(b'\n'.join(start[-5:]) + b'\n')
    except Exception:
        pass


def append_log(text, path=None):
    """Écrit dans frontend.log, plafonné à LOG_LIMIT ; un échec d'écriture est silencieux."""
    try:
        path = Path(path or CONFIG / 'frontend.log')
        with _LOG_LOCK:
            rotate_log(path)
            with path.open('a', encoding='utf-8') as stream:
                stream.write(text)
    except Exception:
        pass


def message_handler(kind, context, message):
    if SHUTTING_DOWN:
        return
    if int(kind) > 0:
        QML_ISSUES.append(message)
    append_log(f'{time.strftime("%H:%M:%S")} {kind}: {message}\n')
