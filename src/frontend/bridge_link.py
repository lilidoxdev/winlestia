"""Winlestia Link côté Qt : état normalisé pour le QML (`Bridge.link`) et petites actions (`Bridge.linkTools`).

Le contrat avec le backend est dans build/diag/rel105/link-contract.md : l'état poussé `link` (enabled, devices, pendingPair,
transfers, lastReceived) et les actions `linkSetEnabled`, `linkPairAccept`, `linkPairReject`, `linkPairRequest`, `linkUnpair`,
`linkSendFiles`, `linkPing`, `linkOpenInbox`, `linkTransferCancel`, `linkTransferDismiss`, `linkTrustedRemove`
(`linkPairAccept` accepte aussi `always` : « toujours accepter de cet appareil »). Aucun minuteur ici : tout se met à jour sur les changements d'état poussés.
"""
from __future__ import annotations

import os
import subprocess
from urllib.parse import unquote, urlparse

from PySide6.QtCore import QObject, QUrl, Slot

# Seuls ces types s'ouvrent directement (sans macros ni exécution) ; tout le reste est seulement affiché dans le dossier.
SAFE_OPEN_EXTENSIONS = frozenset(
    ('.jpg .jpeg .png .gif .webp .heic .heif .bmp .tiff .avif .pdf .mp3 .m4a .aac .flac .wav .ogg .opus '
     '.mp4 .mov .mkv .webm .avi .txt .md .csv .log .docx .xlsx .pptx .odt .ods .odp .rtf').split()
)

FILE_KINDS = ('image', 'pdf', 'audio', 'video', 'archive', 'other')
DEVICE_TYPES = ('phone', 'tablet', 'computer')
PROTOCOLS = {'kdeconnect': 'KDE Connect', 'localsend': 'LocalSend'}


def _device(raw):
    raw = raw if isinstance(raw, dict) else {}
    battery = raw.get('battery')
    battery = battery if isinstance(battery, (int, float)) and not isinstance(battery, bool) else None
    has_battery = battery is not None and battery >= 0
    percent = max(0, min(100, int(round(battery)))) if has_battery else 0
    protocol = str(raw.get('protocol') or '')
    return {
        'id': str(raw.get('id') or ''),
        'name': str(raw.get('name') or ''),
        'type': str(raw.get('type') or 'phone'),
        'protocol': protocol,
        'protocolLabel': PROTOCOLS.get(protocol, protocol),
        'icon': 'tablet' if raw.get('type') == 'tablet' else 'smartphone',
        'pairLabel': 'Appairer',
        'paired': bool(raw.get('paired')),
        'reachable': bool(raw.get('reachable')),
        'hasBattery': has_battery,
        'battery': percent,
        'ratio': percent / 100.0,
        'charging': bool(raw.get('charging')) and has_battery,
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
    """Réception LocalSend en cours / terminée / en erreur pour la carte (None s'il n'y en a pas)."""
    if not isinstance(raw, dict) or raw.get('state') not in ('receiving', 'done', 'error'):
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
    pending = raw.get('pendingPair') if isinstance(raw.get('pendingPair'), dict) else None
    pending_raw = pending
    if pending is not None:
        pending = {
            'deviceId': str(pending.get('deviceId') or ''),
            'name': str(pending.get('name') or ''),
            'code': str(pending.get('code') or ''),
            'deviceType': str(pending.get('deviceType') or 'phone') if pending.get('deviceType') in DEVICE_TYPES else 'phone',
            'fileList': [_pending_file(f) for f in pending.get('fileList') or [] if isinstance(f, dict)][:20],
        }
        if pending_raw.get('protocol'):
            pending['protocol'] = str(pending_raw['protocol'])
        if pending_raw.get('files'):
            pending['files'] = int(pending_raw['files'])
            pending['size'] = int(pending_raw.get('size') or 0)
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
        'pendingPair': pending,
        'incoming': incoming_state(raw.get('incoming')),
        'hasIncoming': incoming_state(raw.get('incoming')) is not None,
        'trusted': [
            {'id': str(t.get('id') or ''), 'name': str(t.get('name') or '')}
            for t in raw.get('trusted') or []
            if isinstance(t, dict) and t.get('id')
        ],
        'inbox': str(raw.get('inbox') or ''),
        'transfers': transfers,
        'activeTransfers': active,
        'busy': bool(active),
        'transfer': shown or {},
        'transferLabel': (
            ('Réception' if shown['direction'] == 'in' else 'Envoi') + ' · ' + shown['name'] if shown else ''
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
            text = unquote(urlparse(text).path)
            if text[:1] == '/' and text[2:3] == ':':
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
        """Ouvre le dernier fichier reçu (mêmes garde-fous que openReceived) ; un type hors allowlist est seulement affiché dans le dossier."""
        path = self._state()['last'].get('path', '')
        if not path:
            return False
        if self.openReceived(path):
            return True
        return self.showReceived(path)

    @Slot(str, result=bool)
    def openReceived(self, path):
        """Ouvre un fichier reçu (ou le dossier de réception), seulement dans le dossier de réception et de type allowlisté."""
        real = inside_inbox(path, self._state()['inbox'])
        if not real or not can_open_directly(real):
            return False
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
        command = 'explorer.exe /select,"' + real + '"' if os.path.isfile(real) else 'explorer.exe "' + real + '"'
        try:
            subprocess.Popen(command)
        except OSError:
            return False
        return True

    @Slot(str)
    def removeTrusted(self, device_id):
        """Retire un appareil de la liste « toujours accepter » (`link.trusted`)."""
        self.bridge.action('linkTrustedRemove', {'deviceId': str(device_id or '')})
