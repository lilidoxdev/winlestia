"""Rendus hors écran de l'éditeur de capture (fenêtre réelle, palette réelle) : python render_capture.py DOSSIER."""
import sys
import capture_harness as h
from PySide6.QtCore import QPoint
import test_capture_qml as t
import capture_render as render

OUT = sys.argv[1] if len(sys.argv) > 1 else '.'


def shot(size, name, annotate=True, frame=False, select=False, hover=False, typing=False):
    bridge = h.StubBridge()
    engine, shell = t.load_shell(bridge)
    ed = h.open_capture(bridge, size=size)
    t.pump(lambda: t.overlay_window() is not None)
    window = t.overlay_window()
    t.pump(seconds=0.3)
    w, hh = size
    if hover:
        ed.windows = [(w * 0.1, hh * 0.1, w * 0.4, hh * 0.5, 'Explorateur'), (w * 0.4, hh * 0.3, w * 0.5, hh * 0.6, 'Éditeur')]
        from PySide6.QtTest import QTest
        for dx in (0.5, 0.55):
            QTest.mouseMove(window, QPoint(round(w * dx), round(hh * 0.5)))
            t.pump(seconds=0.2)
        print('hover', ed.hover)
    elif select:
        ed.windows = [(w * 0.2, hh * 0.15, w * 0.45, hh * 0.6, 'Fenêtre')]
        ed.press(w * 0.3, hh * 0.3)
        ed.move(w * 0.6, hh * 0.7)
        ed.release(w * 0.6, hh * 0.7)
        ed.back_to_selection()
        ed.move(w * 0.5, hh * 0.5)
    else:
        ed.enter_edit((w * 0.2, hh * 0.15, w * 0.55, hh * 0.55))
        cx, cy, cw, ch = ed.crop
        if annotate:
            ed.doc.add('rectangle', {'x': cx + cw * .1, 'y': cy + ch * .15, 'w': cw * .3, 'h': ch * .3}, {'color': '#ff5545', 'width': 6})
            ed.doc.add('arrow', {'x1': cx + cw * .8, 'y1': cy + ch * .2, 'x2': cx + cw * .5, 'y2': cy + ch * .35},
                {'color': '#ffb4a8', 'width': 6})
            tw, th = render.measure_text('Bug ici', 30)
            ed.doc.add('text', {'x': cx + cw * .55, 'y': cy + ch * .1, 'w': tw, 'h': th}, {'color': '#ffffff', 'size': 30, 'bg': True},
                'Bug ici')
            ed.doc.add('step', {'x': cx + cw * .08, 'y': cy + ch * .6, 'w': 36, 'h': 36}, {})
            ed.doc.add('pixelate', {'x': cx + cw * .5, 'y': cy + ch * .6, 'w': cw * .3, 'h': ch * .25}, {'level': 2})
            ed.doc.select(ed.doc.objects[0]['id'])
        ed.frame = frame
        ed.changed.emit()
        if typing:
            from PySide6.QtCore import Qt
            from PySide6.QtTest import QTest
            QTest.keyClick(window, Qt.Key_T)
            QTest.mouseClick(window, Qt.LeftButton, Qt.NoModifier, QPoint(round(cx + cw * .1), round(cy + ch * .75)))
            t.pump(seconds=0.2)
            for ch_ in 'Texte @ en cours':
                QTest.keyClick(window, ch_)
    t.pump(seconds=0.4)
    img = window.grabWindow()
    path = f'{OUT}/capture-{name}.png'
    img.save(path)
    print(path, img.width(), img.height())
    bridge.capture.cancel(False)
    t.pump(lambda: t.overlay_window() is None)
    del shell, engine


shot((1280, 720), '1280x720-edit')
shot((1920, 1080), '1920x1080-select', select=True)
shot((3440, 1440), '3440x1440-frame', frame=True)
shot((1920, 1080), '1920x1080-typing', typing=True)
shot((1920, 1080), '1920x1080-hover', hover=True)
