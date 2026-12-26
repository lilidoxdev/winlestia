"""Les compagnons IA de Winlestia : ce qu'ils surveillent, et leurs robots qui vivent sur le bureau.

Processus enfant du shell (voir compagnons_link.py). Il recoit une ligne JSON par ordre sur son entree et ecrit
l'etat de chaque compagnon sur sa sortie ; le shell dessine les personnages du dock. Entree fermee : il s'arrete.
"""
import argparse
import json
import os
import sys
import threading
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
# De petites fenetres d'images : le rendu sans carte graphique suffit et prend 120 Mo au lieu de 680.
os.environ['QT_QUICK_BACKEND'] = 'software'
os.environ.setdefault('OPENBLAS_NUM_THREADS', '1')

from PySide6.QtCore import Property, QFileSystemWatcher, QObject, QPoint, QPointF, QTimer, Qt, QUrl, Signal, Slot  # noqa: E402
from PySide6.QtGui import QBitmap, QCursor, QFontDatabase, QGuiApplication, QImage, QPainter, QRegion  # noqa: E402
from PySide6.QtQml import QQmlComponent, QQmlEngine  # noqa: E402

import couleurs  # noqa: E402
import win  # noqa: E402
from sources import APPS  # noqa: E402
from vie import Vie  # noqa: E402

PLANCHES = HERE / 'planches'
PERCHOIRS = couleurs.DATA / 'Caelestia' / 'compagnons-widgets.json'  # le widget ou chacun est pose
RUBIK = HERE.parent / 'assets' / 'fonts' / 'Rubik.ttf'
SOL = 26  # ses pieds, au-dessus du contour de Winlestia ou du bord de l'ecran
BORD, PART = 170, .07  # ce qui le garde loin des bords : au moins 170 points a sa taille, ou 7 % de la largeur
SAISIE = 8  # ce que la prise deborde de sa silhouette, de chaque cote
DIRE, DEMANDER = 12, 30  # secondes pendant lesquelles il reste au bord de l'ecran
PETIT = .45  # taille du robot quand il quitte le dock ou y rentre
TEXTES = ('J’ai une question à te poser', 'J’ai fini mon travail !', '%1 attend ta réponse', '%1 a terminé, viens voir',
          'Répondre', 'Aller voir', 'Plus tard')
# Ce que montre sa fenetre : largeur, hauteur, pieds (x, y), puis ou se tient le robot et sa taille.
CADRES = {'': (168, 204, 84, 180, 180, 1), 'parlote': (300, 242, 150, 218, 218, 1), 'ballon': (240, 400, 120, 390, 383, .75),
          'bateau': (260, 300, 130, 288, 273, .8), 'balle_d': (480, 204, 84, 180, 180, 1), 'balle_g': (480, 204, 396, 180, 180, 1)}


