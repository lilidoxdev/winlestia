"""Ce que chaque application laisse lire sur ce PC : son activite et ses quotas.

Tout est lu en lecture seule dans les fichiers que les applications ecrivent deja. Aucun mot de passe,
aucune cle et aucun service en ligne : le compte est celui avec lequel l'application est deja connectee.
"""
import json
import os
import sqlite3
import time
from pathlib import Path

import win
from codex_watch import CodexWatch

HOME = Path.home()
LOCAL = Path(os.environ.get('LOCALAPPDATA') or HOME / 'AppData/Local')
ROAMING = Path(os.environ.get('APPDATA') or HOME / 'AppData/Roaming')
STALE = 30 * 60


class Source:
    """poll() rend les nouveaux evenements : 'start', 'done', 'ask', 'answer', 'abort'."""
    activity, quotas = True, False
    working = asking = False
    stamp = None  # instant du dernier releve de quota
    usage = None  # a defaut de quota : {'today': (reponses, jetons), 'week': (reponses, jetons)}

    def poll(self):
        return []

    def remaining(self, index):
        """(pourcentage restant, instant de remise a zero ou 0), index 1 pour 5 h et 2 pour la semaine ; ou None."""
        return None


class Codex(Source):
    quotas = True

    def __init__(self, root=None):
        self.watch = CodexWatch(root)

    working = property(lambda self: self.watch.working)
    asking = property(lambda self: self.watch.asking)

    def poll(self):
        return self.watch.poll()

    def remaining(self, index):
        return self.watch.remaining(index)


class States(Source):
    """Base des sources qui donnent un etat par conversation : 'busy', 'ask' ou 'idle'."""

    def __init__(self):
        self.states = {}
        self.primed = False

    working = property(lambda self: any(s != 'idle' for s in self.states.values()))
    asking = property(lambda self: 'ask' in self.states.values())

    def read(self):
        """{conversation: etat}, ou None si rien n'a change."""
        raise NotImplementedError

    def poll(self):
        try:
            new = self.read()
        except (OSError, ValueError, sqlite3.Error):
            return []  # fichier en cours d'ecriture : on relira au prochain passage
        if new is None:
            return []
        events = []
        for key in {**self.states, **new}:
            was, now = self.states.get(key, 'idle'), new.get(key, 'gone')
            if was == now or (was == 'idle' and now == 'gone'):
                continue
            events.append({'busy': 'answer' if was == 'ask' else 'start', 'ask': 'ask', 'idle': 'done', 'gone': 'abort'}[now])
        self.states = new
        if not self.primed:
            self.primed, events = True, []
        return events


