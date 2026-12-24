"""Winlestia Link côté Qt : état normalisé pour le QML (`Bridge.link`) et petites actions (`Bridge.linkTools`).

Le contrat avec le backend est dans build/diag/rel105/link-contract.md : l'état poussé `link` (enabled, devices, incoming,
transfers, lastReceived) et les actions `linkSetEnabled`, `linkPairAccept`, `linkPairReject`, `linkPairRequest`, `linkUnpair`,
`linkSendFiles`, `linkOpenInbox`, `linkTransferCancel`, `linkTransferDismiss`. Aucun minuteur ici : tout se met à jour sur les
changements d'état poussés.
"""
from __future__ import annotations

import ctypes
import os
import subprocess
import threading
from urllib.parse import unquote, urlparse

from PySide6.QtCore import QCoreApplication, QObject, QUrl, Slot

from app_state import BACKEND

# Seuls ces types s'ouvrent directement (sans macros ni exécution) ; tout le reste est seulement affiché dans le dossier.
SAFE_OPEN_EXTENSIONS = frozenset(
    ('.jpg .jpeg .png .gif .webp .heic .heif .bmp .tiff .avif .pdf .mp3 .m4a .aac .flac .wav .ogg .opus '
     '.mp4 .mov .mkv .webm .avi .txt .md .csv .log .docx .xlsx .pptx .odt .ods .odp .rtf').split()
)

FILE_KINDS = ('image', 'pdf', 'audio', 'video', 'archive', 'other')
DEVICE_TYPES = ('phone', 'tablet', 'computer')
PROTOCOLS = {'localsend': 'LocalSend'}


def _allow_explorer():
    """Évènement nommé gardé 5 s : le backend laisse alors la fenêtre de l'Explorateur ouverte."""
    kernel32 = ctypes.WinDLL('kernel32')
    kernel32.CreateEventW.restype = ctypes.c_void_p
    handle = kernel32.CreateEventW(None, True, False, 'Local\\WinlestiaExplorerPass')
    if handle:
        timer = threading.Timer(5, kernel32.CloseHandle, [ctypes.c_void_p(handle)])
        timer.daemon = True
        timer.start()


def _device(raw):
    raw = raw if isinstance(raw, dict) else {}
    protocol = str(raw.get('protocol') or '')
    return {
        'id': str(raw.get('id') or ''),
        'name': str(raw.get('name') or ''),
        'type': str(raw.get('type') or 'phone'),
        'protocol': protocol,
        'protocolLabel': PROTOCOLS.get(protocol, protocol),
        'icon': 'tablet' if raw.get('type') == 'tablet' else 'smartphone',
        'pairLabel': QCoreApplication.translate('', 'Appairer'),
        'paired': bool(raw.get('paired')),
        'reachable': bool(raw.get('reachable')),
    }


def _transfer(raw):
    raw = raw if isinstance(raw, dict) else {}
    try:
        progress = max(0.0, min(1.0, float(raw.get('progress') or 0)))
    except (TypeError, ValueError):
        progress = 0.0
    done = bool(raw.get('done'))
    error = raw.get('error')
    return {
        'id': str(raw.get('id') or ''),
        'deviceId': str(raw.get('deviceId') or ''),
        'name': str(raw.get('name') or ''),
        'direction': 'in' if raw.get('direction') == 'in' else 'out',
        'progress': 1.0 if done and not error else progress,
        'percent': int(round(progress * 100)),
        'done': done,
        'error': str(error) if error else '',
        'active': not done and not error,
    }


def _pending_file(raw):
    raw = raw if isinstance(raw, dict) else {}
    kind = str(raw.get('fileType') or 'other')
    try:
        size = max(0, int(raw.get('size') or 0))
    except (TypeError, ValueError):
        size = 0
    return {'name': str(raw.get('name') or ''), 'size': size, 'fileType': kind if kind in FILE_KINDS else 'other'}


def _int(value, default=0):
    try:
        return int(value)
    except (TypeError, ValueError):
        return default