class Images:
    """Les silhouettes des robots : hors d'elles, les clics vont a ce qu'il y a derriere."""

    def __init__(self):
        self.masks, self.appuis = {}, {}
        self.sheets = json.loads((PLANCHES / 'planches.json').read_text())

    @staticmethod
    def region(image):
        """La silhouette, un peu elargie pour ne jamais rogner le bord."""
        r = QRegion(QBitmap.fromImage(image.createAlphaMask()))
        return r | r.translated(2, 0) | r.translated(-2, 0) | r.translated(0, 2) | r.translated(0, -2)

    @staticmethod
    def pleine(region):
        """La silhouette sans trous et plus large : la souris l'attrape sans viser."""
        lignes = {}
        for r in region:
            for y in range(r.top() // 6, r.bottom() // 6 + 1):
                a, b = lignes.get(y, (r.left(), r.right()))
                lignes[y] = min(a, r.left()), max(b, r.right())
        prise = QRegion()
        for y, (a, b) in lignes.items():
            prise |= QRegion(a - SAISIE, y * 6 - SAISIE, b - a + 1 + 2 * SAISIE, 6 + 2 * SAISIE)
        return prise

    def ombre(self, robot, anim):
        """Largeur de ce qui touche le sol : ses pieds, son lit, sa planche."""
        if (robot, anim) not in self.appuis:
            bas = QRegion(QBitmap.fromImage(self.union(robot, anim).createAlphaMask())) & QRegion(0, 160, 168, 24)
            self.appuis[robot, anim] = max(56, min(150, bas.boundingRect().width()))
        return self.appuis[robot, anim]

    def masque(self, robot, anim, engin, sens, echelle):
        """Ce que couvre sa fenetre : lui seul, ou avec son engin, sa bulle, sa balle."""
        if not engin:
            return self.robot_mask(robot, anim, echelle)
        anim = anim if engin in ('parlote', 'balle_d', 'balle_g') else ''
        cle = robot, anim, engin, sens, echelle
        if cle not in self.masks:
            w, h, px, _, py, _ = CADRES[engin]
            t = lambda *r: QRegion(*(round(v * echelle) for v in r))  # noqa: E731
            if anim:
                region = self.robot_mask(robot, anim, echelle).translated(round((px - 84) * echelle), round((py - 180) * echelle))
                region |= t(0, 0, w, 62) if engin == 'parlote' else t(0, 110, w, 94)
            else:
                image = QImage(w, h, QImage.Format.Format_ARGB32_Premultiplied)
                image.fill(0)
                p = QPainter(image)
                p.setRenderHint(QPainter.RenderHint.SmoothPixmapTransform)
                for couche in ('fond', 'devant'):
                    p.drawImage(image.rect(), QImage(str(PLANCHES / robot / f'{engin}_{couche}.webp')))
                p.end()
                image = image.mirrored(True, False) if sens < 0 else image
                region = self.pleine(self.region(image.scaled(round(w * echelle), round(h * echelle))) | t(px - 62, py - 140, 124, 130))
                if engin == 'bateau':
                    region |= t(0, h - 50, w, 50)
            self.masks[cle] = region
        return self.masks[cle]

    def robot_mask(self, robot, anim, echelle):
        """Tout ce que couvre l'animation, toutes images confondues."""
        if (robot, anim, echelle) not in self.masks:
            corps = self.region(self.union(robot, anim).scaled(round(168 * echelle), round(204 * echelle)))
            w = self.ombre(robot, anim) + 36
            sol = QRegion(*(round(v * echelle) for v in (84 - w / 2, 164, w, 30)), QRegion.RegionType.Ellipse)
            self.masks[robot, anim, echelle] = corps | self.pleine(corps) | sol
        return self.masks[robot, anim, echelle]

    def union(self, robot, anim):
        sheet, info = QImage(str(PLANCHES / robot / (anim + '.webp'))), self.sheets[anim]
        union = QImage(168, 204, QImage.Format.Format_ARGB32_Premultiplied)
        union.fill(0)
        p = QPainter(union)
        for i in range(info['n']):
            p.drawImage(0, 0, sheet, i % info['cols'] * 168, i // info['cols'] * 204, 168, 204)
        p.end()
        return union


class Monde:
    """Ce que le robot voit du bureau, en points d'ecran."""

    def __init__(self, bot):
        self.bot = bot

    @property
    def k(self):
        return QGuiApplication.primaryScreen().devicePixelRatio()

    def maison(self):
        """Le dock : d'ou il part et ou il rentre."""
        x, y = self.bot.troupe.places.get(self.bot.app.key) or (None, None)
        if x is None:
            g = QGuiApplication.primaryScreen().geometry()
            x, y = g.center().x(), g.y() + g.height()
        return x, y, PETIT

    def rang(self):
        return list(self.bot.troupe.bots).index(self.bot.app.key) if self.bot.app.key in self.bot.troupe.bots else 0

    def ecran(self, x, y):
        """L'ecran sous ce point, et l'epaisseur du contour de Winlestia qui l'entoure."""
        screen = QGuiApplication.screenAt(QPoint(int(x), int(y))) or QGuiApplication.primaryScreen()
        troupe = self.bot.troupe
        return screen.geometry(), 0 if screen.name() in troupe.pleins else troupe.contour

    def zone(self, x, y):
        """La ou ses pieds ont le droit d'aller : jamais assez pres d'un bord pour etre coupe."""
        g, contour = self.ecran(x, y)
        e = self.bot.troupe.echelle
        cote = contour + min(max(BORD * e, PART * g.width()), .25 * g.width())
        return g.x() + cote, g.y() + contour + 30 * e, g.x() + g.width() - cote, g.y() + g.height() - contour - SOL * e

    def bord(self, rang):
        """Le bord d'ou il surgit, au ras du contour ; plusieurs robots s'etagent."""
        x, y, _ = self.maison()
        g, contour = self.ecran(x, y - 1)
        pas = 200 * self.bot.troupe.echelle
        places = max(1, int(g.height() * .8 / pas))
        return g.x() + contour, g.y() + g.height() * .66 - (rang % places) * pas

    def appuis(self, zone):
        """Le bas du fond d'ecran, la ou aucune fenetre ne le couvre."""
        k = self.k
        corps = k * self.bot.troupe.echelle
        return [(h, a / k, b / k, y / k)
                for h, a, b, y in win.ledges(tuple(v * k for v in zone), 170 * corps, 40 * corps, 84 * corps) if not h]

    def widgets(self):
        """Les widgets sur lesquels il tient debout, jusqu'aux bords de l'ecran : [(hwnd, gauche, droite, y)]."""
        k, vie = self.k, self.bot.vie
        g, contour = self.ecran(vie.x, vie.y)
        corps, cote = k * self.bot.troupe.echelle, contour + 50 * self.bot.troupe.echelle
        boites = win.obstacles()
        cartes = {h for h, _ in boites if win.widget(h)}
        zone = tuple(v * k for v in (g.x() + cote, g.y() + contour, g.x() + g.width() - cote, g.y() + g.height() - contour))
        return [(h, a / k, b / k, y / k) for h, a, b, y in win.shelves(boites, cartes, zone, 150 * corps, 20 * corps)]

    def libre(self):
        """Voit-on le bas du fond d'ecran quelque part ?"""
        return bool(self.appuis(self.zone(self.bot.vie.x, self.bot.vie.y)))

    def tient(self, cadre, x):
        """Le widget est-il encore a un endroit ou le robot se voit en entier ?"""
        g, contour = self.ecran(x, cadre[1])
        e = self.bot.troupe.echelle
        return cadre[1] - 150 * e >= g.y() and g.x() + contour + 50 * e <= x <= g.x() + g.width() - contour - 50 * e

    def cadre(self, hwnd):
        box = win.frame(hwnd)
        return box and tuple(v / self.k for v in box)

    @property
    def ecart(self):
        """Distance entre deux robots cote a cote sans qu'ils se touchent."""
        return 180 * self.bot.troupe.echelle

    def voisins(self):
        """Les places deja prises par les autres : [(hwnd, gauche, droite)]."""
        return [b.vie.domaine for b in self.bot.troupe.bots.values() if b is not self.bot and b.vie.domaine]

    def autres(self):
        return [b.vie for b in self.bot.troupe.bots.values() if b is not self.bot]

    @property
    def scenes(self):
        return self.bot.troupe.durees


class Bot(QObject):
    changed = Signal()
    moved = Signal()
    posed = Signal()

    def __init__(self, app, troupe):
        super().__init__(troupe)
        self.app, self.troupe, self.source = app, troupe, app.source()
        self._status, self._pending, self.shown_at, self.level = 'maison', '', 0, None
        self._open, self.robot_id, self.survole = False, 0, False
        self.rank = None  # sa place quand plusieurs viennent parler ensemble
        self.shape, self.aspect, self.place, self.prise = '', None, None, (0, 0)
        self.couvert, self.couvert_depuis = False, 0  # des fenetres le cachent entierement
        self.last = self.held_at = time.monotonic()
        self.windows = None  # sans fenetres : les robots sont coupes, seuls son etat et ses quotas sont lus
        self.vie = Vie(Monde(self))
        self.source.poll()
        if self.source.working:
            self._status = 'travail'
        self.timer = QTimer(self, timeout=self.tick)
        self.life = QTimer(self, timeout=self.live)
        self.life.setTimerType(Qt.TimerType.PreciseTimer)
        self.pace()

    def attach(self, windows):
        """Les fenetres QML existent : le robot peut vivre."""
        self.windows = windows
        # PySide ne sait pas convertir une fenetre lue dans une propriete QML : on la retrouve par son nom
        found = {w.objectName(): w for w in QGuiApplication.topLevelWindows()}
        self.marcheur, self.guetteur = (found[f'{n}-{self.app.key}'] for n in ('marcheur', 'guetteur'))
        self.life.start(1000)
        if self._status == 'travail':
            QTimer.singleShot(2500, lambda: self._status == 'travail' and not self.vie.dehors and self.go(self.vie.travailler))

    def detach(self):
        """Robot coupe : ni fenetre, ni guetteur, ni animation. Il repartira du dock."""
        if not self.windows:
            return
        self.life.stop()
        for window in (self.guetteur, self.marcheur):
            window.setObjectName('')
            window.hide()
        self.windows.deleteLater()
        self.windows = self.guetteur = self.marcheur = None
        self.vie = Vie(Monde(self))
        self.shape, self.aspect, self.place, self.level, self.robot_id = '', None, None, None, 0
        self.rank, self.survole, self.couvert = None, False, False

    def stop(self):
        self.timer.stop()
        self.detach()
        self.deleteLater()

    # --- identite et etat, pour QML
    kind = Property(str, lambda self: self.app.key, constant=True)
    nom = Property(str, lambda self: self.app.name, constant=True)
    robot = Property(str, lambda self: self.app.robot, constant=True)
    animations = Property(bool, lambda self: self.troupe.anime, notify=changed)

    def state(self):
        """Ce que le dock affiche de lui."""
        def gauge(index):
            value = self.source.remaining(index)
            return value and {'left': value[0], 'reset': value[1]}
        return {'key': self.app.key, 'name': self.app.name, 'robot': self.app.robot, 'status': self._status,
                'out': self.vie.dehors, 'open': self._open, 'activity': self.source.activity, 'quotas': self.source.quotas,
                'empty': self.empty(), 'five': gauge(1), 'week': gauge(2), 'stamp': self.source.stamp, 'usage': self.source.usage}

    def empty(self):
        return any((self.source.remaining(i) or (1, 0))[0] <= 0 for i in (1, 2))

    # --- le robot sur le bureau
    # `moved` part a chaque pas ; `posed` seulement quand son allure change
    dehors = Property(bool, lambda self: self.vie.dehors, notify=posed)
    cache = Property(bool, lambda self: self.troupe.busy, notify=posed)
    vivant = Property(bool, lambda self: self.troupe.anime and not self.fige(), notify=posed)
    rx = Property(float, lambda self: self.vie.x, notify=moved)
    ry = Property(float, lambda self: self.vie.y, notify=moved)
    balle = Property(QPointF, lambda self: QPointF(*self.vie.balle), notify=moved)
    taille = Property(float, lambda self: self.vie.taille, notify=moved)
    anim = Property(str, lambda self: self.vie.anim, notify=posed)
    allure = Property(float, lambda self: self.vie.allure, notify=posed)
    bord = Property(bool, lambda self: self.vie.bord, notify=posed)
    engin = Property(str, lambda self: self.vie.engin, notify=posed)
    plie = Property(bool, lambda self: self.vie.plie, notify=posed)
    sens = Property(int, lambda self: self.vie.sens, notify=posed)
    cadre = Property('QVariantList', lambda self: list(CADRES[self.vie.engin]), notify=posed)
    mots = Property(str, lambda self: self.troupe.replique(self.vie.mots), notify=posed)
    teintes = Property('QVariantList', lambda self: list(couleurs.BULLES[self.app.key]), constant=True)
    parole = Property(str, lambda self: self.vie.parole, notify=posed)
    ombre = Property(int, lambda self: self.troupe.images.ombre(self.app.key, self.vie.anim), notify=posed)
    auSol = Property(bool, lambda self: self.vie.appui is not None and not self.vie.tenu and self.vie.engin not in ('ballon', 'bateau'),
        notify=posed)
    perche = Property(bool, lambda self: self.vie.perche, notify=posed)
    roulis = Property(float, lambda self: self.vie.roulis, notify=moved)

    def fige(self):
        """Personne ne peut le voir : il ne bouge plus et ne coute rien."""
        return not self.vie.presse and (self.couvert or self.troupe.resting())

    def live(self):
        if self.vie.tenu:
            self.porter()
            return
        now = time.monotonic()
        # au ralenti, un passage ne compte pas pour un grand bond quand le mouvement commence
        dt, self.last = min(now - self.last, 1.2), now
        vie = self.vie
        vie.calme, vie.fatigue = not self.troupe.anime, self.empty()
        before = vie.dehors
        fige = self.fige()
        if fige and vie.dehors:
            if self.couvert and now - self.couvert_depuis > 12 and not self.troupe.resting():
                self.couvert_depuis = now
                # sur un widget, il attend la ou on l'a pose ; le fond d'ecran se voit ailleurs : il s'y montre
                if not vie.perche and vie.monde.libre():
                    self.couvert = False
                    vie.travailler() if vie.travaille else vie.sortir()
        elif vie.dehors:
            vie.avance(min(dt, .1) if vie.bouge else dt)
        elif self._status == 'maison' and not self.troupe.resting():
            vie.envie(dt)
        if not vie.dehors and vie.plan:
            vie.avance(0)
        if (vie.dehors or before) and not (fige and self.couvert):
            self.show_robot()
        if before != vie.dehors:
            self.changed.emit()
        wanted = 1000 if self.fige() else vie.delai()
        if self.life.interval() != wanted:
            self.life.start(wanted)

    def couvrir(self, boites):
        """Une fois par seconde : des fenetres le cachent-elles entierement ?"""
        vie, k, e = self.vie, self.vie.monde.k, self.troupe.echelle
        couvert = False
        if vie.dehors and not vie.bord and vie.niveau in ('fond', 'widget'):
            w, h, px, py, *_ = CADRES[vie.engin]
            reste = QRegion(*(round(v * k) for v in (vie.x - px * e, vie.y - py * e, w * e, h * e)))
            for b in boites:
                reste -= QRegion(b[0], b[1], b[2] - b[0], b[3] - b[1])
            couvert = reste.isEmpty()
        if couvert != self.couvert:
            self.couvert, self.couvert_depuis = couvert, time.monotonic()
            self.posed.emit()
            if not couvert:
                self.last = time.monotonic()
                self.life.start(self.vie.delai())

    def show_robot(self):
        vie = self.vie
        if vie.dehors and not vie.bord:  # d'un seul geste : largeur et hauteur separees le feraient trembler
            w, h, px, py, *_ = CADRES[vie.engin]
            e = self.troupe.echelle
            place = round(vie.x - px * e), round(vie.y - py * e), round(w * e), round(h * e)
            if place != self.place:
                self.place = place
                self.marcheur.setGeometry(*place)
        aspect = (vie.dehors, vie.bord, vie.anim, vie.allure, vie.engin, vie.plie, vie.sens, vie.mots, vie.parole,
            vie.appui is None, vie.perche, vie.tenu, self.fige(), self.troupe.busy)
        if aspect != self.aspect:
            self.aspect = aspect
            self.posed.emit()
        self.moved.emit()
        if not self.vie.dehors or self.vie.bord:
            self.level = None
            return
        if not self.robot_id:
            self.robot_id = int(self.marcheur.winId())
        shape = self.vie.anim if self.vie.taille >= 1 and not self.vie.roulis else ''  # il se balance : pas de silhouette fixe
        shape = shape and (shape, self.vie.engin, self.vie.sens if self.vie.engin == 'bateau' else 1, self.troupe.echelle)
        if shape != self.shape:  # hors de sa silhouette, les clics vont a ce qu'il y a derriere
            self.shape = shape
            self.marcheur.setMask(self.troupe.images.masque(self.app.key, *shape) if shape else QRegion())
        now = time.monotonic()
        wanted = self.vie.niveau or 'fond'
        if self.level is None or self.level[0] != wanted or (wanted != 'dessus' and now - self.level[1] > 1):
            self.level = wanted, now
            win.level(self.robot_id, win.top_widget() or 'fond' if wanted == 'widget' else wanted)

    def go(self, order, *args):
        """Donne un ordre au robot et le fait bouger tout de suite."""
        if not self.windows:
            self.changed.emit()
            return
        order(*args)
        self.last = time.monotonic()
        self.life.start(16)
        self.show_robot()
        self.changed.emit()

    # --- ce que fait l'application
    def pace(self):
        """Lecture espacee au repos, plus vive seulement quand il se passe quelque chose."""
        wanted = 1000 if self.vie.parole or self._pending else 1500 if self._status == 'travail' else 4000
        if self.timer.interval() != wanted or not self.timer.isActive():
            self.timer.start(wanted)

    def seen(self):
        return win.foreground(self.app.marks)

    def tick(self):
        for event in self.source.poll():
            self.handle(event)
        if self._pending and not self.troupe.busy:
            kind, self._pending = self._pending, ''
            self.announce(kind)
        if self.vie.parole or self._status in ('fini', 'question'):
            if self.survole or win.away() > 20:  # il attend qu'on soit la pour le voir
                self.shown_at = time.time()
            if self.seen():
                self.leave(seen=True)
            elif self.vie.bord and time.time() - self.shown_at > (DIRE if self.vie.parole == 'done' else DEMANDER):
                self.leave(seen=False)
        self._open = win.app_window(self.app.marks) is not None
        self.changed.emit()
        self.pace()

    def handle(self, event):
        if event == 'start' or (event == 'answer' and self.source.working):
            self._pending = ''
            was, self._status = self._status, 'travail'
            if was != 'travail':
                self.go(self.vie.travailler)
        elif event in ('done', 'ask'):
            if event == 'done' and self.source.asking:
                return  # une autre conversation attend encore une reponse
            self.announce(event)
        else:
            self._pending = ''
            self.leave(seen=True)
        self.changed.emit()

    def announce(self, kind):
        if self.seen():  # l'utilisateur regarde deja l'application
            self.leave(seen=True)
        elif self.troupe.busy:
            self._pending = kind
        else:
            self.shown_at = time.time()
            self._status = 'fini' if kind == 'done' else 'question'
            taken = {b.rank for b in self.troupe.bots.values() if b is not self}
            self.rank = next(i for i in range(9) if i not in taken)
            self.go(self.vie.venir, kind, self.rank)
        self.changed.emit()
        self.pace()

    def leave(self, seen):
        self.rank, self.survole = None, False
        if seen:
            self._status = 'travail' if self.source.working else 'maison'
        if self._status == 'travail':
            if not self.vie.travaille:
                self.go(self.vie.travailler)
        elif self.vie.dehors and not self.vie.tenu:
            self.go(self.vie.rentrer)
        self.pace()

    # --- gestes
    @Slot()
    def ouvrir(self):
        win.open_app(self.app.marks, self.app.appid)
        if self.vie.parole:
            self.leave(seen=True)

    @Slot()
    def plusTard(self):
        self.leave(seen=False)

    @Slot()
    def saluer(self):
        """Un simple clic sur le robot."""
        if self.vie.parole:
            self.ouvrir()
        elif self.vie.dehors and not (self.vie.bouge or self.vie.travaille or self.vie.engin or self.vie.ami):
            reste = [self.vie.pas] if self.vie.pas else []
            self.go(self.vie.ordonner, ('joue', 'fini', 1.5), ('joue', 'coucou', 2.5), *reste, *self.vie.plan)

    @Slot(bool)
    def survoler(self, dessus):
        """La souris est sur lui ou sur sa bulle : il ne s'en va pas."""
        self.survole = dessus

    @Slot(list)
    def delimiter(self, cadres):
        """Penche au bord, seuls le robot et sa bulle prennent les clics."""
        region = QRegion()
        for x, y, w, h in cadres:
            region |= QRegion(int(x), int(y), int(w) + 1, int(h) + 1)
        self.guetteur.setMask(region)

    def main(self):
        """Ou sont ses pieds : il reste sous la souris a l'endroit exact ou on l'a pris."""
        p = QCursor.pos()
        return p.x() + self.prise[0], p.y() + self.prise[1]

    @Slot()
    def patienter(self):
        """La souris est sur lui : il s'arrete, sinon il file au moment de le prendre."""
        p = QCursor.pos()
        self.prise = self.vie.x - p.x(), self.vie.y - p.y()
        self.life.stop()

    @Slot()
    def reprendre(self):
        if self.vie.tenu:
            return
        self.last = time.monotonic()
        self.life.start(self.vie.delai())

    @Slot()
    def attraper(self):
        self.held_at = time.monotonic()
        self.go(self.vie.attraper, *self.main())
        self.life.start(8)  # il suit la souris d'aussi pres que l'ecran le permet, seulement tant qu'on le tient

    def porter(self):
        now = time.monotonic()
        self.vie.porter(*self.main(), now - self.held_at)
        self.held_at = now
        self.show_robot()

    @Slot()
    def lacher(self):
        if not self.vie.tenu:
            return
        self.porter()
        x, y, _ = self.vie.monde.maison()
        self.go(self.vie.lacher, abs(self.vie.x - x) < 70 and abs(self.vie.y - y) < 60)

    def promener(self):
        """Sortir ou rentrer, a la demande du menu du dock."""
        if self.windows:
            self.go(self.vie.ranger if self.vie.dehors else self.vie.sortir)


class Troupe(QObject):
    """Les compagnons choisis, la palette et les ordres du shell."""
    themeChanged = Signal()
    langueChanged = Signal()
    cadreChanged = Signal()
    recu = Signal(dict)

    def __init__(self, engine, images, langue='fr', ecrire=None):
        super().__init__()
        self.engine, self.images, self.ecrire = engine, images, ecrire or (lambda data: None)
        self.bots, self.busy, self._rest, self.places = {}, False, (0, False), {}
        self.robots = True
        self._colors, self._textes, self._dit, self.anime = {}, {}, None, win.animations()
        self.dialogues = json.loads((HERE / 'dialogues.json').read_text(encoding='utf-8'))
        self.scenes, self.durees = [], []
        self.contour, self.pleins, self._echelle = 0, (), 1.0
        self.depart, self.revenus, self.perchoirs_vus = time.monotonic(), set(), None
        try:
            self.perchoirs = {k: v for k, v in json.loads(PERCHOIRS.read_text(encoding='utf-8')).items() if len(v) == 3}
        except (OSError, ValueError, AttributeError, TypeError):
            self.perchoirs = {}
        self.files = QFileSystemWatcher(self)
        self.files.fileChanged.connect(lambda _: QTimer.singleShot(300, self.apply_theme))
        self.apply_theme()
        self.parler(langue)
        self.component = QQmlComponent(engine, QUrl.fromLocalFile(str(HERE / 'Robot.qml')))
        self.guard = QTimer(self, interval=1000, timeout=self.look)
        self.report = QTimer(self, interval=60, singleShot=True, timeout=self.dire)
        self.recu.connect(self.obeir)

    # --- dialogue avec le shell
    def dire(self):
        """L'etat complet, seulement quand il change."""
        state = [bot.state() for bot in self.bots.values()]
        if state != self._dit:
            self._dit = state
            self.ecrire({'bots': state})

    def obeir(self, order):
        name, bot = order.get('ordre'), self.bots.get(order.get('key'))
        if name == 'actifs':
            self.choisir(order.get('keys') or [])
        elif name == 'robots':
            self.animer(order.get('on') is not False)
        elif name == 'places':
            self.places = {k: tuple(v) for k, v in (order.get('places') or {}).items()}
        elif name == 'cadre':
            self.contour, self.pleins = order.get('epaisseur') or 0, tuple(order.get('pleins') or ())
            self._echelle = max(.6, min(2.0, order.get('echelle') or 1.0))
            self.cadreChanged.emit()
        elif name == 'langue':
            self.parler(order.get('langue') or 'fr')
        elif name == 'arret':
            QGuiApplication.quit()
        elif bot and name == 'ouvrir':
            bot.ouvrir()
        elif bot and name == 'promener':
            bot.promener()
        elif bot and name == 'essai':  # controle manuel : start, done ou ask
            bot.handle(order.get('event'))

    def parler(self, langue):
        try:
            table = json.loads((HERE.parent / 'i18n' / (langue + '.json')).read_text(encoding='utf-8'))
        except (OSError, ValueError):
            table = {}
        self.scenes = self.dialogues.get(langue) or self.dialogues['en']
        self.durees = [[1.5 + .055 * len(ligne) for ligne in scene] for scene in self.scenes]
        self._textes = {text: table.get(text) or text for text in TEXTES}
        self.langueChanged.emit()

    def replique(self, mots):
        return self.scenes[mots[0]][mots[1]] if mots else ''

    # --- palette
    def watch_files(self):
        paths = [str(couleurs.DATA / n) for n in couleurs.FILES if (couleurs.DATA / n).exists()]
        missing = [p for p in paths if p not in self.files.files()]
        if missing:
            self.files.addPaths(missing)

    def apply_theme(self):
        self.watch_files()  # un remplacement atomique fait perdre la surveillance
        colors = couleurs.theme(couleurs.read_palette())
        if colors != self._colors:
            self._colors = colors
            self.themeChanged.emit()

    colors = Property('QVariantMap', lambda self: self._colors, notify=themeChanged)
    textes = Property('QVariantMap', lambda self: self._textes, notify=langueChanged)
    echelle = Property(float, lambda self: self._echelle, notify=cadreChanged)
    planches = Property('QVariantMap', lambda self: self.images.sheets, constant=True)
    dossier = Property(str, lambda self: QUrl.fromLocalFile(str(PLANCHES)).toString(), constant=True)

    # --- moment
    def look(self):
        busy = win.busy()
        if busy != self.busy:
            self.busy = busy
            for bot in self.bots.values():
                bot.posed.emit()
        self.anime = win.animations()
        if not busy and any(b.vie.dehors for b in self.bots.values()):
            boites = [b for h, b in win.obstacles() if win.pid_of(h) != win.SHELL]
            for bot in self.bots.values():
                bot.couvrir(boites)
        if not busy:
            self.memoire()

    def memoire(self):
        """Le widget de chaque robot, garde d'une session a l'autre ; a la relance, il y retourne."""
        attente = time.monotonic() - self.depart < 90  # les widgets peuvent s'ouvrir apres les robots
        for key, bot in self.bots.items():
            vie, ou = bot.vie, self.perchoirs.get(key)
            if ou and attente and key not in self.revenus:
                if vie.tenu or vie.perche or vie.perchoir or vie.range:
                    self.revenus.add(key)
                    continue
                trouve = next((h for h, b in win.obstacles() if win.widget(h) and max(abs(b[0] - ou[0]), abs(b[1] - ou[1])) < 6), None)
                if trouve and not vie.parole:
                    self.revenus.add(key)
                    vie.perchoir = trouve, ou[2]
                    bot.go(vie.travailler if vie.travaille else vie.sortir)
        if attente:
            return
        etat = {}
        for key, bot in self.bots.items():
            ou = bot.vie.place_perchee() or bot.vie.perchoir
            box = ou and win.frame(ou[0])
            if box:
                etat[key] = [box[0], box[1], round(ou[1])]
        # deux passages identiques : pendant l'arret du shell, les widgets s'effacent avant les robots
        if etat != self.perchoirs and etat == self.perchoirs_vus:
            self.perchoirs = etat
            try:
                PERCHOIRS.write_text(json.dumps(etat), encoding='utf-8')
            except OSError:
                pass
        self.perchoirs_vus = etat

    def resting(self):
        """Personne devant l'ecran, ou plein ecran : les robots n'inventent rien."""
        now = time.monotonic()
        if now - self._rest[0] > 1:
            self._rest = now, self.busy or win.away() > 300
        return self._rest[1]

    # --- compagnons
    def choisir(self, keys):
        for app in APPS:
            if app.key in keys and app.installed and app.key not in self.bots:
                self.add(app)
            elif app.key not in keys and app.key in self.bots:
                self.bots.pop(app.key).stop()
        self.veiller()
        self.report.start()

    def animer(self, on):
        """Coupe ou rend les robots du bureau ; la lecture des etats continue dans les deux cas."""
        if on == self.robots:
            return
        self.robots = on
        if on:  # comme au lancement : chacun retourne sur son widget
            self.depart, self.revenus = time.monotonic(), set()
        for bot in self.bots.values():
            self.habiller(bot) if on else bot.detach()
        self.veiller()
        self.report.start()

    def veiller(self):
        """La surveillance du bureau ne sert qu'aux robots."""
        if self.bots and self.robots:
            self.guard.start()
        else:
            self.guard.stop()
            self.busy, self.perchoirs_vus = False, None

    def add(self, app):
        bot = self.bots[app.key] = Bot(app, self)
        if self.robots:
            self.habiller(bot)
        bot.changed.connect(self.report.start)
        # sans cela, l'etat initial attendrait le premier passage
        bot.tick()

    def habiller(self, bot):
        windows = self.component.createWithInitialProperties({'bot': bot}, self.engine.rootContext())
        if windows is None:
            sys.exit(self.component.errorString())
        windows.setParent(self)
        QQmlEngine.setObjectOwnership(windows, QQmlEngine.ObjectOwnership.CppOwnership)
        bot.attach(windows)


def build(langue='fr', ecrire=None):
    app = QGuiApplication.instance() or QGuiApplication(sys.argv[:1])
    app.setQuitOnLastWindowClosed(False)
    app.setApplicationName('Compagnons')
    if RUBIK.exists():
        QFontDatabase.addApplicationFont(str(RUBIK))
    engine = QQmlEngine()
    troupe = Troupe(engine, Images(), langue, ecrire)
    engine.rootContext().setContextProperty('Troupe', troupe)
    return app, troupe, engine


def ecrire(data):
    try:
        os.write(1, (json.dumps(data) + '\n').encode())
    except OSError:
        QGuiApplication.quit()


def ecouter(troupe):
    """Fil de lecture : les ordres du shell, une ligne chacun ; la fin de l'entree est la fin du shell."""
    try:
        with open(0, encoding='utf-8', closefd=False) as entree:
            for line in entree:
                try:
                    order = json.loads(line)
                except ValueError:
                    continue
                if isinstance(order, dict):
                    troupe.recu.emit(order)
    except OSError:
        pass
    troupe.recu.emit({'ordre': 'arret'})


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--langue', default='fr')
    parser.add_argument('--shell', type=int, default=0)
    args = parser.parse_args()
    win.SHELL = args.shell
    app, troupe, engine = build(args.langue, ecrire)
    ecrire({'installed': [{'key': a.key, 'name': a.name, 'robot': a.robot} for a in APPS if a.installed]})
    threading.Thread(target=ecouter, args=(troupe,), daemon=True).start()
    code = app.exec()
    os._exit(code)  # rien a sauver : evite l'ordre de destruction Python/QML


if __name__ == '__main__':
    main()
