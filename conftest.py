"""pytest configuration: Qt must never open a real window during tests."""
import atexit
import os
import shutil
import sys
import tempfile

os.environ['QT_QPA_PLATFORM'] = 'offscreen'

# Données et journaux des tests dans un dossier jetable, jamais dans %LOCALAPPDATA%\\Panneaux. Posé ici, avant tout import
# du frontend (app_state lit la variable à l'import), et imposé même si l'utilisateur l'a déjà définie.
os.environ['WINLESTIA_DATA_DIR'] = tempfile.mkdtemp(prefix='wl-pytest-')
atexit.register(shutil.rmtree, os.environ['WINLESTIA_DATA_DIR'], ignore_errors=True)

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), 'src', 'frontend'))
import localization  # noqa: E402
from PySide6.QtWidgets import QApplication  # noqa: E402

# Une seule application Qt, complète, créée avant tout test : une QCoreApplication créée par le premier test venu fait
# planter ceux qui ont besoin d'écrans ou de fenêtres.
APP = QApplication.instance() or QApplication([])

# Les tests attendent les textes français, quelle que soit la langue de Windows (celle des sondes : _isolate.py).
localization.windows_language = lambda: 'fr'
