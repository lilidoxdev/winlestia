# Vérification hors écran de Winlestia Link côté QML : winjet `winlestia.telephone`, invite d'appairage, dépôt sur le dock, page de
# réglages.
# Statique (texte des fichiers) + état normalisé (bridge_link) + chargement QML hors écran de l'invite et du winjet.
# Données jetables, avant tout import du frontend (-I retire le dossier du script de sys.path).
import os as _os, sys as _sys  # noqa: E401
_sys.path.insert(0, _os.path.dirname(_os.path.abspath(__file__)))
import _isolate  # noqa: E402,F401
import os, sys, json, re

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from pathlib import Path

HERE = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(HERE))
from bridge_link import link_state, local_paths, inside_inbox, incoming_state, can_open_directly

QML = HERE / 'qml'
PKG = HERE.parent / 'winjets' / 'builtin' / 'winlestia.telephone'
files = {
    'widget': PKG / 'widget.json',
    'prompt': QML / 'LinkPairPrompt.qml',
    'page': QML / 'settings' / 'v25' / 'PageTelephone.qml',
    'dock': QML / 'Dock.qml',
    'renderer': QML / 'winjets' / 'WinjetRenderer.qml',
    'main': QML / 'Main.qml',
}
text = {k: v.read_text(encoding='utf-8') for k, v in files.items()}
own = '\n'.join(text[k] for k in ('widget', 'prompt', 'page'))
checks = {}

COLOR = re.compile(r'#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(|Qt\.rgba|Qt\.hsla|"(white|black|red|green|blue)"')
checks['noHardCodedColours'] = not COLOR.search(own) and not re.search(r'color:\s*"(?!transparent)', own)
# Deux minuteurs à tir unique : carte « terminé » (lié à l'état) et armement de « Accepter » ; jamais répétitifs ni toujours actifs.
checks['noIdleTimer'] = (not re.search(r'SequentialAnimation|loops:\s*Animation\.Infinite|running:\s*true|repeat:\s*true', own)
                         and len(re.findall(r'\bTimer\s*\{', text['prompt'])) == 2 and text['prompt'].count('repeat: false') == 2
                         and 'running: root.visible && root.mode === "done"' in text['prompt']
                         and not re.search(r'\bTimer\s*\{', text['widget'] + text['page']))
checks['noRawAnimation'] = 'NumberAnimation' not in own and 'ColorAnimation' not in own

ACTIONS = ['linkStatus', 'linkSetEnabled', 'linkPairAccept', 'linkPairReject', 'linkPairRequest', 'linkUnpair', 'linkSendFiles',
           'linkOpenInbox', 'linkTransferCancel', 'linkTransferDismiss']
everything = '\n'.join(text[k] for k in ('renderer', 'prompt', 'page')) + (HERE / 'bridge_link.py').read_text(encoding='utf-8')
checks['allContractActions'] = all(a in everything for a in ACTIONS)

widget = json.loads(text['widget'])
manifest = json.loads((PKG / 'manifest.json').read_text(encoding='utf-8'))
checks['manifestId'] = manifest['id'] == 'winlestia.telephone' and (PKG / 'preview.png').is_file()
blob = text['widget']
for needle in ('Activer Winlestia Link', 'Android et iPhone : app LocalSend', 'Envoyer',
               'Dossier', 'Appairer'):
    checks['widgetText:' + needle[:14]] = needle in blob
for action in ('link.enable', 'link.pair', 'link.send', 'link.openInbox', 'link.openLast'):
    checks['widgetAction:' + action] = f'"{action}"' in blob
checks['widgetTransfers'] = 'link.transfer.progress' in blob and 'link.busy' in blob
checks['widgetTwoLayouts'] = len(widget['layouts']) == 2
# KDE Connect n'est plus démarré : aucun texte, action ou champ qui en dépendait ne reste.
checks['noKdeLeft'] = not re.search(r'KDE|kdeconnect|linkPing|link\.ping|Sonner|hasBattery|pendingPair|linkTrusted',
                                    blob + text['prompt'] + text['page'] + text['renderer'] + text['main']
                                    + (HERE / 'bridge_link.py').read_text(encoding='utf-8'))

checks['promptNoAutoAccept'] = text['prompt'].count('Bridge.action("linkPairAccept"') == 1 and 'onPendingChanged' not in text['prompt']
P = text['prompt']
checks['promptStates'] = all(k in P for k in ('"request"', '"accepted"', '"receiving"', '"done"', '"failed"', '"cancelled"',
    'linkTransferCancel',
                                              'linkShowInFolder', 'linkOpenReceived', 'linkErrorClose', 'linkFilesPanel', 'ElideMiddle',
                                                  'shownFiles'))
# Rien ne lie une demande à un appareil de confiance : aucune case « toujours accepter » (elle n'aurait aucun effet).
checks['promptNoAlwaysAccept'] = not re.search(r'always|linkAlwaysAccept|StyledSwitch', P)
checks['promptPalette'] = all(k in P for k in ('m3surfaceContainerHigh', 'm3secondaryContainer', 'm3primaryContainer',
    'm3surfaceContainerHighest',
                                               'm3error', 'm3primary'))
checks['promptSharedComponents'] = all(k in P for k in ('StyledRect', 'StyledText', 'MaterialIcon', 'TextButton', 'Elevation', 'Anim {'))
checks['promptFileIcons'] = all(k in P for k in ('picture_as_pdf', 'graphic_eq', 'movie', 'folder_zip', 'description', 'smartphone',
    'tablet', 'computer'))
