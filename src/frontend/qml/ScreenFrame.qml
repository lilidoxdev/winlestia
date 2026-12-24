// Une seule surface possède l'union des silhouettes du cadre, du panneau et du dock.
import QtQuick
import QtQuick.Window
import QtQuick.Shapes
import qs.services

Window {
    id: surface
    property var modelData
    property string screenName: modelData?.name ?? ""
    property var drawing: Bridge.surfaceForScreen(screenName, Bridge.surfaceRevision)
    title: "Winlestia · Cadre " + screenName
    transientParent: null
    flags: Qt.Tool | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint | Qt.WindowDoesNotAcceptFocus
        | Qt.WindowTransparentForInput
    x: modelData?.x ?? 0
    y: modelData?.y ?? 0
    width: modelData?.width ?? 1
    height: modelData?.height ?? 1
    color: "transparent"
    visible: drawing.visible ?? false
    readonly property var backdrop: (Bridge.glassBackdrops ?? ({}))[screenName] ?? null
    readonly property bool glass: Colours.glassActive && !!backdrop && pane.ready
    // Une seule silhouette : les mêmes composants que surface_geometry, rendus en champ de distance par glass.frag.
    readonly property var forms: shapesOf(drawing.shapes)

    function shapesOf(c) {
        var zero = Qt.vector4d(0, 0, 0, 0);
        var list = [];
        for (var i = 0; i < 6; i++)
            list.push({ box: zero, radii: zero, slab: zero, params: zero });
        if (!c)
            return list;
        var t = c[0], far = 120;
        function v(a, b, c_, d) { return Qt.vector4d(a, b, c_, d); }
        function all(r) { return v(r, r, r, r); }
        // Borne par zone : texte (panneau, dictée), dock (horloge), icônes seules (rails, pastille).
        var tones = pane.recipe;
        var bounds = [tones.textBound, tones.dockBound, tones.railBound, tones.railBound, tones.textBound, tones.railBound];
        function put(i, box, radii, fillet, mode, slab) {
            list[i] = { box: box, radii: radii, slab: slab ?? zero, params: v(fillet, mode, 1, bounds[i]) };
        }
        var panel = c[1];
        if (panel && panel[2] > 40 && panel[3] >= 1) {
            var x = panel[0], y = panel[1], w = panel[2], h = panel[3], r = Math.min(25, h / 2);
            if (!panel[4])
                put(0, v(x + 20, y, x + w - 20, y + h), all(24), 0, 0);
            else
                put(0, v(x + 20, y - far, x + w - 20, y + h), v(0, 0, r, r), Math.min(20, h / 2), 1, v(x, y - far, x + w, y));
        }
        function dock(i, d) {
            if (!d || d[2] < 1 || d[3] < 1)
                return;
            var x = d[0], y = d[1], w = d[2], h = d[3], a = d[4], r = Math.min(26, h / 2);
            if (typeof a === "string" && a.indexOf("static:") === 0)
                put(i, v(x, y, x + w, y + h + far), zero, r, t > 0 ? 2 : 0);
            else if (!a)
                put(i, v(x + 4, y + 4, x + w - 4, y + h - 4), all((h - 8) / 2), 0, 0);
            else
                put(i, v(x + r, y, x + w - r, y + h + far), v(r, r, 0, 0), r, 1, v(x, y + h, x + w, y + h + far));
        }
        function rail(i, d, left) {
            if (!d || d[2] < 1 || d[3] < 1)
                return;
            var x = d[0], y = d[1], w = d[2], h = d[3];
            if (!d[4]) {
                put(i, v(x + 4, y + 4, x + w - 4, y + h - 4), all(Math.max(0, Math.min(26, (w - 8) / 2, (h - 8) / 2))), 0, 0);
                return;
            }
            var r = Math.min(26, (w + 2) / 2);
            if (left)
                put(i, v(x - far, y + r, x + w, y + h - r), v(0, r, r, 0), r, 1, v(x - far, y, x, y + h));
            else
                put(i, v(x, y + r, x + w + far, y + h - r), v(r, 0, 0, r), r, 1, v(x + w, y, x + w + far, y + h));
        }
        dock(1, c[2]);
        rail(2, c[3], false);
        rail(3, c[4], true);
        dock(4, c[5]);
        var pill = c[6];
        if (pill && pill[2] >= 1 && pill[3] >= 1) {
            var px = pill[0], py = pill[1], pw = pill[2], ph = pill[3], at = pill[4];
            var pr = Math.min(24, ph / 2, pw / 2);
            if (!at)
                put(5, v(px, py, px + pw, py + ph), all(pr), 0, 0);
            else {
                var parts = at === true ? ["top", "e"] : String(at).split(":");
                var edge = parts[0], start = parts.indexOf("s") > 0, end = parts.indexOf("e") > 0;
                var across = edge === "top" || edge === "bottom";
                var lo = edge === "left" || (across && start);
                var hi = edge === "right" || (across && end);
                var up = edge === "top" || (!across && start);
                var down = edge === "bottom" || (!across && end);
                put(5, v(px - (lo ? far : 0), py - (up ? far : 0), px + pw + (hi ? far : 0), py + ph + (down ? far : 0)),
                    v(lo || up ? 0 : pr, hi || up ? 0 : pr, hi || down ? 0 : pr, lo || down ? 0 : pr), 26, t > 0 ? 2 : 0);
            }
        }
        return list;
    }

    GlassPane {
        id: pane
        anchors.fill: parent
        visible: surface.glass
        info: surface.backdrop
        level: "frame"
        shadow: .32
        readonly property real band: surface.drawing.shapes?.[0] ?? 0
        frameBox: Qt.vector4d(band, band, width - band, height - band)
        frameInfo: Qt.vector4d(26, band > 0 ? 1 : 0, 0, 0)
        box0: surface.forms[0].box; radii0: surface.forms[0].radii; slab0: surface.forms[0].slab; params0: surface.forms[0].params
        box1: surface.forms[1].box; radii1: surface.forms[1].radii; slab1: surface.forms[1].slab; params1: surface.forms[1].params
        box2: surface.forms[2].box; radii2: surface.forms[2].radii; slab2: surface.forms[2].slab; params2: surface.forms[2].params
        box3: surface.forms[3].box; radii3: surface.forms[3].radii; slab3: surface.forms[3].slab; params3: surface.forms[3].params
        box4: surface.forms[4].box; radii4: surface.forms[4].radii; slab4: surface.forms[4].slab; params4: surface.forms[4].params
        box5: surface.forms[5].box; radii5: surface.forms[5].radii; slab5: surface.forms[5].slab; params5: surface.forms[5].params
    }
    Shape {
        anchors.fill: parent
        visible: !surface.glass
        preferredRendererType: Shape.CurveRenderer
        ShapePath {
            strokeWidth: -1
            fillColor: Colours.surfaceColor
            fillRule: ShapePath.WindingFill
            PathSvg {
                path: surface.drawing.path ?? ""
            }
        }
        ShapePath {
            strokeWidth: Bridge.glassEnabled ? 1 : 0
            fillColor: "transparent"
            strokeColor: Qt.alpha(Colours.palette.m3onSurface, .23)
            PathSvg {
                path: surface.drawing.outline ?? ""
            }
        }
    }
}
