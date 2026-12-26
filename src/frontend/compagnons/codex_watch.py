"""Lit (sans jamais ecrire) les sessions locales de Codex : taches, questions, quotas."""
import json
import time
from pathlib import Path

MARKS = (b'"task_started"', b'"task_complete"', b'"turn_aborted"', b'"rate_limits"', b'"request_user_input', b'"role":"user"')
TAIL = 6 * 1024 * 1024
STALE = 30 * 60  # tache sans aucune ecriture depuis 30 min : Codex a ete ferme en route


class Session:
    def __init__(self):
        self.pos = None
        self.rest = b''
        self.turn = None
        self.question = False
        self.touched = 0.0


class CodexWatch:
    def __init__(self, root=None):
        self.root = Path(root) if root else Path.home() / '.codex' / 'sessions'
        self.sessions = {}
        self.quota = None  # (horodatage, primary, secondary)
        self.primed = False

    def poll(self):
        """Renvoie les nouveaux evenements : 'start', 'done', 'ask', 'answer', 'abort'."""
        events = []
        now = time.time()
        found = []
        for path in self.root.glob('*/*/*/*.jsonl'):
            try:
                found.append((path.stat(), path))
            except OSError:
                pass
        found.sort(key=lambda item: item[0].st_mtime, reverse=True)
        for stat, path in found if self.primed else found[:4]:
            known = path in self.sessions
            session = self.sessions.setdefault(path, Session())
            if not known:
                # Au demarrage on relit la fin ; une session vue plus tard n'est relue que si elle est neuve.
                fresh = not self.primed or now - stat.st_ctime < 60
                session.pos = max(0, stat.st_size - TAIL) if fresh else stat.st_size
                session.touched = stat.st_mtime
            if stat.st_size < session.pos:
                session.pos, session.rest = 0, b''
            if stat.st_size > session.pos:
                new = self._read(path, session)
                session.touched = now if self.primed else stat.st_mtime
                if self.primed:
                    events += new
            elif session.turn and now - session.touched > STALE:
                session.turn, session.question = None, False
                events.append('abort')
        if not self.primed:
            for session in self.sessions.values():
                if now - session.touched > STALE:
                    session.turn, session.question = None, False
            self.primed = True
        return events

    @property
    def working(self):
        return any(s.turn for s in self.sessions.values())

    @property
    def asking(self):
        return any(s.question for s in self.sessions.values())

    def _read(self, path, session):
        try:
            with path.open('rb') as handle:
                handle.seek(session.pos)
                data = handle.read()
        except OSError:
            return []
        session.pos += len(data)
        lines = (session.rest + data).split(b'\n')
        session.rest = lines.pop()
        events = []
        for line in lines:
            if any(mark in line for mark in MARKS):
                try:
                    record = json.loads(line)
                except ValueError:
                    continue
                event = self._apply(session, record)
                if event:
                    events.append(event)
        return events

    def _apply(self, session, record):
        payload = record.get('payload')
        if not isinstance(payload, dict):
            return None
        kind = payload.get('type')
        if record.get('type') == 'event_msg':
            if kind == 'token_count':
                self._quota(record.get('timestamp', ''), payload.get('rate_limits'))
                return None
            if kind not in ('task_started', 'task_complete', 'turn_aborted'):
                return None
            turn = payload.get('turn_id')
            if payload.get('root_turn_id') not in (None, turn):
                return None  # tour d'un sous-agent : la tache principale continue
            if kind == 'task_started':
                session.turn, session.question = turn or 'tour', False
                return 'start'
            session.turn, session.question = None, False
            return 'done' if kind == 'task_complete' else 'abort'
        if record.get('type') == 'response_item':
            if kind == 'function_call' and str(payload.get('name', '')).startswith('request_user_input'):
                session.question = True
                return 'ask'
            if kind == 'message' and payload.get('role') == 'user' and session.question:
                session.question = False
                return 'answer'
        return None

    def _quota(self, stamp, limits):
        if not limits or limits.get('limit_id') not in (None, 'codex'):
            return
        if self.quota and stamp < self.quota[0]:
            return
        windows = {}
        for name in ('primary', 'secondary'):
            window = limits.get(name)
            if window:
                windows[window.get('window_minutes')] = window
        if windows:
            self.quota = (stamp, windows.get(300), windows.get(10080))

    def remaining(self, index):
        """(pourcentage restant, instant de remise a zero) ou None si Codex ne l'a pas fourni."""
        window = self.quota[index] if self.quota else None
        if not window or window.get('used_percent') is None:
            return None
        reset = window.get('resets_at') or 0
        if reset and reset <= time.time():
            return 100, 0
        return max(0, min(100, round(100 - window['used_percent']))), reset