checks['promptNoFocus'] = 'WindowDoesNotAcceptFocus' in P
checks['mainLoadsOnIncoming'] = 'hasIncoming' in text['main']
checks['promptName'] = 'incoming?.name' in text['prompt']
checks['promptLoadedByMain'] = 'LinkPairPrompt' in text['main'] and 'Bridge.link.hasIncoming' in text['main']
checks['dockDrop'] = 'dockLinkDrop' in text['dock'] and 'Envoyer à' in text['dock'] and 'linkTools.sendFiles' in text['dock']
checks['settingsPage'] = all(k in text['page'] for k in ('linkSetEnabled', 'linkUnpair', 'Oublier', 'linkDeviceName', 'pickFolder'))

phone = {'id': 'a', 'name': 'Pixel 8', 'paired': True, 'reachable': True, 'protocol': 'localsend'}
found = {'id': 'b', 'name': 'iPhone', 'paired': False, 'reachable': True, 'protocol': 'localsend'}
st = link_state({'enabled': True, 'devices': [found, phone],
                 'transfers': [{'id': 't', 'name': 'x.jpg', 'direction': 'out', 'progress': 0.42, 'done': False, 'error': None}],
                 'lastReceived': {'path': 'C:/x.jpg', 'name': 'x.jpg', 'from': 'Pixel 8'}})
checks['stateDerived'] = (st['mode'] == 'device' and st['target']['id'] == 'a' and st['canSend'] and st['hasDiscovered'] and st['busy']
                          and st['transfer']['percent'] == 42 and st['hasLast'])
off = link_state(None)
checks['stateOffDefault'] = off['mode'] == 'off' and not off['canSend'] and off['incoming'] is None
checks['localPaths'] = local_paths(['file:///C:/a%20b/c.txt', 'http://x/y', 'C:/z.txt']) == [os.path.normpath('C:/a b/c.txt'),
    os.path.normpath('C:/z.txt')]

inc = incoming_state({'state': 'receiving', 'deviceId': 'a', 'name': 'Pixel', 'deviceType': 'tablet', 'fileCount': 5, 'fileIndex': 2,
                      'fileName': 'b.jpg', 'total': 100, 'received': 62, 'progress': 0.62, 'speed': 1300000, 'eta': 2, 'paths': ['x']})
checks['incomingNormalized'] = (inc['percent'] == 62 and inc['fileIndex'] == 2 and inc['deviceType'] == 'tablet' and inc['eta'] == 2
                                and incoming_state({'state': 'nope'}) is None and incoming_state(None) is None)
done = incoming_state({'state': 'done', 'folder': 'C:\\Users\\x\\Winlestia Link\\', 'paths': ['a']})
checks['incomingFolderName'] = done['folderName'] == 'Winlestia Link'
full = link_state({'enabled': True, 'inbox': 'C:/in', 'incoming': {'state': 'request', 'deviceId': 'p', 'name': 'Pixel',
    'deviceType': 'tablet',
                                                                 'fileCount': 2, 'total': 9,
                                                                 'fileList': [{'name': 'a.pdf', 'size': 4, 'fileType': 'pdf'},
                                                                     {'name': 'b', 'size': 'x', 'fileType': 'zzz'}]}})
checks['stateRequest'] = (full['hasIncoming'] and full['inbox'] == 'C:/in' and not off['hasIncoming']
                          and full['incoming']['fileList'][0]['fileType'] == 'pdf'
                          and full['incoming']['fileList'][1] == {'name': 'b', 'size': 0, 'fileType': 'other'})
checks['stateMachine'] = (all(incoming_state({'state': s}) is not None
    for s in ('request', 'accepted', 'receiving', 'done', 'cancelled', 'failed'))
                          and incoming_state({'state': 'refused'}) is None and incoming_state({'state': ''}) is None)

import tempfile
with tempfile.TemporaryDirectory() as tmp:
    inbox = os.path.join(tmp, 'inbox')
    os.makedirs(inbox)
    inner = os.path.join(inbox, 'a.txt')
    outside = os.path.join(tmp, 'secret.txt')
    for f in (inner, outside):
        open(f, 'w').close()
    checks['openPathValidation'] = (
        inside_inbox(inner, inbox) != '' and inside_inbox(inbox, inbox) != ''
        and inside_inbox(outside, inbox) == '' and inside_inbox(os.path.join(inbox, '..', 'secret.txt'), inbox) == ''
        and inside_inbox(inbox + '-evil', inbox) == '' and inside_inbox(os.path.join(inbox, 'missing.txt'), inbox) == ''
        and inside_inbox('a.txt', inbox) == '' and inside_inbox(inner, '') == '' and inside_inbox('', inbox) == '')

checks['openAllowlist'] = (
    all(can_open_directly('C:/in/x' + e) for e in ('.jpg', '.PNG', '.pdf', '.mp3', '.mkv', '.txt', '.docx', '.odt'))
    and not any(can_open_directly('C:/in/x' + e) for e in ('.exe', '.bat', '.lnk', '.js', '.ps1', '.docm', '.xlsm', '.svg', '.html', '.zip',
        ''))
    and not can_open_directly('C:/in/x.jpg.exe'))

ok = all(checks.values())
print(json.dumps({'checks': checks, 'failed': [k for k, v in checks.items() if not v], 'allPassed': ok}), flush=True)
sys.exit(0 if ok else 1)
