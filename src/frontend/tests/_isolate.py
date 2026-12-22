"""À importer en premier par les scripts check_*.py lancés seuls : données et frontend.log dans un dossier jetable."""
import atexit
import os
import shutil
import tempfile

os.environ['WINLESTIA_DATA_DIR'] = tempfile.mkdtemp(prefix='wl-check-')
atexit.register(shutil.rmtree, os.environ['WINLESTIA_DATA_DIR'], ignore_errors=True)
