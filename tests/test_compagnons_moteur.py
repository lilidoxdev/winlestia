"""Moteur des compagnons IA : vie du robot sur le bureau et lecture locale de l'activité et des quotas (données fictives)."""
import json, os, random, sqlite3, sys, tempfile, time, unittest  # noqa: E401
from pathlib import Path

sys.path.append(str(Path(__file__).resolve().parents[1] / 'src' / 'frontend' / 'compagnons'))
import sources, win  # noqa: E401, E402
from codex_watch import CodexWatch  # noqa: E402
from vie import Vie  # noqa: E402


class Monde:
    def __init__(self):
        self.boites = {7: (500, 600, 1100, 900)}
    def maison(self): return 2000., 500., .8
    def rang(self): return 0
    def bord(self, rang): return 16., 950. - 200 * rang
    def zone(self, x, y): return 0, 0, 3440, 1416
    def appuis(self, zone): return win.free_edges(list(self.boites.items()), zone)
    def widgets(self): return win.shelves(list(self.boites.items()), set(self.boites), self.zone(0, 0), 150, 20)
    def tient(self, cadre, x): return cadre[1] >= 150 and 50 <= x <= 3390
    def cadre(self, h): return self.boites.get(h)
    scenes = [[2., 2., 2.], [2., 1.5]]
    ecart = 180.
    copains = ()
    def autres(self): return self.copains
    def voisins(self): return [v.domaine for v in self.copains if v.domaine]


def laisser(vie, secondes, dt=.02):
    for _ in range(int(secondes / dt)):
        vie.avance(dt)


