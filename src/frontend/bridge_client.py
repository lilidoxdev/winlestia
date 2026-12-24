"""Client du canal nommé vers le backend C# (protocole JSON lignes). Seul module qui connaît le protocole."""
from __future__ import annotations
import io, json, marshal, os, queue, sys, threading, time
from PySide6.QtCore import Signal, QThread
from win_native import kernel32
import startup_profile


# Version du protocole (docs/BRIDGE.md), annoncée dans args.protocol de chaque requête ; le serveur journalise une divergence.
PROTOCOL_VERSION = 1


class PipeClient(QThread):
    # object et non dict : PySide convertirait tout l'état en QVariantMap, aller et retour, à chaque réponse.
    received = Signal(object)

    def __init__(self, name):
        super().__init__()
        self.path = '\\\\.\\pipe\\' + name
        self.commands = queue.Queue()
        self.subscription = {}
        self.stopping = False
        self.handle = None
        self.updates = {}
        self.update_lock = threading.Lock()
        self.last_state = 0
        self.ui_seq = 0  # réponses traitées par le thread d'interface : signe de vie lu par le moteur
        self.state_rev = 0
        self.state_cache = {}
        self.bars_seq = 0
        self.bars_idle = True
        self.quiet = False
        self.wakeup = kernel32.CreateEventW(None, False, False, 'Local\\PanneauxCaelestiaWake')

    def run(self):
        while not self.stopping:
            try:
                with open(self.path, 'r+b', buffering=0) as connection:
                    self.handle = connection
                    self.state_rev, self.state_cache = 0, {}  # (re)connexion : état complet
                    startup_profile.mark('pipe')
                    reader = io.BufferedReader(connection, 65536)
                    while not self.stopping:
                        try:
                            request = self.commands.get_nowait()
                        except queue.Empty:
                            with self.update_lock:
                                request = self.updates.pop(next(iter(self.updates)), None) if self.updates else None
                            if request is None:
                                visual = (
                                    (
                                        (self.subscription.get('visible') and self.subscription.get('page') == 1)
                                        or self.subscription.get('pill')
                                    )
                                    and time.monotonic() - self.last_state < 0.6
                                )
                                bars = (
                                    self.subscription.get('bars')
                                    and time.monotonic() - self.last_state < 0.6
                                )
                                request = {
                                    'command': 'visualizer' if visual else 'audioBars' if bars else 'state',
                                    'args': {**self.subscription, 'pid': os.getpid(), 'seq': self.bars_seq},
                                }
                        if request['command'] == 'state':
                            self.last_state = time.monotonic()
                        try:
                            request = {
                                'command': request['command'],
                                'args': {
                                    **self.subscription,
                                    **request['args'],
                                    'pid': os.getpid(),
                                    'epoch': self.subscription.get('epoch', 0),
                                    'protocol': PROTOCOL_VERSION,
                                    'ui': self.ui_seq,
                                    'rev': self.state_rev,
                                },
                            }
                            payload = (json.dumps(request, ensure_ascii=False) + '\n').encode('utf-8')
                        except (TypeError, ValueError) as error:
                            # Seul cet appel est perdu : ni le fil ni la connexion (le moteur y verrait une interface disparue).
                            print(f"Commande non envoyée ({request['command']}) : {error}", file=sys.stderr, flush=True)
                            self.msleep(50)  # pas de boucle serrée si l'abonnement lui-même est en cause
                            continue
                        connection.write(payload)
                        data = reader.readline(8 * 1024 * 1024)
                        if not data:
                            break
                        self.received.emit(self.merge_state(json.loads(data)))
                        if request['command'] in ('state', 'visualizer', 'audioBars'):
                            kernel32.WaitForSingleObject(
                                self.wakeup,
                                55
                                if (self.subscription.get('visible') and self.subscription.get('page') == 1)
                                or self.subscription.get('pill')
                                else 33
                                if request['command'] == 'audioBars' and not self.bars_idle
                                else 180
                                if self.subscription.get('visible')
                                else 1000
                                if self.quiet
                                else 500,
                            )
            except (OSError, ValueError, json.JSONDecodeError):
                self.msleep(300)
            finally:
                self.handle = None

    def merge_state(self, message):
        """Recompose l'état complet à partir des seules sections changées (réponse `stateDelta`)."""
        if 'stateRev' not in message:
            return message  # moteur antérieur, ou réponse sans état
        cache = self.state_cache if message.get('stateDelta') else {}
        cache = {**cache, **message.get('state', {})}
        for key in message.get('stateRemoved') or ():
            cache.pop(key, None)
        self.state_cache, self.state_rev = cache, message['stateRev']
        # Copie profonde : le pont modifie jusqu'aux lignes imbriquées (réglages optimistes), le cache reste celui du
        # moteur. marshal : types JSON seulement, bien plus rapide que copy.deepcopy.
        message['state'] = marshal.loads(marshal.dumps(cache))
        return message

    def stop(self):
        self.stopping = True
        kernel32.SetEvent(self.wakeup)
        if self.handle:
            try:
                self.handle.close()
            except OSError:
                # Nettoyage au mieux : le handle peut être déjà fermé.
                pass
