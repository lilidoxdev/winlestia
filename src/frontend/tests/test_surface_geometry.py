# Python 3.12 / test_surface_geometry.py / Vérifications de silhouette indépendantes de la composition Windows.
import sys, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from PySide6.QtCore import QPointF
from surface_geometry import static_dock_path, frame_path, dock_path, shell_path, path_commands, rail_path, pill_path, RAIL_RADIUS


class SurfaceGeometryTests(unittest.TestCase):
    def test_attached_pill_merges_into_band_on_every_edge_and_corner(self):
        # Fenêtre w x h ; la bande est un côté de 20 px. Le bloc contient son rectangle (sauf coins arrondis), déborde de 2 px
        # dans sa bande, la raccorde de part et d'autre (raccord concave) et, en coin, longe aussi la bande perpendiculaire.
        w, h, t = 60, 120, 20
        cases = [
            ('top', '', (30, -1.5), (-8, 3), (w + 8, 3)),
            ('bottom', '', (30, h + 1.5), (-8, h - 3), (w + 8, h - 3)),
            ('left', '', (-1.5, 60), (3, -8), (3, h + 8)),
            ('right', '', (w + 1.5, 60), (w - 3, -8), (w - 3, h + 8)),
        ]
        for edge, _, band_point, start_fillet, end_fillet in cases:
            path = pill_path(w, h, edge)
            self.assertTrue(path.contains(QPointF(w / 2, h / 2)), edge)
            self.assertTrue(path.contains(QPointF(*band_point)), edge)
            self.assertTrue(path.contains(QPointF(*start_fillet)), edge)
            self.assertTrue(path.contains(QPointF(*end_fillet)), edge)
            far = {'top': (30, h + 8), 'bottom': (30, -8), 'left': (w + 8, 60), 'right': (-8, 60)}[edge]
            self.assertFalse(path.contains(QPointF(*far)), edge)
        # Coins : le côté perpendiculaire est plat (déborde de 2 px dans la bande) avec un raccord le long d'elle.
        corners = {
            'top:e': ((w + 1.5, 5), (w - 3, h + 8), (-8, 3)),
            'top:s': ((-1.5, 5), (3, h + 8), (w + 8, 3)),
            'bottom:e': ((w + 1.5, h - 5), (w - 3, -8), (-8, h - 3)),
            'bottom:s': ((-1.5, h - 5), (3, -8), (w + 8, h - 3)),
            'left:s': ((5, -1.5), (w + 8, 3), (3, h + 8)),
            'left:e': ((5, h + 1.5), (w + 8, h - 3), (3, -8)),
            'right:s': ((w - 5, -1.5), (-8, 3), (w - 3, h + 8)),
            'right:e': ((w - 5, h + 1.5), (-8, h - 3), (w - 3, -8)),
        }
        for spec, (flat, wrap, open_side) in corners.items():
            path = pill_path(w, h, spec)
            self.assertTrue(path.contains(QPointF(*flat)), spec)
            self.assertTrue(path.contains(QPointF(*open_side)), spec)
            self.assertTrue(path.contains(QPointF(*wrap)), spec)
            self.assertTrue(path.contains(QPointF(w / 2, h / 2)), spec)

    def test_attached_pill_full_shell_has_no_seam_and_floating_is_rounded(self):
        path = shell_path(400, 300, 20, pill=(340, 20, 60, 120, 'top:e'))
        for point in ((370, 19.5), (370, 21), (399, 140), (399.5, 150)):
            self.assertTrue(path.contains(QPointF(*point)))
        floating = pill_path(60, 120, False)
        self.assertTrue(floating.contains(QPointF(30, 60)))
        self.assertFalse(floating.contains(QPointF(1, 1)))

    def test_top_and_bottom_connections_have_no_gap(self):
        path = shell_path(1000, 700, 20, (200, 20, 600, 280, True), (200, 612, 600, 68, True))
        for point in ((500, 19.9), (500, 20.1), (500, 679.9), (500, 680.1)):
            self.assertTrue(path.contains(QPointF(*point)))

    def test_union_never_fills_unused_desktop(self):
        path = shell_path(1000, 700, 20, (200, 20, 600, 280, True), (200, 612, 600, 68, True))
        for point in ((100, 350), (500, 400), (900, 350)):
            self.assertFalse(path.contains(QPointF(*point)))

    def test_disabled_frame_keeps_only_open_panels(self):
        path = shell_path(1000, 700, 0, (200, 0, 600, 280, False), None)
        self.assertFalse(path.contains(QPointF(1, 350)))
        self.assertTrue(path.contains(QPointF(500, 100)))

    def test_curves_survive_native_serialization(self):
        commands = path_commands(shell_path(1000, 700, 20), 1.5)
        self.assertTrue(any(command[0] == 2 for command in commands))
        self.assertLessEqual(max(abs(v) for command in commands for v in command[1:]), 1500)

    def test_floating_rail_radius_stays_bounded_when_drawer_opens(self):
        # Sans contour, la bosse s'élargit avec le tiroir : le rayon reste fixe et la bande des logos reste dans la silhouette.
        for side in ('right', 'left'):
            narrow = rail_path(82, 400, False, side)
            wide = rail_path(422, 400, False, side)
            for path, width in ((narrow, 82), (wide, 422)):
                # Un rayon géant (bosse/2) viderait les coins : un point à RAIL_RADIUS du coin doit déjà être dedans.
                for x, y in ((4 + RAIL_RADIUS, 4 + RAIL_RADIUS), (width - 4 - RAIL_RADIUS, 396 - RAIL_RADIUS)):
                    self.assertTrue(path.contains(QPointF(x, y)))
            self.assertTrue(wide.contains(QPointF(8 + 10, 12)))
            self.assertTrue(wide.contains(QPointF(422 - 8 - 10, 388)))
            strip = (0, 82) if side == 'left' else (340, 422)
            for x in (strip[0] + 20, strip[0] + 41, strip[1] - 20):
                for y in (60, 200, 340):
                    self.assertTrue(wide.contains(QPointF(x, y)))
            bounds = wide.boundingRect()
            self.assertAlmostEqual(bounds.width(), 414, delta=0.5)
            self.assertAlmostEqual(bounds.height(), 392, delta=0.5)

    def test_static_dock_is_full_width_and_merges_with_frame_bands(self):
        w, h, t = 800, 68, 16
        bar = dock_path(w, h, 'static:%d' % t)
        self.assertEqual(bar.boundingRect().width(), w)
        for x in (0.5, w / 2, w - 0.5):
            self.assertTrue(bar.contains(QPointF(x, h / 2)))
        # Raccord concave contre chaque bande latérale, au-dessus du haut de la barre ; le milieu au-dessus reste vide.
        self.assertTrue(bar.contains(QPointF(t + 1, -1.5)))
        self.assertTrue(bar.contains(QPointF(w - t - 1, -1.5)))
        self.assertFalse(bar.contains(QPointF(w / 2, -4)))
        # Union avec le cadre : la bande du bas (épaisseur t) et la barre se touchent sans trou sur toute la largeur.
        screen_h = 600
        union = frame_path(w, screen_h, t)
        union.addPath(bar.translated(0, screen_h - t - h))
        for x in (t + 5, w / 2, w - t - 5):
            for y in (screen_h - t - h + 1, screen_h - t - 1, screen_h - t + 1, screen_h - 1):
                self.assertTrue(union.contains(QPointF(x, y)), (x, y))
        self.assertFalse(union.contains(QPointF(w / 2, screen_h - t - h - 6)))

    def test_static_dock_without_frame_has_no_fillets(self):
        bar = static_dock_path(500, 60, 0)
        self.assertEqual(bar.boundingRect().height(), 60)
        self.assertFalse(bar.contains(QPointF(5, -3)))

    def test_floating_dock_path_is_unchanged_by_static_support(self):
        self.assertLess(dock_path(500, 60, True).boundingRect().width() + 0.5, 501)


if __name__ == '__main__':
    unittest.main()
