# Vérification hors écran de Winlestia Link côté QML : winjet `winlestia.telephone`, invite d'appairage, dépôt sur le dock, page de réglages.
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
    'page': QML / 'settings' / 'PageLink.qml',
    'dock': QML / 'Dock.qml',
    'renderer': QML / 'winjets' / 'WinjetRenderer.qml',
    'main': QML / 'Main.qml',
}
text = {k: v.read_text(encoding='utf-8') for k, v in files.items()}
own = '\n'.join(text[k] for k in ('widget', 'prompt', 'page'))
checks = {}

COLOR = re.compile(r'#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(|Qt\.rgba|Qt\.hsla|"(white|black|red|green|blue)"')
checks['noHardCodedColours'] = not COLOR.search(own) and not re.search(r'color:\s*"(?!transparent)', own)
# Un seul minuteur autorisé (carte « terminé »), à tir unique, lié à l'état affiché : jamais répétitif ni toujours actif.
checks['noIdleTimer'] = (not re.search(r'SequentialAnimation|loops:\s*Animation\.Infinite|running:\s*true|repeat:\s*true', own)
                         and len(re.findall(r'\bTimer\s*\{', text['prompt'])) == 1 and 'repeat: false' in text['prompt']
                         and 'running: root.visible && root.mode === "done"' in text['prompt']
                         and not re.search(r'\bTimer\s*\{', text['widget'] + text['page']))
checks['noRawAnimation'] = 'NumberAnimation' not in own and 'ColorAnimation' not in own

ACTIONS = ['linkStatus', 'linkSetEnabled', 'linkPairAccept', 'linkPairReject', 'linkPairRequest', 'linkUnpair', 'linkSendFiles',
           'linkPing', 'linkOpenInbox', 'linkTransferCancel', 'linkTransferDismiss', 'linkTrustedRemove']
everything = '\n'.join(text[k] for k in ('renderer', 'prompt', 'page')) + (HERE / 'bridge_link.py').read_text(encoding='utf-8')
checks['allContractActions'] = all(a in everything for a in ACTIONS)

widget = json.loads(text['widget'])
manifest = json.loads((PKG / 'manifest.json').read_text(encoding='utf-8'))
checks['manifestId'] = manifest['id'] == 'winlestia.telephone' and (PKG / 'preview.png').is_file()
blob = text['widget']
for needle in ('Activer Winlestia Link', 'Android : app KDE Connect · iPhone : app LocalSend', 'Envoyer',
               'Sonner', 'Dossier', 'Appairer'):
    checks['widgetText:' + needle[:14]] = needle in blob
for action in ('link.enable', 'link.pair', 'link.send', 'link.ping', 'link.openInbox', 'link.openLast'):
    checks['widgetAction:' + action] = f'"{action}"' in blob
checks['widgetTransfers'] = 'link.transfer.progress' in blob and 'link.busy' in blob
checks['widgetTwoLayouts'] = len(widget['layouts']) == 2

checks['promptNoAutoAccept'] = text['prompt'].count('Bridge.action("linkPairAccept"') == 1 and 'onPendingChanged' not in text['prompt']
P = text['prompt']
checks['promptStates'] = all(k in P for k in ('"receiving"', '"done"', '"error"', 'linkTransferCancel', 'linkShowInFolder', 'linkOpenReceived',
                                              'linkErrorClose', 'linkAlwaysAccept', 'always: always', 'linkFilesPanel', 'ElideMiddle', 'shownFiles'))
checks['promptPalette'] = all(k in P for k in ('m3surfaceContainerHigh', 'm3secondaryContainer', 'm3primaryContainer', 'm3surfaceContainerHighest',
                                               'm3error', 'm3primary'))
checks['promptSharedComponents'] = all(k in P for k in ('StyledRect', 'StyledText', 'MaterialIcon', 'TextButton', 'StyledSwitch', 'Elevation', 'Anim {'))
checks['promptFileIcons'] = all(k in P for k in ('picture_as_pdf', 'graphic_eq', 'movie', 'folder_zip', 'description', 'smartphone', 'tablet', 'computer'))
checks['promptNoFocus'] = 'WindowDoesNotAcceptFocus' in P
checks['mainLoadsOnIncoming'] = 'hasIncoming' in text['main']
checks['promptCodeAndName'] = 'pending?.code' in text['prompt'] and 'info?.name' in text['prompt']
checks['promptLoadedByMain'] = 'LinkPairPrompt' in text['main'] and 'pendingPair' in text['main']
checks['dockDrop'] = 'dockLinkDrop' in text['dock'] and 'Envoyer à' in text['dock'] and 'linkTools.sendFiles' in text['dock']
checks['settingsPage'] = all(k in text['page'] for k in ('linkSetEnabled', 'linkUnpair', 'Oublier', 'linkNameField', 'pickFolder'))

