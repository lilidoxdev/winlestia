# Grille d'édition des Winjets : couverture de la zone de travail et aimantage sur la même origine.
import sys, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import bridge_winjets as bw

SIZES = [(1920, 1080), (3440, 1440), (1366, 768), (2000, 830), (800, 600), (200, 150)]


class GridLayoutTest(unittest.TestCase):
    def test_covers_work_area_evenly(self):
        for w, h in SIZES:
            g = bw.grid_layout(w, h)
            used_w = g['cols'] * bw.PITCH - bw.GUTTER
            used_h = g['rows'] * bw.PITCH - bw.GUTTER
            self.assertGreaterEqual(g['cols'], 1)
            self.assertGreaterEqual(g['rows'], 1)
            if w >= 2 * bw.MARGIN + bw.CELL:
                self.assertGreaterEqual(g['x'], bw.MARGIN)
                right = w - (g['x'] + used_w)
                self.assertLess(abs(right - g['x']), 2, (w, h))  # marges gauche/droite égales
                self.assertLess(right - bw.MARGIN, bw.PITCH, (w, h))  # moins d'une cellule perdue
            if h >= 2 * bw.MARGIN + bw.CELL:
                bottom = h - (g['y'] + used_h)
                self.assertLess(abs(bottom - g['y']), 2, (w, h))
                self.assertLess(bottom - bw.MARGIN, bw.PITCH, (w, h))

    def test_known_counts(self):
        self.assertEqual((bw.grid_layout(1920, 1080)['cols'], bw.grid_layout(1920, 1080)['rows']), (10, 5))
        self.assertEqual((bw.grid_layout(3440, 1440)['cols'], bw.grid_layout(3440, 1440)['rows']), (18, 7))
        self.assertEqual((bw.grid_layout(1366, 768)['cols'], bw.grid_layout(1366, 768)['rows']), (7, 4))
        self.assertEqual((bw.grid_layout(2000, 830)['cols'], bw.grid_layout(2000, 830)['rows']), (10, 4))

    def test_snap_uses_grid_origin(self):
        g = bw.grid_layout(2000, 830)
        origin = (g['x'], g['y'])
        x, y, _ = bw.snap_move((g['x'] + bw.PITCH + 3, g['y'] + 4, 400, 300), [], (2000, 830), origin=origin)
        self.assertEqual((x, y), (g['x'] + bw.PITCH, g['y']))

    def test_last_cell_reachable(self):
        g = bw.grid_layout(2000, 830)
        x = g['x'] + (g['cols'] - 1) * bw.PITCH
        y = g['y'] + (g['rows'] - 1) * bw.PITCH
        rx, ry, _ = bw.snap_move((x + 2, y - 2, bw.CELL, bw.CELL), [], (2000, 830), origin=(g['x'], g['y']))
        self.assertEqual((rx, ry), (x, y))
        self.assertLessEqual(rx + bw.CELL, 2000)
        self.assertLessEqual(ry + bw.CELL, 830)

    def test_edge_snap_aligns_with_drawn_grid(self):
        for w, h in [(1920, 1080), (2000, 830)]:
            g = bw.grid_layout(w, h)
            org = (g['x'], g['y'])
            end_x = g['x'] + g['cols'] * bw.PITCH - bw.GUTTER
            end_y = g['y'] + g['rows'] * bw.PITCH - bw.GUTTER
            cw, ch = bw.CELL, bw.CELL
            x, y, _ = bw.snap_move((end_x - cw + 5, end_y - ch - 4, cw, ch), [], (w, h), origin=org)
            self.assertEqual((x + cw, y + ch), (end_x, end_y), (w, h))
            rx, ry, rw, rh, _ = bw.snap_resize((end_x - 800, end_y - 500, 795, 504), 'se', [], (w, h), origin=org)
            self.assertEqual((rx + rw, ry + rh), (end_x, end_y), (w, h))
            x, y, _ = bw.snap_move((g['x'] - 6, g['y'] + 5, cw, ch), [], (w, h), origin=org)
            self.assertEqual((x, y), (g['x'], g['y']))


if __name__ == '__main__':
    unittest.main()
