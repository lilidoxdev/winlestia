# Modèle pur de la capture : géométrie, objets, sélection, historique, pastilles, filtrage des fenêtres.
import sys, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import capture_document as cd
import capture_geometry as geo
import capture_windows as cw


def rect_doc():
    doc = cd.Document()
    doc.crop = (0.0, 0.0, 400.0, 300.0)
    return doc


class GeometryTests(unittest.TestCase):
    def test_resize_corner_and_ratio(self):
        self.assertEqual(geo.resize_rect((10, 10, 40, 20), 'se', 70, 50), (10, 10, 60, 40))
        x, y, w, h = geo.resize_rect((0, 0, 40, 20), 'se', 80, 80, keep_ratio=True)
        self.assertAlmostEqual(w / h, 2.0, places=2)

    def test_constrain(self):
        x1, y1 = geo.constrain_square(0, 0, 50, 20)
        self.assertEqual(abs(x1), abs(y1))
        x1, y1 = geo.constrain_angle(0, 0, 50, 4)
        self.assertAlmostEqual(y1, 0.0, places=6)

    def test_simplify_keeps_ends(self):
        pts = tuple((float(i), 0.2 * (i % 2)) for i in range(40))
        out = geo.simplify(pts)
        self.assertEqual(out[0], pts[0])
        self.assertEqual(out[-1], pts[-1])
        self.assertLess(len(out), len(pts))

    def test_clamp_rect_negative_origin_area(self):
        x, y, w, h = geo.clamp_rect((-30, -10, 100, 100), (0, 0, 80, 60))
        self.assertGreaterEqual(x, 0)
        self.assertLessEqual(x + w, 80)
        self.assertLessEqual(y + h, 60)


class DocumentTests(unittest.TestCase):
    def test_hit_from_top(self):
        doc = rect_doc()
        low = doc.add('rectangle', {'x': 10, 'y': 10, 'w': 100, 'h': 100}, {'fill': True})
        high = doc.add('rectangle', {'x': 20, 'y': 20, 'w': 100, 'h': 100}, {'fill': True})
        self.assertEqual(doc.hit(50, 50)['id'], high['id'])
        self.assertEqual(doc.hit(11, 11)['id'], low['id'])
        self.assertIsNone(doc.hit(300, 250))

    def test_move_undo_redo_one_entry_per_gesture(self):
        doc = rect_doc()
        obj = doc.add('rectangle', {'x': 10, 'y': 10, 'w': 50, 'h': 50})
        base = dict(obj['geometry'])
        before = len(doc.undo_stack)
        doc.begin()
        for step in range(1, 6):
            doc.move_from(obj['id'], base, step * 4, step * 2)
        doc.commit()
        self.assertEqual(len(doc.undo_stack), before + 1)
        self.assertEqual((doc.get(obj['id'])['geometry']['x'], doc.get(obj['id'])['geometry']['y']), (30, 20))
        doc.undo()
        self.assertEqual(doc.get(obj['id'])['geometry'], base)
        doc.redo()
        self.assertEqual(doc.get(obj['id'])['geometry']['x'], 30)

    def test_abort_leaves_no_entry(self):
        doc = rect_doc()
        obj = doc.add('rectangle', {'x': 10, 'y': 10, 'w': 50, 'h': 50})
        before = len(doc.undo_stack)
        doc.begin()
        doc.move_from(obj['id'], dict(obj['geometry']), 40, 40)
        doc.abort()
        self.assertEqual(len(doc.undo_stack), before)
        self.assertEqual(doc.get(obj['id'])['geometry']['x'], 10)

    def test_resize_by_handle(self):
        doc = rect_doc()
        obj = doc.add('rectangle', {'x': 10, 'y': 10, 'w': 50, 'h': 50})
        self.assertEqual(doc.handle_at(obj, 60, 60), 'se')
        doc.begin()
        doc.resize_from(obj['id'], dict(obj['geometry']), 'se', 110, 90)
        doc.commit()
        g = doc.get(obj['id'])['geometry']
        self.assertEqual((g['w'], g['h']), (100, 80))

    def test_nudge_duplicate_delete_reorder(self):
        doc = rect_doc()
        a = doc.add('rectangle', {'x': 10, 'y': 10, 'w': 50, 'h': 50})
        doc.nudge(10, 0)
        self.assertEqual(doc.get(a['id'])['geometry']['x'], 20)
        copy = doc.duplicate()
        self.assertNotEqual(copy['id'], a['id'])
        self.assertEqual(len(doc.objects), 2)
        doc.select(a['id'])
        doc.reorder('front')
        self.assertEqual(doc.objects[-1]['id'], a['id'])
        doc.delete()
        self.assertEqual([o['id'] for o in doc.objects], [copy['id']])
        doc.undo()
        self.assertEqual(len(doc.objects), 2)

    def test_style_edit_applies_to_selection(self):
        doc = rect_doc()
        obj = doc.add('rectangle', {'x': 10, 'y': 10, 'w': 50, 'h': 50})
        doc.set_style(color='#00ff00')
        self.assertEqual(doc.get(obj['id'])['style']['color'], '#00ff00')

    def test_steps_renumber_on_delete(self):
        doc = rect_doc()
        ids = [doc.add('step', {'x': 20 * i, 'y': 20, 'w': 20, 'h': 20})['id'] for i in range(1, 4)]
        self.assertEqual(doc.step_numbers(), {ids[0]: 1, ids[1]: 2, ids[2]: 3})
        doc.select(ids[0])
        doc.delete()
        self.assertEqual(doc.step_numbers(), {ids[1]: 1, ids[2]: 2})

    def test_text_is_multiline(self):
        doc = rect_doc()
        obj = doc.add('text', {'x': 5, 'y': 5, 'w': 80, 'h': 40}, None, 'a')
        doc.set_text(obj['id'], 'a\nb')
        self.assertEqual(doc.get(obj['id'])['text'], 'a\nb')

    def test_crop_minimum(self):
        doc = rect_doc()
        doc.set_crop((10, 10, 100, 80))
        doc.resize_crop(doc.crop, 'se', 12, 12, (0, 0, 400, 300))
        self.assertGreaterEqual(doc.crop[2], cd.MIN_CROP)
        self.assertGreaterEqual(doc.crop[3], cd.MIN_CROP)

    def test_history_is_bounded(self):
        doc = rect_doc()
        for i in range(cd.HISTORY_LIMIT + 20):
            doc.add('step', {'x': i, 'y': 0, 'w': 10, 'h': 10})
        self.assertLessEqual(len(doc.undo_stack), cd.HISTORY_LIMIT)


