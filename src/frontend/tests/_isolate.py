"""À importer en premier par les scripts check_*.py lancés seuls : données et frontend.log dans un dossier jetable."""
import atexit
import os
import shutil
import tempfile

os.environ['WINLESTIA_DATA_DIR'] = tempfile.mkdtemp(prefix='wl-check-')
# Les tests attendent les textes français : langue fixée, quelle que soit celle de Windows.
CONFIG = os.path.join(os.environ['WINLESTIA_DATA_DIR'], 'Caelestia')
os.makedirs(CONFIG)
with open(os.path.join(CONFIG, 'language.json'), 'w', encoding='utf-8') as langue:
    langue.write('{"language": "fr"}')
atexit.register(shutil.rmtree, os.environ['WINLESTIA_DATA_DIR'], ignore_errors=True)
