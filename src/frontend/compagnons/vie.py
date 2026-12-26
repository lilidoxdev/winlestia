"""La vie d'un robot : ce qu'il fait, ou il marche, comment il vole et tombe. Sans Qt, pour etre teste seul.

Il vit dehors, sur le fond d'ecran, et n'en part que si l'utilisateur le range dans le dock.
`monde` fournit : maison() -> (x, y, taille) des pieds de son personnage sur le dock,
zone(x, y) -> (gauche, haut, droite, sol), bord(rang) -> (x, y) d'ou il salue, appuis(zone) -> [(hwnd, gauche, droite, y)], cadre(hwnd),
voisins() -> [(hwnd, gauche, droite)] les places prises par les autres, ecart : la distance a garder avec eux,
autres() -> les autres vies, scenes -> [[duree de chaque replique]].
"""
import math
import random
from collections import deque

FLANERIE, ROULE, VOL, GRAVITE = 85, 170, 300, 2600
PASSAGE = .05  # taille a laquelle il disparait derriere le bord de l'ecran
# calmes : ils s'animent par moments, puis ne coutent plus rien
CALMES = (('assis', 18, 36, 4), ('lit', 25, 50, 4), ('cafe', 20, 40, 3), ('dort', 30, 60, 1), ('repos', 6, 12, 2))
VIFS = (('jongle', 6, 10, 2), ('danse', 6, 10, 2), ('repare', 7, 12, 2), ('guitare', 9, 16, 3), ('coucou', 3, 5, 1))
SORTIES = (('flaner', 5), ('causer', 5), ('jouer', 3), ('voler', 3), ('naviguer', 3))
VOYAGES = ('ballon', 'bateau', 'balle_d', 'balle_g')  # un seul a la fois sur le bureau
PERCHES = (('perche', 25, 50, 12), ('cafe', 15, 30, 2), ('guitare', 9, 16, 2), ('lit', 20, 40, 1), ('coucou', 3, 5, 1),
    ('jongle', 6, 10, 1), ('danse', 6, 10, 1))
REBOND, MOLLE = .36, 380  # part de vitesse gardee en touchant le sol ; en dessous de cette vitesse il ne rebondit plus
CADENCE = {'vol': 16, 'chute': 16, 'vers': 33, 'plane': 50, 'balle': 40, 'recoit': 40}  # ms entre deux images, selon la vitesse
PASSE = 1.3  # secondes entre deux coups de pied dans la balle