class Claude(States):
    quotas = True

    def __init__(self, home=HOME / '.claude', data=LOCAL / 'Claude-Data'):
        super().__init__()
        self.home, self.data = Path(home), Path(data)
        self.usage, self.seen = {}, 0
        self.blocked = {}  # quota epuise annonce par Claude : index -> instant de retour
        self.tails = {}

    def poll(self):
        self._usage()
        return super().poll()

    def _usage(self):
        for path in self.data.glob('claude_*/plan-usage-history.json'):
            try:
                changed = path.stat().st_mtime
                if changed <= self.seen:
                    continue
                last = max(json.loads(path.read_text(encoding='utf-8'))['samples'], key=lambda s: s['t'])
            except (OSError, ValueError, KeyError, TypeError):
                continue
            self.seen, self.usage, self.stamp = changed, last.get('u') or {}, last['t'] / 1000

    def remaining(self, index):
        now = time.time()
        reset = self.blocked.get(index, 0)
        if reset > now:
            return 0, reset
        used = self.usage.get('fh' if index == 1 else 'sd')
        if not isinstance(used, (int, float)):
            return None
        if now - self.stamp > (5 * 3600 if index == 1 else 7 * 86400):
            return 100, 0  # la periode du releve est forcement terminee
        return max(0, min(100, round(100 - used))), 0

    def read(self):
        states = {}
        for path in (self.home / 'sessions').glob('*.json'):
            try:
                entry = json.loads(path.read_text(encoding='utf-8'))
            except (OSError, ValueError):
                if path.stem in self.states:
                    states[path.stem] = self.states[path.stem]
                continue
            status, session = entry.get('status'), str(entry.get('sessionId'))
            if not status or not win.alive(entry.get('pid') or 0):
                continue
            state = 'idle' if status == 'idle' else 'busy' if status == 'busy' else 'ask'
            if state == 'busy' or self.states.get(path.stem, 'idle') != 'idle':
                if self._tail(session) and state == 'busy':
                    state = 'ask'
            states[path.stem] = state
        return states

    def _tail(self, session):
        """Vrai si la fin de la conversation est une question sans reponse ; note aussi un quota epuise."""
        path = next((self.home / 'projects').glob(f'*/{session}.jsonl'), None) if session not in self.tails else self.tails[session][0]
        if not path:
            return False
        size = path.stat().st_size
        known = self.tails.get(session)
        if known and known[1] == size:
            return known[2]
        question = False
        with path.open('rb') as handle:
            handle.seek(max(0, size - 128 * 1024))
            lines = handle.read().split(b'\n')
        for line in lines:
            if b'"AskUserQuestion"' in line or b'"ExitPlanMode"' in line or b'"tool_result"' in line or b'"quotaLimits"' in line:
                try:
                    record = json.loads(line)
                except ValueError:
                    continue
                limits = record.get('quotaLimits')
                if isinstance(limits, dict) and limits.get('status') == 'rejected':
                    self.blocked[1 if limits.get('rateLimitType') == 'five_hour' else 2] = limits.get('resetsAt') or 0
                content = (record.get('message') or {}).get('content')
                for part in content if isinstance(content, list) else []:
                    if part.get('type') == 'tool_use':
                        question = part.get('name') in ('AskUserQuestion', 'ExitPlanMode')
                    elif part.get('type') == 'tool_result':
                        question = False
        self.tails[session] = (path, size, question)
        return question


class Database(States):
    """Base SQLite d'une application, rouverte en lecture seule quand elle a change."""

    def __init__(self, path):
        super().__init__()
        self.path, self.mark, self.next = Path(path), None, 0

    def query(self, base):
        raise NotImplementedError

    def read(self):
        mark = []
        for name in (self.path, Path(str(self.path) + '-wal')):
            try:
                info = name.stat()
                mark.append((info.st_mtime_ns, info.st_size))
            except OSError:
                mark.append(None)
        if not mark[0]:
            return {}
        if mark == self.mark and time.time() < self.next:
            return None
        base = sqlite3.connect(f'file:{self.path.as_posix()}?mode=ro', uri=True, timeout=.2)
        try:
            states = self.query(base)
        finally:
            base.close()
        self.mark, self.next = mark, time.time() + 60  # relu chaque minute : une tache abandonnee finit par expirer
        return states


class OpenCode(Database):
    """Aucun pourcentage n'existe pour les modeles gratuits : on montre ce qui a servi, et la limite quand elle tombe."""

    def __init__(self, path=HOME / '.local/share/opencode/opencode.db'):
        super().__init__(path)
        self.limit = self.counted = 0  # fin de la limite gratuite ; dernier comptage

    def remaining(self, index):
        return (0, self.limit) if index == 1 and self.limit > time.time() else None

    def count(self, base):
        now = time.time()
        today = time.mktime((*time.localtime(now)[:3], 0, 0, 0, 0, 0, -1)) * 1000
        rows = base.execute("select time_created, coalesce(json_extract(data, '$.tokens.input'), 0) "
                            "+ coalesce(json_extract(data, '$.tokens.output'), 0) "
                            "+ coalesce(json_extract(data, '$.tokens.reasoning'), 0) "
                            "+ coalesce(json_extract(data, '$.tokens.cache.read'), 0), "
                            "json_extract(data, '$.error.type'), "
                            "json_extract(data, '$.error.retryAfterMs'), max(time_created, time_updated) "
                            "from session_message where type = 'assistant' and time_created > ? order by time_created",
                            (int((now - 7 * 86400) * 1000),)).fetchall()
        done = [r for r in rows if not r[2]]
        self.usage = {name: (sum(r[0] >= start for r in done), sum(r[1] for r in done if r[0] >= start)) for name, start in
            (('today', today), ('week', 0))}
        last = rows[-1] if rows else None  # une reponse passee depuis, meme par un autre modele, leve la limite
        self.limit = (last[4] + last[3]) / 1000 if last and last[2] == 'provider.free-limit' and last[3] else 0
        self.counted = now

    def query(self, base):
        since = int((time.time() - STALE) * 1000)
        states = {}
        for (session,) in base.execute('select id from session_v2 where parent_id is null and time_updated > ?',
            (since - STALE * 1000,)).fetchall():
            last = base.execute("select type, max(time_created, time_updated) from session_message where session_id = ? "
                                "and type in ('user', 'assistant', 'idle') order by seq desc limit 1", (session,)).fetchone()
            if not last:
                continue
            if last[0] == 'idle':
                states[session] = 'idle'
            elif last[1] > since:
                part = base.execute("select json_extract(data, '$.name'), json_extract(data, '$.state.status') from session_part "
                                    "where session_id = ? and type = 'tool' order by time_created desc limit 1", (session,)).fetchone()
                states[session] = 'ask' if part and part[0] == 'question' and part[1] not in ('completed', 'error') else 'busy'
        if time.time() - self.counted > 30 or 'busy' not in states.values():
            self.count(base)
        return states