def incoming_state(raw):
    """Demande ou réception LocalSend suivie par la carte (None s'il n'y a rien à montrer ; une demande refusée ne s'affiche plus)."""
    if not isinstance(raw, dict) or raw.get('state') not in ('request', 'accepted', 'receiving', 'done', 'cancelled', 'failed'):
        return None
    try:
        progress = max(0.0, min(1.0, float(raw.get('progress') or 0)))
    except (TypeError, ValueError):
        progress = 0.0
    folder = str(raw.get('folder') or '')
    paths = [str(p) for p in raw.get('paths') or [] if isinstance(p, str)]
    device_type = str(raw.get('deviceType') or 'phone')
    return {
        'state': raw['state'],
        'requestId': str(raw.get('requestId') or ''),
        'deviceId': str(raw.get('deviceId') or ''),
        'name': str(raw.get('name') or ''),
        'deviceType': device_type if device_type in DEVICE_TYPES else 'phone',
        'fileCount': max(0, _int(raw.get('fileCount'))),
        'fileIndex': max(0, _int(raw.get('fileIndex'))),
        'fileName': str(raw.get('fileName') or ''),
        'total': max(0, _int(raw.get('total'))),
        'received': max(0, _int(raw.get('received'))),
        'progress': progress,
        'percent': int(round(progress * 100)),
        'speed': max(0, _int(raw.get('speed'))),
        'eta': _int(raw.get('eta'), -1),
        'folder': folder,
        'folderName': os.path.basename(folder.rstrip('\\/')) or folder,
        'error': str(raw.get('error') or ''),
        'paths': paths,
        'fileList': [_pending_file(x) for x in raw.get('fileList') or [] if isinstance(x, dict)][:20],
    }


def inside_inbox(path, inbox):
    """Chemin réel de `path` s'il est le dossier de réception ou s'y trouve (liens et `..` résolus), sinon ''."""
    path, inbox = str(path or ''), str(inbox or '')
    if not path or not inbox or not os.path.isabs(path) or not os.path.isabs(inbox):
        return ''
    try:
        real, root = os.path.realpath(path), os.path.realpath(inbox)
        if os.path.commonpath([os.path.normcase(real), os.path.normcase(root)]) != os.path.normcase(root):
            return ''
    except ValueError:
        return ''
    return real if os.path.exists(real) else ''


def can_open_directly(real):
    """Vrai si `real` (déjà validé par inside_inbox) est un dossier ou un fichier d'un type de l'allowlist."""
    return os.path.isdir(real) or os.path.splitext(real)[1].lower() in SAFE_OPEN_EXTENSIONS


def link_state(raw):
    """État `link` poussé par le backend, complété de champs dérivés pour le QML et les expressions des Winjets."""
    raw = raw if isinstance(raw, dict) else {}
    enabled = bool(raw.get('enabled'))
    devices = [_device(d) for d in raw.get('devices') or [] if isinstance(d, dict)]
    paired = [d for d in devices if d['paired']]
    discovered = [d for d in devices if not d['paired'] and d['reachable']]
    reachable = [d for d in paired if d['reachable']]
    target = (reachable or paired or [None])[0]
    transfers = [_transfer(t) for t in raw.get('transfers') or [] if isinstance(t, dict)]
    active = [t for t in transfers if t['active']]
    last = raw.get('lastReceived') if isinstance(raw.get('lastReceived'), dict) else None
    last = (
        {
            'path': str(last.get('path') or ''),
            'name': str(last.get('name') or ''),
            'size': last.get('size') or 0,
            'from': str(last.get('from') or ''),
            'at': str(last.get('at') or ''),
        }
        if last and last.get('path')
        else None
    )
    shown = active[0] if active else None
    net = raw.get('network') if isinstance(raw.get('network'), dict) else {}
    public_profile = net.get('publicProfile') is True
    firewall_rule = net.get('firewallRule') if isinstance(net.get('firewallRule'), bool) else None
    return {
        'network': {'publicProfile': public_profile, 'firewallRule': firewall_rule},
        # Le téléphone ne peut pas joindre le PC : réseau public ou aucune règle de pare-feu entrante pour Winlestia.
        'networkBlocked': enabled and (public_profile or firewall_rule is False),
        'enabled': enabled,
        'mode': 'off' if not enabled else ('device' if target else 'discover'),
        'devices': devices,
        'paired': paired,
        'discovered': discovered,
        'hasDiscovered': bool(discovered),
        'target': target or {},
        'hasTarget': target is not None,
        'canSend': bool(reachable),
        'sendTarget': reachable[0] if reachable else {},
        'incoming': incoming_state(raw.get('incoming')),
        'hasIncoming': incoming_state(raw.get('incoming')) is not None,
        'inbox': str(raw.get('inbox') or ''),
        'transfers': transfers,
        'activeTransfers': active,
        'busy': bool(active),
        'transfer': shown or {},
        'transferLabel': (
            QCoreApplication.translate('', 'Réception' if shown['direction'] == 'in' else 'Envoi') + ' · ' + shown['name'] if shown else ''
        ),
        'lastReceived': last,
        'hasLast': last is not None,
        'last': last or {},
        'lastLabel': (last['name'] + (' · ' + last['from'] if last['from'] else '')) if last else '',
    }