class VieTest(unittest.TestCase):
    def test_jamais_l_un_sur_l_autre(self):
        for graine in range(12):
            vies = [Vie(Monde(), random.Random(graine * 10 + i)) for i in range(5)]
            for i, v in enumerate(vies):
                v.monde.copains = [w for w in vies if w is not v]
                v.monde.boites = {}
                v.travailler() if i == 1 else v.sortir()
            vies[4].attraper(vies[1].x, 300); vies[4].lacher(False)
            for tour in range(6000):
                for v in vies:
                    if not v.dehors and not v.plan: v.sortir()
                    v.avance(.03)
                poses = sorted(v.x for v in vies if v.dehors and v.appui and v.pas and v.pas[0] not in ('vol', 'chute', 'sort')
                               and v.domaine
                               and v.domaine[1] - 1 <= v.x <= v.domaine[2] + 1)
                self.assertTrue(all(b - a > 178 for a, b in zip(poses, poses[1:])), (graine, tour, poses))

    def test_il_reste_dehors_et_varie_ses_activites(self):
        vus = set()
        for graine in range(6):
            vies = [Vie(Monde(), random.Random(graine * 10 + i)) for i in range(3)]
            for v in vies:
                v.monde.copains = [w for w in vies if w is not v]; v.monde.boites = {}; v.sortir()
            laisser(vies[0], .5); laisser(vies[1], .5); laisser(vies[2], .5)
            for tour in range(40000):
                for v in vies:
                    v.avance(.05)
                    self.assertTrue(v.dehors and -1 < v.x < 3441 and 0 < v.y <= 1419, (graine, tour, v.x, v.y, v.pas))
                    vus |= {v.anim, v.engin}
                self.assertLessEqual(sum(v.engin in ('ballon', 'bateau', 'balle_d', 'balle_g') for v in vies), 1)
        self.assertLessEqual({'ballon', 'bateau', 'parlote', 'lit', 'cafe', 'guitare', 'dort', 'assis'}, vus)
        self.assertTrue(vus & {'balle_d', 'balle_g'} and vus & {'skate_d', 'skate_g'} and vus & {'tire_d', 'tire_g'}, vus)

    def test_lache_au_bord_il_revient_au_large(self):
        class Garde(Monde):
            def zone(self, x, y): return 260, 46, 3180, 1390
        for x, y in ((5, 300), (3435, 1300), (3300, 1438), (900, 1438), (3435, -40)):
            m = Garde(); m.boites = {}; v = Vie(m, random.Random(1)); v.attraper(x, y); v.lacher(False)
            pas = []
            for _ in range(200):
                avant = v.x; v.avance(.016); pas.append(abs(v.x - avant))
            self.assertTrue(260 <= v.x <= 3180 and v.y == 1390, (x, y, v.x, v.y))
            self.assertLess(max(pas), 90, 'il glisse, il ne saute pas')
        for graine in range(4):
            m = Garde(); m.boites = {}; v = Vie(m, random.Random(graine)); v.sortir(); laisser(v, 3)
            for _ in range(20000):
                v.avance(.05); self.assertTrue(259 <= v.x <= 3181 and v.y <= 1396, (graine, v.x, v.y, v.pas))

    def test_tenu_il_reste_sous_la_souris(self):
        v = Vie(Monde(), random.Random(1)); v.attraper(800, 700)
        for i in range(50):
            v.porter(800 + 37 * i, 700 - 9 * i, .008); self.assertEqual((v.x, v.y), (800 + 37 * i, 700 - 9 * i))

    def test_range_dans_le_dock(self):
        v = Vie(Monde(), random.Random(1)); v.sortir(); laisser(v, 20); v.ranger(); laisser(v, 15)
        self.assertFalse(v.dehors); v.envie(9999); self.assertFalse(v.dehors or v.plan)
        v.sortir(); laisser(v, 20); self.assertTrue(v.dehors)

    def test_une_discussion_interrompue(self):
        a, b = (Vie(Monde(), random.Random(i)) for i in range(2))
        a.monde.boites = b.monde.boites = {}; a.monde.copains, b.monde.copains = [b], [a]
        a.sortir(); b.sortir()
        for _ in range(40000):
            a.avance(.05); b.avance(.05)
            if a.mots or b.mots: break
        self.assertTrue(a.ami is b and b.ami is a and abs(a.x - b.x) >= 180)
        a.travailler(); b.avance(.05); b.avance(.05)
        self.assertEqual((b.ami, b.mots, b.engin == 'parlote', a.engin), (None, None, False, ''))

    def test_plus_de_quota_il_dort(self):
        v = Vie(Monde(), random.Random(1)); v.fatigue = True; v.sortir(); laisser(v, 90)
        self.assertEqual((v.anim, v.dehors), ('dort', True))

    def test_lache_au_dessus_d_un_widget(self):
        v = Vie(Monde(), random.Random(1)); v.attraper(800, 200); v.lacher(False)
        hauteurs = []
        for _ in range(200):
            v.avance(.016); hauteurs.append(v.y)
        self.assertLessEqual(max(hauteurs), 600, 'il ne traverse pas le widget')
        touche = hauteurs.index(600)
        self.assertLess(min(hauteurs[touche:touche + 20]), 590, 'il rebondit')
        self.assertEqual((v.y, v.appui[0], v.niveau, v.perche), (600, 7, 'widget', True))
        x = v.x; v.monde.boites[7] = (560, 640, 1160, 940); v.avance(.02)
        self.assertEqual((v.y, v.dehors), (640, True)); self.assertAlmostEqual(v.x, x + 60, delta=3)
        del v.monde.boites[7]; laisser(v, 4)
        self.assertEqual((v.y, v.appui[0], v.perche), (1416, 0, False))

    def test_la_place_a_retenir_est_connue_des_qu_il_est_pose(self):
        v = Vie(Monde(), random.Random(1)); v.attraper(800, 300); v.lacher(False); laisser(v, 3)
        self.assertEqual(v.place_perchee(), (7, v.x - v.cadre[0]))
        v.attraper(800, 300); self.assertIsNone(v.place_perchee())

    def test_il_reste_assis_sur_son_widget(self):
        for graine in range(4):
            v = Vie(Monde(), random.Random(graine)); v.attraper(800, 300); v.lacher(False); laisser(v, 3)
            temps = {}
            for _ in range(60000):  # cinquante minutes
                v.avance(.05); temps[v.anim] = temps.get(v.anim, 0) + 1
                self.assertTrue(v.perche and v.y == 600 and 500 <= v.x <= 1100, (graine, v.x, v.y, v.pas))
            self.assertGreater(temps['perche'], 60000 * .4, 'le plus souvent les pieds dans le vide')
            self.assertGreater(len(temps), 4, temps)

    def test_lache_sur_la_face_il_grimpe(self):
        v = Vie(Monde(), random.Random(1)); v.attraper(800, 820); v.lacher(False); laisser(v, 3)
        self.assertEqual((v.y, v.perche), (600, True))

    def test_pose_au_bord_il_se_rattrape(self):
        v = Vie(Monde(), random.Random(1)); v.attraper(505, 560); v.lacher(False); vus = set()
        for _ in range(300):
            v.avance(.016); vus.add(v.anim)
        self.assertIn('equilibre', vus); self.assertTrue(v.perche and v.x > 520)

    def test_lance_contre_le_bord_il_rebondit(self):
        m = Monde(); m.boites = {}; v = Vie(m, random.Random(1)); v.attraper(3300, 600)
        for i in range(8):
            v.porter(3300 + 8 * i, 600, .008)
        v.lacher(False); self.assertGreater(v.vx, 300); sens = []
        for _ in range(200):
            v.avance(.016); sens.append(v.vx); self.assertLessEqual(v.x, 3441)
        self.assertLess(min(sens), 0); self.assertEqual((v.y, v.vx), (1416, 0))

    def test_il_revient_sur_son_widget_apres_un_message(self):
        v = Vie(Monde(), random.Random(1)); v.attraper(800, 300); v.lacher(False); laisser(v, 4)
        v.venir('done', 1); laisser(v, 8); self.assertTrue(v.bord)
        v.rentrer(); laisser(v, 8); self.assertEqual((v.y, v.perche), (600, True))
        v.travailler(); laisser(v, 5); self.assertEqual((v.anim, v.perche), ('travail', True))

    def test_deux_robots_sur_un_widget(self):
        a, b = (Vie(Monde(), random.Random(i)) for i in range(2)); a.monde.copains, b.monde.copains = [b], [a]
        for v, x in ((a, 700), (b, 760)):
            v.attraper(x, 400); v.lacher(False)
            for _ in range(300):
                a.avance(.016); b.avance(.016)
        self.assertTrue(a.perche and b.perche); self.assertGreater(abs(a.x - b.x), 150)

    def test_seule_une_fenetre_cache_le_dessus_d_un_widget(self):
        boites = [(1, (500, 300, 850, 588)), (2, (500, 600, 850, 900)), (3, (860, 600, 1200, 900))]
        self.assertEqual({h for h, *_ in win.shelves(boites, {1, 2, 3}, (0, 0, 3440, 1416), 150, 20)}, {1, 2, 3})
        fenetre = (9, (400, 200, 900, 1000))  # une vraie fenetre devant le cache
        self.assertEqual({h for h, *_ in win.shelves([fenetre] + boites, {1, 2, 3}, (0, 0, 3440, 1416), 150, 20)}, {3})

    def test_ecran_couvert(self):
        m = Monde(); m.boites = {7: (0, 0, 3440, 1440)}
        v = Vie(m, random.Random(1))
        self.assertTrue(v.sortir()); laisser(v, 8)  # derriere les fenetres, pas au dock
        self.assertEqual((v.dehors, v.y, v.niveau), (True, 1416, 'fond'))
        v.attraper(800, 200); v.lacher(False); laisser(v, 2)
        self.assertEqual((v.y, v.niveau), (1416, 'fond'))

    def test_annonce_au_bord_puis_retour_au_fond(self):
        m = Monde(); m.boites = {}; v = Vie(m, random.Random(1)); self.assertTrue(v.sortir()); laisser(v, 6)
        v.venir('done', 1)
        for _ in range(1500):  # jamais au premier plan, jamais pose au milieu de l'ecran
            v.avance(.02); self.assertEqual(v.niveau, 'fond')
            if v.bord: break
        v.avance(.02)
        self.assertEqual((v.bord, v.parole, v.anim, v.x, v.y), (True, 'done', 'coucou', 16, 750))
        laisser(v, 30); self.assertTrue(v.bord)
        v.rentrer(); self.assertEqual((v.bord, v.parole), (False, '')); laisser(v, 6)
        self.assertEqual((v.dehors, v.niveau), (True, 'fond'))

    def test_question_depuis_le_dock(self):
        v = Vie(Monde(), random.Random(1)); v.venir('ask'); laisser(v, .1)
        self.assertEqual((v.bord, v.dehors, v.parole, v.anim), (True, True, 'ask', 'question'))
        v.travailler(); self.assertEqual((v.bord, v.parole), (False, ''))

    def test_travail(self):
        v = Vie(Monde(), random.Random(1)); v.travailler(); laisser(v, 60)
        self.assertEqual((v.anim, v.y), ('travail', 1416)); self.assertFalse(v.bouge)

    def test_bord_cache_par_une_fenetre_devant(self):
        boites = [(1, (600, 400, 900, 700)), (2, (500, 600, 1100, 900))]
        bords = win.free_edges(boites, (0, 0, 3440, 1416))
        self.assertIn((2, 940, 1060, 600), bords)
        self.assertFalse(any(h == 2 and a < 900 and b > 600 for h, a, b, y in bords))