class Antigravity(Database):
    def __init__(self, path=HOME / '.gemini/antigravity/conversation_summaries.db'):
        super().__init__(path)

    def query(self, base):
        rows = base.execute("select conversation_id, status, killed from conversation_summaries where parent_conversation_id = '' "
                            'order by last_modified_time desc limit 12').fetchall()
        return {key: 'busy' if status.endswith('_RUNNING') and not killed else 'ask' if 'WAITING' in status else 'idle'
            for key, status, killed in rows}


class Cursor(Database):
    def __init__(self, path=ROAMING / 'Cursor/User/globalStorage/state.vscdb'):
        super().__init__(path)

    def query(self, base):
        since = (time.time() - STALE) * 1000
        rows = base.execute("select key, json_extract(value, '$.status'), json_extract(value, '$.lastUpdatedAt') "
                            "from cursorDiskKV where key like 'composerData:%'").fetchall()
        return {key: 'busy' if status == 'generating' and (at or 0) > since else 'idle' for key, status, at in rows}


class Presence(Source):
    """L'application n'ecrit rien de lisible : on sait seulement si elle est ouverte."""
    activity = False


class App:
    def __init__(self, key, name, robot, appid, marks, places, source):
        self.key, self.name, self.robot, self.appid, self.marks, self.places, self.source = key, name, robot, appid, marks, places, source

    @property
    def installed(self):
        return any(p.exists() for p in self.places)


APPS = [
    App('codex', 'Codex', 'Nimbo', 'OpenAI.Codex_2p2nqsd0c76g0!App', ['\\openai.codex_'],
        [LOCAL / 'Packages/OpenAI.Codex_2p2nqsd0c76g0', HOME / '.codex/sessions'], Codex),
    App('claude', 'Claude', 'Sol', 'Claude_pzs8sxrjxfjjc!Claude', ['\\windowsapps\\claude_', '\\anthropicclaude\\'],
        [LOCAL / 'Packages/Claude_pzs8sxrjxfjjc', HOME / '.claude/projects'], Claude),
    App('opencode', 'OpenCode', 'Bloc', 'ai.opencode.desktop', ['\\ai.opencode.desktop\\'],
        [LOCAL / 'Programs/ai.opencode.desktop', HOME / '.local/share/opencode/opencode.db'], OpenCode),
    App('antigravity', 'Antigravity', 'Lévi', 'electron.app.Antigravity', ['\\programs\\antigravity\\'],
        [LOCAL / 'Programs/antigravity'], Antigravity),
    App('cursor', 'Cursor', 'Prisme', 'Anysphere.Cursor', ['\\programs\\cursor\\'], [LOCAL / 'Programs/cursor'], Cursor),
    App('copilot', 'Copilot', 'Hublot', 'Microsoft.MicrosoftOfficeHub_8wekyb3d8bbwe!Microsoft.MicrosoftOfficeHub',
        ['\\microsoft.microsoftofficehub_', '\\microsoft.copilot_'],
        [LOCAL / 'Packages/Microsoft.MicrosoftOfficeHub_8wekyb3d8bbwe'], Presence),
    App('grok', 'Grok', 'Orbi', 'com.anysphere.sand', ['\\programs\\grok bot\\'], [LOCAL / 'Programs/Grok Bot'], Presence),
]
