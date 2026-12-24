"""Chemins tirés d'un glisser : partage réseau, caractères encodés, lettre de lecteur."""
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
bridge_link = pytest.importorskip('bridge_link')


@pytest.mark.parametrize('url, path', [
    ('file://serveur/partage/a.txt', r'\\serveur\partage\a.txt'),
    ('file:////serveur/partage/a.txt', r'\\serveur\partage\a.txt'),
    ('file://serveur/mon%20partage/%C3%A9t%C3%A9%20%231.txt', '\\\\serveur\\mon partage\\été #1.txt'),
    ('file:///C:/Mes%20documents/r%C3%A9sum%C3%A9.txt', 'C:\\Mes documents\\résumé.txt'),
    ('file://localhost/C:/a.txt', r'C:\a.txt'),
    ('C:/a.txt', r'C:\a.txt'),
])
def test_dropped_urls_become_paths(url, path):
    assert bridge_link.local_paths([url]) == [path]


def test_qt_urls_keep_the_server():
    from PySide6.QtCore import QUrl
    path = '\\\\serveur\\partage\\été 100%.txt'
    assert bridge_link.local_paths([QUrl.fromLocalFile(path)]) == [path]