class SourceTest(unittest.TestCase):
    def test_claude(self):
        with tempfile.TemporaryDirectory() as d:
            d = Path(d); (d / 'sessions').mkdir(); (d / 'projects/p').mkdir(parents=True); (d / 'data/claude_x').mkdir(parents=True)
            t = time.time()
            (d / 'data/claude_x/plan-usage-history.json').write_text(json.dumps({'samples': [
                {'t': (t - 60) * 1000, 'u': {'fh': 8, 'sd': 65}},
                {'t': (t - 9999) * 1000, 'u': {'fh': 99}}]}))
            def etat(s): (d / 'sessions/1.json').write_text(json.dumps({'pid': os.getpid(), 'sessionId': 'abc', 'status': s}))
            def ligne(*parts, **k):
                with (d / 'projects/p/abc.jsonl').open('a') as f: f.write(json.dumps({'message': {'content': list(parts)}, **k}) + '\n')
            c = sources.Claude(d, d / 'data'); etat('idle')
            self.assertEqual(c.poll(), []); self.assertEqual((c.remaining(1), c.remaining(2)), ((92, 0), (35, 0)))
            etat('busy'); self.assertEqual(c.poll(), ['start']); self.assertEqual(c.poll(), [])
            ligne({'type': 'tool_use', 'name': 'AskUserQuestion'}); self.assertEqual(c.poll(), ['ask'])
            ligne({'type': 'tool_result'}); self.assertEqual(c.poll(), ['answer'])
            ligne(quotaLimits={'status': 'rejected', 'resetsAt': t + 500, 'rateLimitType': 'five_hour'})
            etat('idle'); self.assertEqual(c.poll(), ['done']); self.assertEqual(c.remaining(1), (0, t + 500))

    def test_opencode(self):
        with tempfile.TemporaryDirectory() as d:
            p = Path(d) / 'o.db'; b = sqlite3.connect(p)
            b.executescript('create table session_v2(id, parent_id, time_updated); '
                            'create table session_message(session_id, type, seq, time_created, time_updated, data);'
                            'create table session_part(session_id, type, time_created, data)')
            n = int(time.time() * 1000)
            def msg(k, s): b.execute('insert into session_message values(?,?,?,?,?,?)', ('a', k, s, n, n, '{}')); b.commit()
            b.execute("insert into session_v2 values('a', null, ?)", (n,)); msg('idle', 1)
            o = sources.OpenCode(p); self.assertEqual(o.poll(), [])
            msg('user', 2); o.mark = None; self.assertEqual(o.poll(), ['start'])
            b.execute("insert into session_part values('a','tool',?,?)", (n, '{"name":"question","state":{"status":"running"}}'))
            b.commit()
            o.mark = None
            self.assertEqual(o.poll(), ['ask'])
            b.execute("update session_part set data=?", ('{"name":"question","state":{"status":"completed"}}',))
            msg('assistant', 3)
            o.mark = None
            self.assertEqual(o.poll(), ['answer']); msg('idle', 4); o.mark = None; self.assertEqual(o.poll(), ['done'])
            self.assertEqual((o.usage['today'], o.remaining(1)), ((1, 0), None))
            def rep(seq, quand, data):
                b.execute('insert into session_message values(?,?,?,?,?,?)', ('a', 'assistant', seq, quand, quand, json.dumps(data)))
                b.commit()
                o.mark, o.counted = None, 0
                o.poll()
            rep(0, n - 3 * 86400000, {'tokens': {'input': 100, 'output': 20, 'reasoning': 5, 'cache': {'read': 1000}}})
            self.assertEqual(o.usage['week'], (2, 1125)); self.assertEqual(o.usage['today'], (1, 0))
            rep(5, n + 1, {'error': {'type': 'provider.free-limit', 'retryAfterMs': 600000}})
            self.assertEqual(o.remaining(1)[0], 0)
            self.assertAlmostEqual(o.remaining(1)[1], n / 1000 + 600, delta=1)
            self.assertIsNone(o.remaining(2))
            self.assertEqual(o.usage['week'][0], 2)
            rep(6, n + 2, {}); self.assertIsNone(o.remaining(1))
            b.close()