pending = {'deviceId': 'a', 'name': 'Pixel 8', 'code': 'A1B2C3D4'}
phone = {'id': 'a', 'name': 'Pixel 8', 'paired': True, 'reachable': True, 'battery': 82, 'charging': True, 'protocol': 'kdeconnect'}
found = {'id': 'b', 'name': 'iPhone', 'paired': False, 'reachable': True, 'battery': None, 'protocol': 'localsend'}
st = link_state({'enabled': True, 'devices': [found, phone], 'pendingPair': pending,
                 'transfers': [{'id': 't', 'name': 'x.jpg', 'direction': 'out', 'progress': 0.42, 'done': False, 'error': None}],
                 'lastReceived': {'path': 'C:/x.jpg', 'name': 'x.jpg', 'from': 'Pixel 8'}})
checks['stateDerived'] = (st['mode'] == 'device' and st['target']['battery'] == 82 and st['target']['charging'] is True
                          and st['canSend'] and st['hasDiscovered'] and st['busy'] and st['transfer']['percent'] == 42
                          and all(st['pendingPair'][k] == v for k, v in pending.items()) and st['hasLast'])
off = link_state(None)
checks['stateOffDefault'] = off['mode'] == 'off' and not off['canSend'] and off['pendingPair'] is None
checks['stateNoBattery'] = not link_state({'enabled': True, 'devices': [{**phone, 'battery': -1}]})['target']['hasBattery']
checks['localPaths'] = local_paths(['file:///C:/a%20b/c.txt', 'http://x/y', 'C:/z.txt']) == [os.path.normpath('C:/a b/c.txt'), os.path.normpath('C:/z.txt')]

inc = incoming_state({'state': 'receiving', 'deviceId': 'a', 'name': 'Pixel', 'deviceType': 'tablet', 'fileCount': 5, 'fileIndex': 2,
                      'fileName': 'b.jpg', 'total': 100, 'received': 62, 'progress': 0.62, 'speed': 1300000, 'eta': 2, 'paths': ['x']})
checks['incomingNormalized'] = (inc['percent'] == 62 and inc['fileIndex'] == 2 and inc['deviceType'] == 'tablet' and inc['eta'] == 2
                                and incoming_state({'state': 'nope'}) is None and incoming_state(None) is None)
done = incoming_state({'state': 'done', 'folder': 'C:\\Users\\x\\Winlestia Link\\', 'paths': ['a']})
checks['incomingFolderName'] = done['folderName'] == 'Winlestia Link'
full = link_state({'enabled': True, 'incoming': {'state': 'error', 'error': 'disk_full'}, 'trusted': [{'id': 'f', 'name': 'Pixel'}, {'name': 'x'}],
                   'inbox': 'C:/in', 'pendingPair': {'deviceId': 'p', 'name': 'Pixel', 'protocol': 'localsend', 'files': 2, 'size': 9, 'deviceType': 'tablet',
                                                     'fileList': [{'name': 'a.pdf', 'size': 4, 'fileType': 'pdf'}, {'name': 'b', 'size': 'x', 'fileType': 'zzz'}]}})
checks['stateIncomingTrusted'] = (full['hasIncoming'] and full['incoming']['error'] == 'disk_full' and full['trusted'] == [{'id': 'f', 'name': 'Pixel'}]
                                  and full['inbox'] == 'C:/in' and not off['hasIncoming'] and off['incoming'] is None)
checks['pendingPassThrough'] = (full['pendingPair']['deviceType'] == 'tablet' and full['pendingPair']['fileList'][0]['fileType'] == 'pdf'
                                and full['pendingPair']['fileList'][1] == {'name': 'b', 'size': 0, 'fileType': 'other'})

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
    and not any(can_open_directly('C:/in/x' + e) for e in ('.exe', '.bat', '.lnk', '.js', '.ps1', '.docm', '.xlsm', '.svg', '.html', '.zip', ''))
    and not can_open_directly('C:/in/x.jpg.exe'))

ok = all(checks.values())
print(json.dumps({'checks': checks, 'failed': [k for k, v in checks.items() if not v], 'allPassed': ok}), flush=True)
sys.exit(0 if ok else 1)
