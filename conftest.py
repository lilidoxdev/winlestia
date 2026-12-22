"""pytest configuration: Qt must never open a real window during tests."""
import atexit
import os
import shutil
import tempfile

os.environ['QT_QPA_PLATFORM'] = 'offscreen'

# Données et journaux des tests dans un dossier jetable, jamais dans %LOCALAPPDATA%\\Panneaux. Posé ici, avant tout import
# du frontend (app_state lit la variable à l'import), et imposé même si l'utilisateur l'a déjà définie.
os.environ['WINLESTIA_DATA_DIR'] = tempfile.mkdtemp(prefix='wl-pytest-')
atexit.register(shutil.rmtree, os.environ['WINLESTIA_DATA_DIR'], ignore_errors=True)