def line(kind, typ='event_msg', **p):
    return json.dumps({'timestamp': '2026-12-25T00:00:00Z', 'type': typ, 'payload': {'type': kind, **p}}, separators=(',', ':')) + '\n'
ASK = line('function_call', 'response_item', name='request_user_input_async')
USER = line('message', 'response_item', role='user')

class Watch(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(); self.addCleanup(self.tmp.cleanup)
        self.file = Path(self.tmp.name, '2026', '12', '25', 'a.jsonl'); self.file.parent.mkdir(parents=True)
        self.file.write_text(line('task_started', turn_id='0') + line('task_complete', turn_id='0'))
        self.w = CodexWatch(self.tmp.name)
    def add(self, text):
        with self.file.open('a') as h: h.write(text)
        return self.w.poll()
    def test_silence_au_demarrage(self): self.assertEqual(self.w.poll(), []); self.assertFalse(self.w.working)
    def test_cycle(self):
        self.w.poll()
        self.assertEqual(self.add(line('task_started', turn_id='1')), ['start']); self.assertTrue(self.w.working)
        self.assertEqual(self.add(ASK), ['ask']); self.assertTrue(self.w.asking)
        self.assertEqual(self.add(USER), ['answer']); self.assertEqual(self.add(USER), [])
        self.assertEqual(self.add(line('task_complete', turn_id='1')), ['done']); self.assertFalse(self.w.working)
    def test_sous_agent_ignore(self):
        self.w.poll(); self.assertEqual(self.add(line('task_complete', turn_id='2', root_turn_id='1')), [])
    def test_ligne_coupee(self):
        self.w.poll(); t = line('task_started', turn_id='1')
        self.assertEqual(self.add(t[:30]), []); self.assertEqual(self.add(t[30:]), ['start'])
    def test_nouvelle_session(self):
        self.w.poll()
        self.file.with_name('b.jsonl').write_text(line('task_started', turn_id='1'))
        self.assertEqual(self.w.poll(), ['start'])
    def test_quota(self):
        f = time.time() + 999
        self.w.poll(); self.assertIsNone(self.w.remaining(1))
        self.add(line('token_count', rate_limits={'limit_id': 'codex', 'primary': {'used_percent': 11.0, 'window_minutes': 300,
            'resets_at': f},
            'secondary': {'used_percent': 38.0, 'window_minutes': 10080, 'resets_at': 1}}))
        self.assertEqual(self.w.remaining(1), (89, f)); self.assertEqual(self.w.remaining(2), (100, 0))