class Vie:
    def __init__(self, monde, alea=None):
        self.monde, self.alea = monde, alea or random.Random()
        self.x = self.y = 0.0
        self.taille, self.anim, self.allure = 1.0, 'repos', 1.0
        self.dehors = self.tenu = self.calme = False
        self.parole = ''      # 'done' ou 'ask' quand il parle a l'utilisateur
        self.bord = False     # penche au bord de l'ecran, le temps de prevenir
        self.travaille = False
        self.niveau = 'fond'  # 'fond' sur le bureau, hwnd devant lequel il se tient, ou 'dessus'
        self.appui = None     # (hwnd, gauche, droite, y) sous ses pieds
        self.cadre = None
        self.domaine = None   # (hwnd, gauche, droite) : la place qu'il se reserve, ou aucun autre ne vient
        self.engin = ''       # '', 'ballon', 'bateau', 'parlote' ou 'balle_d', 'balle_g' : ce que montre sa fenetre
        self.plie = False     # l'engin se replie
        self.sens = 1
        self.balle = 0.0, 0.0 # la balle, depuis ses pieds
        self.mots = None      # (scene, replique) quand il parle a un autre
        self.ami = None       # l'autre, pendant qu'ils font quelque chose ensemble
        self.fatigue = False  # plus de quota : il dort
        self.range = False    # l'utilisateur l'a range dans le dock
        self.plan = deque()
        self.pas = None       # etape en cours
        self.temps = 0.0
        self.pose = 0.0       # temps restant a l'endroit choisi par l'utilisateur
        self.sortie = self.alea.uniform(1, 5)
        self.vx = self.vy = 0.0
        self.penche = 0.0     # la meme inclinaison, sans pas
        self.roulis = 0       # degres dont il se balance quand on le porte ou qu'il vole
        self.suit = 0.0       # secondes pendant lesquelles il suit de pres le widget qu'on deplace
        self.perchoir = None  # (hwnd, distance au bord gauche) : le widget ou l'utilisateur l'a pose

    @property
    def perche(self):
        """Il est sur un widget."""
        return bool(self.appui and self.appui[0])

    # --- rythme
    @property
    def bouge(self):
        return self.tenu or bool(self.pas) and self.pas[0] in CADENCE

    def delai(self):
        """Millisecondes avant le prochain passage : rapide seulement en mouvement."""
        return (CADENCE[self.pas[0]] if self.bouge and not self.tenu else 16 if self.suit > 0
                else 250 if self.dehors and not self.bord else 1000)

    @property
    def presse(self):
        """Il va prevenir l'utilisateur : rien ne doit l'arreter."""
        return self.tenu or self.bord or any(p[0] == 'pencher' for p in (self.pas, *self.plan) if p)

    def avance(self, dt):
        if self.tenu:
            return
        if self.ami and self.ami.ami is not self:  # l'autre a ete appele ailleurs
            self.ordonner()
        self.pose, self.suit = max(0, self.pose - dt), max(0, self.suit - dt)
        if self.dehors and self.perche and not (self.pas and self.pas[0] in ('vol', 'chute')):
            self.suivre()
        if not self.pas:
            self.suite()
        if self.pas:
            self.temps += dt
            if getattr(self, '_' + self.pas[0])(dt, *self.pas[1:]):
                self.pas = None
                if self.plan:
                    self.suite()

    def suite(self):
        if not self.plan and self.dehors:
            self.improviser()
        if self.plan:
            self.pas, self.temps = self.plan.popleft(), 0.0
            self.depart = (self.x, self.y, self.taille)
            debut = getattr(self, '_debut_' + self.pas[0], None)
            if debut:
                debut(*self.pas[1:])

    def ordonner(self, *etapes):
        self.plan, self.pas = deque(etapes), None
        self.engin, self.plie, self.mots, self.ami = '', False, None, None

    # --- etapes : rendent Vrai quand elles sont finies
    def _debut_sort(self):
        if not self.dehors:
            self.x, self.y, self.taille = self.monde.maison()
            self.dehors, self.appui, self.niveau = True, None, 'fond'

    def _sort(self, dt):
        return True

    def _debut_vol(self, x, y, appui, niveau, taille=1.0):
        self.anim, self.allure = 'vole', 1.0
        if niveau:
            self.niveau = niveau

    def _vol(self, dt, x, y, appui, niveau, taille=1.0):
        x0, y0, t0 = self.depart
        loin = math.hypot(x - x0, y - y0)
        duree = max(.7, min(4.5, loin / VOL))
        t = 1 if self.calme else min(1, self.temps / duree)
        e = t * t * (3 - 2 * t)
        self.x = x0 + (x - x0) * e
        self.y = y0 + (y - y0) * e - min(150, 40 + loin * .2) * math.sin(math.pi * e)
        g = min(1, t * 2.2) if taille >= t0 else max(0, (t - .55) / .45)
        self.taille = t0 + (taille - t0) * g
        if t < 1:
            return False
        self._prendre(appui)
        return True

    def _debut_vers(self, x, vitesse=FLANERIE):
        self.anim = ('droite', 'gauche', 'skate_d', 'skate_g')[(vitesse == ROULE) * 2 + (x < self.x)]
        self.allure = 1.0

    def _vers(self, dt, x, vitesse=FLANERIE):
        reste, pas = x - self.x, vitesse * dt
        if self.calme or abs(reste) <= pas:
            self.x = x
            return True
        self.x += math.copysign(pas, reste)
        return False

    def _debut_joue(self, anim, duree):
        self.anim, self.allure = anim, 1.0

    def _joue(self, dt, anim, duree):
        return duree is not None and self.temps >= duree

    def _debut_dit(self, scene, i, anim, duree):
        self.mots, self.anim = (scene, i), anim

    def _dit(self, dt, scene, i, anim, duree):
        if self.temps < duree:
            return False
        self.mots = None
        return True

    def _debut_embarque(self, engin):
        self.engin, self.plie, self.anim = engin, False, 'coucou'

    def _embarque(self, dt, engin):
        return self.calme or self.temps >= 1

    def _debut_debarque(self):
        self.plie, self.anim = True, 'repos'

    def _debarque(self, dt):
        if self.temps < .35 and not self.calme:
            return False
        self.engin, self.plie = '', False
        return True

    def _debut_quitte(self):
        """La montgolfiere a pris de la hauteur : sa place au sol est libre."""
        self.appui = self.domaine = None

    def _quitte(self, dt):
        return True

    def _debut_plane(self, x, y, vitesse, anim):
        if self.engin == 'bateau':
            self.sens = 1 if x > self.x else -1
            anim = 'parle_d' if self.sens > 0 else 'parle_g'
        self.anim = anim

    def _plane(self, dt, x, y, vitesse, anim):
        x0, y0, _ = self.depart
        duree = max(1, math.hypot(x - x0, y - y0) / vitesse)
        t = 1 if self.calme else min(1, self.temps / duree)
        doux = min(.45, 1.5 / duree)  # il part et s'arrete en douceur
        e = (t * t / (2 * doux) if t < doux else 1 - doux - (1 - t) ** 2 / (2 * doux) if t > 1 - doux else t - doux / 2) / (1 - doux)
        self.x, self.y = x0 + (x - x0) * e, y0 + (y - y0) * e
        if self.engin == 'ballon' and y == y0 or self.engin == 'bateau':
            self.y += (2 if self.engin == 'bateau' else 5) * math.sin(self.temps * 1.4) * min(1, t * duree, (1 - t) * duree)
        return t == 1

    def _debut_viser(self):
        """La montgolfiere choisit ou se poser, loin des autres."""
        sol = min(self.sols(), key=lambda a: max(a[1] - self.x, self.x - a[2], 0))
        self.domaine = None
        parts = self.libres(sol, 35)
        x = min((max(s, min(e, self.x)) for s, e in parts), key=lambda v: abs(v - self.x)) if parts else self.reserver(sol, self.x)
        self.domaine, self.arrivee = (sol[0], x, x), sol
        self.plan.extendleft(reversed([('plane', x, self.y, 32, 'repos'), ('plane', x, sol[3], 45, 'coucou'), ('pose',), ('debarque',)]))

    def _viser(self, dt):
        return True

    def _debut_pose(self):
        self._prendre(self.arrivee)

    def _pose(self, dt):
        return True

    def _debut_rencontre(self, quoi):
        """Il a rejoint son ami : ils parlent, ou se font des passes."""
        ami, sens = self.ami, 1 if self.ami.x > self.x else -1
        ici, la = ('d', 'g') if sens > 0 else ('g', 'd')
        self.fixer(ami)
        if quoi == 'jouer' and self.seul_en_voyage():  # sinon quelqu'un est parti en balade entre-temps : ils parlent
            duree = PASSE * 2 * self.alea.randint(4, 7) + .9
            self.engin, self.sens = 'balle_' + ici, sens
            self.plan.extendleft([('joue', 'fini', 1.5), ('mode', ''), ('balle', sens, duree)])
            ami.plan, ami.pas = deque([('recoit', -sens, duree), ('mode', ''), ('joue', 'fini', 1.5)]), None
            return
        scene = self.alea.randrange(len(self.monde.scenes))
        plans = [('mode', 'parlote')], [('mode', 'parlote')]
        for i, duree in enumerate(self.monde.scenes[scene]):
            plans[i % 2].append(('dit', scene, i, 'parle_' + (la if i % 2 else ici), duree))
            plans[1 - i % 2].append(('joue', 'ecoute_' + (ici if i % 2 else la), duree))
        self.plan.extendleft(reversed(plans[0] + [('mode', ''), ('joue', 'coucou', 2)]))
        ami.plan, ami.pas = deque(plans[1] + [('mode', ''), ('joue', 'coucou', 2)]), None

    def _rencontre(self, dt, quoi):
        return True

    def _debut_mode(self, engin):
        self.engin = engin

    def _mode(self, dt, engin):
        return True

    def _tirer(self, t, moi, sens):
        """Son geste a l'instant t : il tape un coup sur deux."""
        cote, coup = 'd' if sens > 0 else 'g', round((t - .9) / PASSE)
        for n in (coup, coup + 1):
            if n >= 0 and n % 2 == moi and -.25 <= t - .9 - n * PASSE < .3:
                self.anim = 'tire_' + cote
                return
        self.anim = 'ecoute_' + cote

    def _balle(self, dt, sens, duree):
        t = self.temps
        loin, bout = abs(self.ami.x - self.x), 50 * self.monde.ecart / 180
        n = (t - .9) / PASSE
        q = max(0, n % 1) if n > 0 else 0
        a, b = (bout, loin - bout) if int(max(0, n)) % 2 == 0 else (loin - bout, bout)
        self.balle = sens * (a + (b - a) * q), -.45 * bout * 4 * q * (1 - q)
        self._tirer(t, 0, sens)
        return t >= duree or self.calme

    def _recoit(self, dt, sens, duree):
        self._tirer(self.ami.temps if self.ami.pas and self.ami.pas[0] == 'balle' else self.temps, 1, sens)
        return self.temps >= duree or self.calme

    def _debut_pencher(self, sorte, rang):
        """Il surgit du bord de l'ecran et parle."""
        self.x, self.y = self.monde.bord(rang)
        self.dehors = self.bord = True
        self.domaine = None
        self.parole, self.appui, self.niveau, self.taille = sorte, None, 'fond', PASSAGE

    def _pencher(self, dt, sorte, rang):
        return True

    def _debut_chute(self):
        self.anim, self.allure = 'attrape', 1.0
        self.appui = None
        self.cible = self.dessous()
        if self.cible[0] and self.cible[3] < self.y - 1 and not self.calme:  # pose sur le widget lui-meme : il saute sur son bord
            self.vx, self.vy = 0, -math.sqrt(2 * GRAVITE * (self.y - self.cible[3] + 30))

    def _chute(self, dt):
        self.vy += GRAVITE * dt
        avant = self.x
        self.x += self.vx * dt
        self.vx *= max(0, 1 - 1.2 * dt)
        self.balancer(self.vx * .02, dt)
        gauche, _, droite, _ = self.monde.zone(self.x, self.y)
        gauche, droite = gauche + 60, droite - 60
        if self.cible[0]:  # un widget pres du bord de l'ecran l'accueille aussi
            gauche, droite = min(gauche, self.cible[1]), max(droite, self.cible[2])
        dedans = max(gauche, min(droite, self.x))
        if dedans != self.x and gauche <= avant <= droite:  # lance contre le bord : il rebondit
            self.x, self.vx = dedans, -self.vx * .55
        loin = abs(dedans - self.x) > 1 and not self.calme
        if loin:  # lache trop pres d'un bord : il revient en glissant
            self.vx = 0
            self.x += (dedans - self.x) * min(1, 9 * dt)
        else:
            self.x = dedans
        if not self.cible[1] - 45 <= self.x <= self.cible[2] + 45:
            self.cible = self.dessous()
        if self.y > self.cible[3] + 1 and not self.calme and self.vy < 0 and self.cible[0]:  # en plein saut
            self.y += self.vy * dt
            return False
        if self.y > self.cible[3] + 1 and not self.calme:  # lache plus bas que le sol : il remonte
            self.vy = 0
            self.y += (self.cible[3] - self.y) * min(1, 12 * dt)
            return False
        self.y += self.vy * dt
        if self.y < self.cible[3] - 1:
            return False
        if loin:
            self.y, self.vy = self.cible[3], 0
            return False
        self.y = self.cible[3]
        if self.vy > MOLLE and not self.calme:
            self.vx, self.vy = self.vx * .7, -self.vy * REBOND
            return False
        self.vx = self.vy = self.roulis = 0
        self._prendre(self.cible)
        self.niveau = 'widget' if self.cible[0] else 'fond'
        return True

    def _debut_equilibre(self):
        """Pose trop pres du vide, il bat des bras, puis revient d'un pas."""
        if self.perche:
            _, a, b, _ = self.appui
            dedans = max(a + 24, min(b - 24, self.x))
            if abs(dedans - self.x) > 12 and not self.calme:
                self.anim, self.allure = 'equilibre', 1.0
                self.plan.appendleft(('vers', dedans))
                return
        self.temps = 9

    def _equilibre(self, dt):
        return self.temps > 1.4

    def _debut_rentre(self):
        self.x, self.y, self.taille = self.monde.maison()
        self.dehors = self.bord = False
        self.domaine = None
        self.appui, self.anim, self.parole = None, 'repos', ''
        self.engin = ''

    def _rentre(self, dt):
        return True

    # --- appuis
    def _prendre(self, appui):
        self.appui, self.cadre = appui, None
        if appui and appui[0]:
            self.cadre = self.monde.cadre(appui[0])
            if not self.cadre or abs(self.cadre[1] - appui[3]) > 2:  # le widget est parti pendant qu'il arrivait
                self.tomber()

    def dessous(self):
        """Premier appui sous ses pieds, widget compris ; le bas de l'ecran sinon."""
        zone = self.monde.zone(self.x, self.y)
        widgets = [a for a in self.monde.widgets() if a[1] - 45 <= self.x <= a[2] + 45]
        possibles = widgets + [a for a in self.monde.appuis(zone) if not a[0] and a[1] - 30 <= self.x <= a[2] + 30]
        self.niveau = 'widget' if widgets else 'fond'
        plus_bas = min((a for a in possibles if a[3] >= self.y - 12), key=lambda a: a[3], default=None)
        # lache sur la face d'un widget, sans elan : il grimpe sur le dessus, sauf si le widget d'en dessous est tout pres
        if abs(self.vx) < 250 and abs(self.vy) < 250 and not (plus_bas and plus_bas[3] - self.y < 40):
            for a in sorted(widgets, key=lambda a: self.y - a[3]):
                cadre = a[3] < self.y - 12 and self.monde.cadre(a[0])
                if cadre and self.y <= cadre[3]:
                    return a
        if plus_bas:
            return plus_bas
        return 0, zone[0] + 80, zone[2] - 80, zone[3]

    def sols(self):
        """Le bas du fond d'ecran la ou on le voit ; tout le bas si des fenetres le couvrent entierement."""
        zone = self.monde.zone(self.x, self.y) if self.dehors else self.monde.zone(*self.monde.maison()[:2])
        return [a for a in self.monde.appuis(zone) if not a[0]] or [(0, zone[0] + 80, zone[2] - 80, zone[3])]

    def libres(self, appui, marge=0):
        """Ce que les autres robots laissent libre sur cet appui ; `marge` : ce qu'il prend en plus de chaque cote."""
        hwnd, a, b, _ = appui
        ecart, parts = self.monde.ecart + marge * self.monde.ecart / 180, [(a, b)]
        for h, c, d in self.monde.voisins():
            if h == hwnd:
                parts = [p for s, e in parts for p in ((s, min(e, c - ecart)), (max(s, d + ecart), e)) if p[0] <= p[1]]
        return parts

    def reserver(self, appui, x, large=0):
        """Se reserve la place libre la plus proche de x, avec `large` pour s'y promener."""
        hwnd, a, b, _ = appui
        parts = self.libres(appui)
        if parts:
            s, e = min(parts, key=lambda p: max(p[0] - x, x - p[1], 0))
            x = max(s, min(e, x))
            self.domaine = hwnd, max(s, x - large / 2), min(e, x + large / 2)
        else:  # plus de place : le plus loin possible des autres
            pris = [(c, d) for h, c, d in self.monde.voisins() if h == hwnd]
            x = max((a + (b - a) * i / 24 for i in range(25)), key=lambda v: min(max(c - v, v - d) for c, d in pris))
            self.domaine = hwnd, x, x
        return x

    def _debut_place(self):
        """Il vient d'atterrir : il s'ecarte s'il est tombe sur un autre."""
        x = self.reserver(self.appui, self.x, 440)
        self.retenir()
        if abs(x - self.x) > 1:
            self.plan.appendleft(('vers', x))

    def _place(self, dt):
        return True

    def suivre(self):
        """La fenetre sous ses pieds a bouge : il la suit ; elle a disparu : il tombe."""
        cadre = self.monde.cadre(self.appui[0])
        if cadre == self.cadre:
            return
        if cadre and self.cadre:
            dx, dy = cadre[0] - self.cadre[0], cadre[1] - self.cadre[1]
            hwnd, a, b, y = self.appui
            x = max(cadre[0] + 40, min(cadre[2] - 40, self.x + dx))
            if abs(dx) + abs(dy) < 500 and self.monde.tient(cadre, x):
                self.x, self.y = x, y + dy
                if self.domaine:
                    self.domaine = hwnd, min(x, self.domaine[1] + dx), max(x, self.domaine[2] + dx)
                self.appui, self.cadre = (hwnd, max(a + dx, cadre[0] + 40), min(b + dx, cadre[2] - 40), y + dy), cadre
                self.suit = 1.0
                if self.travaille or self.fatigue or self.calme or self.parole:
                    return
                if self.pas and self.pas[:2] == ('joue', 'equilibre'):
                    self.temps = 0  # il se rattrape tant que le widget bouge
                else:
                    self.ordonner(('joue', 'equilibre', .9))
                return
        self.tomber()

    def tomber(self):
        self.vx, self.vy, self.domaine, self.perchoir = 0, 0, None, None
        self.ordonner(*self.arrivee())

    @staticmethod
    def arrivee():
        return ('chute',), ('equilibre',), ('place',), ('joue', 'atterrit', .5)

    def balancer(self, angle, dt):
        """Il se balance avec un peu de retard ; par pas de 2 degres, pour ne redessiner que ce qui se voit."""
        self.penche = self.penche + (max(-16, min(16, angle)) - self.penche) * min(1, 9 * dt)
        self.roulis = 0 if self.calme else round(self.penche / 2) * 2

    def retenir(self):
        """Le widget ou on l'a pose : il y revient apres un message."""
        self.perchoir = self.place_perchee()

    def place_perchee(self):
        return (self.appui[0], self.x - self.cadre[0]) if self.perche and self.cadre else None

    def revenir(self):
        """Le vol jusqu'au widget ou l'utilisateur l'avait pose, s'il est encore la."""
        if self.perchoir:
            hwnd, loin = self.perchoir
            cadre = self.monde.cadre(hwnd)
            for appui in self.monde.widgets() if cadre else ():
                if appui[0] == hwnd:
                    x = self.reserver(appui, max(appui[1], min(appui[2], cadre[0] + loin)), 440)
                    return ('sort',), ('vol', x, appui[3], appui, 'widget')
        return ()

    # --- envies
    def tirer(self, jeux):
        nom, court, long, _ = self.alea.choices(jeux, [j[3] for j in jeux])[0]
        return 'joue', nom, self.alea.uniform(court, long)

    def dispo(self):
        """Pose tranquillement sur le fond d'ecran : on peut venir le voir."""
        return (self.dehors and not (self.tenu or self.bord or self.travaille or self.fatigue or self.engin or self.ami or self.pose)
                and bool(self.appui) and not self.appui[0] and bool(self.pas) and self.pas[0] == 'joue')

    def improviser(self):
        """Dehors, sans rien de prevu : il s'occupe, puis souffle un moment."""
        if self.travaille:
            self.ordonner(*self.vers_bureau())
        elif self.perche and not self.fatigue:
            self.percher()
        elif self.fatigue or self.calme:
            self.ordonner(('joue', 'dort' if self.fatigue else 'assis', 60))
        elif self.pose > 0 and self.appui:
            _, a, b = self.domaine or self.appui[:3]
            x = max(a, min(b, self.x + self.alea.uniform(-220, 220)))
            self.ordonner(('joue', 'repos', self.alea.uniform(2, 5)), ('vers', x), self.tirer(CALMES + VIFS))
        elif not self.appui or self.deplace():
            self.sortir()
        else:
            choix = list(SORTIES)
            while choix:
                envie = self.alea.choices(choix, [c[1] for c in choix])[0]
                choix.remove(envie)
                if getattr(self, envie[0])():
                    break
            self.plan.append(self.tirer(CALMES))

    def percher(self):
        """Sur un widget, il y reste : le plus souvent assis au bord, les pieds dans le vide."""
        if self.calme:
            self.ordonner(('joue', 'perche', 60))
            return
        etapes = [self.tirer(PERCHES)]
        _, a, b = self.domaine or self.appui[:3]
        if self.anim == 'perche' and b - a > 60 and self.alea.random() < .5:
            etapes.insert(0, ('vers', self.alea.uniform(a, b)))
        elif etapes[0][1] != 'perche' and self.anim != 'perche':  # il commence toujours par s'asseoir
            etapes = [self.tirer(PERCHES[:1])]
        self.ordonner(*etapes)

    def deplace(self):
        """L'ecran ou son contour a change : il n'est plus la ou il devrait se tenir."""
        gauche, _, droite, sol = self.monde.zone(self.x, self.y)
        return abs(self.y - sol) > 2 or not gauche <= self.x <= droite

    def flaner(self):
        """Quelques pas dans son coin, ou un tour de planche, puis un jeu."""
        sol = self.appui
        if not self.domaine or self.domaine[2] - self.domaine[1] < 200:
            self.reserver(sol, self.x, 700)
        _, a, b = self.domaine
        etapes = []
        for _ in range(self.alea.randint(1, 2)):
            x = self.alea.uniform(a, b)
            etapes += [('vers', x, ROULE if abs(x - self.x) > 260 else FLANERIE), self.tirer(VIFS)]
        self.ordonner(*etapes)
        return True

    def seul_en_voyage(self):
        return not any(v.engin in VOYAGES for v in self.monde.autres())

    def sol_ici(self, marge=0):
        """(appui, gauche, droite) : la place libre autour de lui."""
        for sol in self.sols():
            for s, e in self.libres(sol, marge):
                if s - 1 <= self.x <= e + 1 and abs(sol[3] - self.y) < 2:
                    return sol, s, e
        return None

    def voler(self):
        """Un tour en montgolfiere, puis il se pose ailleurs."""
        k = self.monde.ecart / 180
        gauche, haut, droite, sol = self.monde.zone(self.x, self.y)
        haut, bas = haut + 400 * k + 16, sol - 230 * k
        if haut > bas or not self.seul_en_voyage() or not self.sol_ici(35):
            return False
        a, b = gauche + 60, droite - 60
        x = max((self.alea.uniform(a, b) for _ in range(3)), key=lambda v: min(abs(v - self.x), 1400))
        y = self.alea.uniform(haut, bas)
        self.ordonner(('embarque', 'ballon'), ('plane', self.x, y, 45, 'coucou'), ('quitte',), ('plane', (self.x + x) / 2, y, 32, 'repos'),
                      ('plane', x, y, 32, 'coucou'), ('viser',))
        return True

    def naviguer(self):
        """Une traversee en bateau dans la place libre, aller et retour."""
        ici = self.sol_ici(45)
        if not ici or not self.seul_en_voyage():
            return False
        sol, a, b = ici
        a, b = max(a, self.x - 600), min(b, self.x + 600)
        if b - a < 380:
            return False
        marge = 45 * self.monde.ecart / 180
        self.domaine = sol[0], a - marge, b + marge
        bouts = [a, b] if self.alea.random() < .5 else [b, a]
        self.ordonner(('embarque', 'bateau'), *(('plane', x, sol[3], 38, '') for x in (*bouts, (a + b) / 2)), ('debarque',), ('place',))
        return True

    def causer(self):
        return self.rejoindre('causer', self.monde.ecart * 1.02)

    def jouer(self):
        return self.seul_en_voyage() and self.rejoindre('jouer', self.monde.ecart * 1.85)

    def rejoindre(self, quoi, loin):
        """Il va trouver un ami libre, qui l'attend."""
        amis = [v for v in self.monde.autres() if v.dispo() and abs(v.y - self.y) < 2]
        self.alea.shuffle(amis)
        for ami in amis:
            avant, ami.domaine = ami.domaine, (0, ami.x, ami.x)
            for x in sorted((ami.x - loin, ami.x + loin), key=lambda v: abs(v - self.x)):
                pres = ami.x + math.copysign(self.monde.ecart, x - ami.x)
                for sol in self.sols():
                    for s, e in self.libres(sol):
                        if not (s - 1 <= min(x, pres) and max(x, pres) <= e + 1):
                            continue
                        a_pied = s - 1 <= self.x <= e + 1 and abs(x - self.x) < 900
                        va = ('vers', x, ROULE if abs(x - self.x) > 260 else FLANERIE) if a_pied else ('vol', x, sol[3], sol, 'fond')
                        self.ordonner(va, ('rencontre', quoi))
                        ami.ordonner(('joue', 'repos', 40))
                        self.ami, ami.ami = ami, self
                        self.domaine = (0, min(x, pres, self.x), max(x, pres, self.x)) if a_pied else (0, min(x, pres), max(x, pres))
                        return True
            ami.domaine = avant
        return False

    def fixer(self, ami):
        pres = ami.x + math.copysign(self.monde.ecart, self.x - ami.x)
        self.domaine = 0, min(self.x, pres), max(self.x, pres)

    def rentrer(self):
        """Il a fini de travailler ou de parler : il reprend sa vie sur le fond d'ecran."""
        self.parole, self.pose, self.travaille = '', 0, False
        if self.bord:
            self.bord, self.domaine = False, None
            self.sortir()
        elif self.dehors:
            self.ordonner(self.tirer(PERCHES[:1] if self.perche else CALMES))
        else:
            self.ordonner()

    def ranger(self):
        """L'utilisateur le renvoie dans le dock : il y reste jusqu'a ce qu'on l'appelle."""
        self.parole, self.pose, self.travaille, self.domaine, self.range = '', 0, False, None, True
        self.perchoir = None
        x, y, taille = self.monde.maison()
        self.ordonner(('vol', x, y, None, None, taille), ('rentre',))

    def envie(self, dt):
        """Au dock : le temps passe, puis il sort. Vrai s'il est sorti."""
        self.sortie -= dt
        return not (self.dehors or self.range or self.sortie > 0) and self.sortir()

    def sortir(self):
        """Il vole jusqu'a une place libre et visible du fond d'ecran."""
        x, y = (self.x, self.y) if self.dehors else self.monde.maison()[:2]
        self.range = False
        retour = self.revenir()
        if retour:
            self.ordonner(*retour, self.tirer(PERCHES[:1]))
            return True
        self.perchoir = None
        appuis = [(a[0], s, e, a[3]) for a in self.sols() for s, e in self.libres(a)]
        if appuis:
            appui = self.alea.choices(appuis, [min(900, a[2] - a[1]) / (300 + max(0, a[1] - x, x - a[2])) + .01 for a in appuis])[0]
        else:
            appui = max(self.sols(), key=lambda a: a[2] - a[1])
        ici = self.reserver(appui, self.alea.uniform(appui[1], appui[2]), 700)
        self.ordonner(('sort',), ('vol', ici, appui[3], appui, 'fond'), self.tirer(VIFS), self.tirer(CALMES))
        return True

    def vers_bureau(self):
        """Son coin de travail : le widget ou on l'a pose, sinon le bas de l'ecran, pres du dock, la ou on le voit."""
        if self.perche:
            return [('joue', 'travail', None)]
        retour = self.revenir()
        if retour:
            return [*retour, ('joue', 'travail', None)]
        x, y, _ = self.monde.maison()
        gauche, _, droite, _ = self.monde.zone(x, y)
        # a gauche du dock, chacun son coin
        la = max(gauche + 120, min(droite - 120, x - 340 - self.monde.ecart * self.monde.rang()))
        appui = min(self.sols(), key=lambda a: max(a[1] - la, la - a[2], 0))
        la = self.reserver(appui, la)
        return [('sort',), ('vol', la, appui[3], appui, 'fond'), ('joue', 'travail', None)]

    def travailler(self):
        self.parole, self.pose, self.travaille, self.bord, self.range = '', 0, True, False, False
        self.ordonner(*self.vers_bureau())

    def venir(self, sorte, rang=0):
        """Il previent l'utilisateur depuis le bord de l'ecran, sans jamais entrer dans son travail."""
        self.travaille, self.pose, self.domaine = False, 0, None
        fin = ('pencher', sorte, rang), ('joue', 'coucou' if sorte == 'done' else 'question', None)
        if self.dehors and not self.bord and not self.calme:  # il quitte d'abord le fond d'ecran
            x, y = self.monde.bord(rang)
            self.ordonner(('vol', x, y, None, 'fond', PASSAGE), *fin)
        else:
            self.ordonner(*fin)

    # --- dans la main de l'utilisateur
    def attraper(self, x, y):
        if not self.dehors:
            self._debut_sort()
        self.ordonner()
        self.taille, self.tenu, self.anim, self.allure = 1.0, True, 'attrape', 1.0
        self.appui, self.niveau, self.domaine, self.range = None, 'dessus', None, False
        self.vx = self.vy = self.roulis = self.penche = 0
        self.perchoir = None
        self.x, self.y = x, y

    def porter(self, x, y, dt):
        if dt > 0:
            k = min(1, dt * 12)
            self.vx += ((x - self.x) / dt - self.vx) * k
            self.vy += ((y - self.y) / dt - self.vy) * k
            self.balancer(self.vx * .02, dt)
        self.x, self.y = x, y

    def lacher(self, chez_lui):
        self.tenu, self.roulis = False, 0
        if chez_lui:
            self.ordonner(('rentre',))
            self.travaille, self.range = False, True
            return
        self.pose, self.travaille = 600.0, False
        self.vx, self.vy = max(-1100, min(1100, self.vx * .6)), max(-1300, min(900, self.vy * .7))
        self.ordonner(*self.arrivee())