def local_paths(items):
    """Chemins locaux (file:///... ou chemin brut), sans doublon ; tout le reste est ignoré."""
    out = []
    for item in items or []:
        text = item.toString() if hasattr(item, 'toString') else str(item or '')
        if text.lower().startswith('file:'):
            url = urlparse(text)
            host, text = unquote(url.netloc), unquote(url.path)
            if host[1:] == ':':
                text = host + text
            elif host and host.lower() != 'localhost':
                text = '//' + host + text
            elif text[:1] == '/' and text[2:3] == ':':
                text = text[1:]
            text = text.replace('/', '\\')
        text = os.path.normpath(text) if text and os.path.isabs(text) else ''
        if text and text not in out:
            out.append(text)
    return out


class LinkBridge(QObject):
    """`Bridge.linkTools` : sélecteurs de fichiers et envois, jamais d'accès réseau ici (le backend s'en charge)."""

    def __init__(self, bridge):
        super().__init__(bridge)
        self.bridge = bridge

    def _state(self):
        return link_state((getattr(self.bridge, '_state', None) or {}).get('link'))

    @Slot()
    def refresh(self):
        self.bridge.action('linkStatus', {})

    @Slot('QVariant', result=bool)
    def hasLocalFiles(self, items):
        """Vrai si le glisser contient au moins un fichier local (pas d'URL web ni de texte)."""
        items = items.toVariant() if hasattr(items, 'toVariant') else items
        return bool(local_paths(items))

    @Slot('QVariant', result='QVariantList')
    def localPaths(self, items):
        """Chemins des fichiers glissés (locaux ou réseau), pour les dépôts sur les icônes du dock."""
        return local_paths(items.toVariant() if hasattr(items, 'toVariant') else items)

    @Slot(str, 'QVariant', result=bool)
    def sendFiles(self, device_id, items):
        """Envoie des fichiers vers `device_id` (vide : le premier téléphone appairé et joignable)."""
        items = items.toVariant() if hasattr(items, 'toVariant') else items
        paths = [p for p in local_paths(items) if os.path.isfile(p)]
        state = self._state()
        device_id = str(device_id or '') or state['sendTarget'].get('id', '')
        if not paths or not device_id:
            return False
        self.bridge.action('linkSendFiles', {'deviceId': device_id, 'paths': paths})
        return True

    @Slot(str, result=bool)
    def pickAndSend(self, device_id):
        from PySide6.QtWidgets import QFileDialog

        files, _ = QFileDialog.getOpenFileNames(None, 'Winlestia Link', '', '')
        return self.sendFiles(device_id, files) if files else False

    @Slot(str, result=str)
    def pickFolder(self, current):
        from PySide6.QtWidgets import QFileDialog

        return QFileDialog.getExistingDirectory(None, 'Winlestia Link', str(current or '')) or ''

    @Slot(result=bool)
    def openNetworkSettings(self):
        """Ouvre la page Réseau de Windows (profil Privé) ; aucune modification n'est faite à la place de l'utilisateur."""
        from PySide6.QtGui import QDesktopServices

        return bool(QDesktopServices.openUrl(QUrl('ms-settings:network-status')))

    @Slot(result=bool)
    def openLast(self):
        """Ouvre le dernier fichier reçu (mêmes garde-fous que openReceived) ; un type hors allowlist est seulement affiché dans le
        dossier."""
        path = self._state()['last'].get('path', '')
        if not path:
            return False
        if self.openReceived(path):
            return True
        return self.showReceived(path)

    def _files_exe(self):
        """Winlestia Fichiers s'il est le gestionnaire de dossiers par défaut, sinon ''."""
        settings = (getattr(self.bridge, '_state', None) or {}).get('settings') or {}
        exe = BACKEND / 'Winlestia.Files.exe'
        return str(exe) if settings.get('filesDefaultHandler') and exe.is_file() else ''

    @Slot(str, result=bool)
    def openReceived(self, path):
        """Ouvre un fichier reçu (ou le dossier de réception), seulement dans le dossier de réception et de type allowlisté."""
        real = inside_inbox(path, self._state()['inbox'])
        if not real or not can_open_directly(real):
            return False
        if os.path.isdir(real):
            real = os.path.join(real, '')   # sans séparateur final, ShellExecute peut lancer un « dossier.exe » voisin
        try:
            os.startfile(real)
        except OSError:
            return False
        return True

    @Slot(str, result=bool)
    def showReceived(self, path):
        """Affiche un fichier reçu dans l'Explorateur (sélectionné) ; mêmes limites que openReceived."""
        real = inside_inbox(path, self._state()['inbox'])
        if not real:
            return False
        files = self._files_exe()
        if files:
            try:
                subprocess.Popen([files, '--select', real] if os.path.isfile(real) else [files, real])
                return True
            except OSError:
                _allow_explorer()
        command = 'explorer.exe /select,"' + real + '"' if os.path.isfile(real) else 'explorer.exe "' + real + '"'
        try:
            subprocess.Popen(command)
        except OSError:
            return False
        return True