def win(title='App', rect=(100, 100, 700, 500), **extra):
    return {'hwnd': 1, 'rect': rect, 'visible': True, 'cloaked': False, 'iconic': False, 'title': title, 'cls': 'Chrome_WidgetWin_1',
            'pid': 10, 'ex_style': 0, 'image': 'c:/apps/app.exe', **extra}


class WindowPickTests(unittest.TestCase):
    monitor = (0, 0, 1920, 1080)

    def test_filters_hidden_cloaked_own_and_untitled(self):
        raw = [win('a'), win('b', visible=False), win('c', cloaked=True), win('d', iconic=True), win('e', pid=99), win(''),
               win('f', image='C:/x/Panneaux.exe')]
        out = cw.pick_candidates(raw, self.monitor, 1.0, exclude_pids={99})
        self.assertEqual([c[4] for c in out], ['a'])

    def test_scale_and_clipping_to_monitor(self):
        out = cw.pick_candidates([win('a', rect=(-50, 0, 400, 300))], self.monitor, 2.0)
        self.assertEqual(out[0][:4], (0.0, 0.0, 200.0, 150.0))

    def test_negative_origin_monitor(self):
        out = cw.pick_candidates([win('a', rect=(-1800, 100, -1000, 600))], (-1920, 0, 0, 1080), 1.0)
        self.assertEqual(out[0][:4], (120.0, 100.0, 800.0, 500.0))

    def test_window_at_picks_topmost(self):
        top = win('top', rect=(100, 100, 300, 300))
        low = win('low', rect=(0, 0, 800, 600))
        found = cw.window_at(cw.pick_candidates([top, low], self.monitor, 1.0), 150, 150)
        self.assertEqual(found[4], 'top')
        self.assertEqual(cw.window_at(cw.pick_candidates([top, low], self.monitor, 1.0), 700, 500)[4], 'low')
        self.assertIsNone(cw.window_at(cw.pick_candidates([top], self.monitor, 1.0), 900, 900))


if __name__ == '__main__':
    unittest.main()
