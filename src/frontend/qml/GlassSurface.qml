// Fond « verre liquide » partagé. S'utilise en fond d'un élément (anchors.fill: parent) et n'intercepte aucun événement.
// Le verre montre le fond d'écran (flouté une fois par bridge_glass.py), à la position écran de la surface.
import QtQuick
import QtQuick.Window
import qs.services

Item {
    id: root
    property real radius: 12
    property string level: "panel"   // frame | panel | menu | card | tooltip
    property bool interactive: false
    property bool edge: true
    property real clarity: Bridge.glassClarity ?? 0

    readonly property var info: {
        var all = Bridge.glassBackdrops ?? ({});
        return all[Screen.name] ?? null;
    }
    readonly property bool active: Colours.glassActive && !!info && pane.ready
    property point origin: Qt.point(0, 0)

    function sync() {
        if (!info || !Window.window)
            return;
        var p = root.mapToGlobal(0, 0);
        var x = p.x - info.x, y = p.y - info.y;
        if (x !== origin.x || y !== origin.y)
            origin = Qt.point(x, y);
    }
    onInfoChanged: sync()
    onWidthChanged: sync()
    onHeightChanged: sync()
    onXChanged: sync()
    onYChanged: sync()
    onVisibleChanged: sync()
    Component.onCompleted: sync()
    // Suivi d'un ancêtre qui glisse : seulement quand la fenêtre rend déjà une image (rien au repos).
    Connections {
        target: root.Window.window
        function onAfterAnimating() { root.sync(); }
        function onXChanged() { root.sync(); }
        function onYChanged() { root.sync(); }
        function onVisibleChanged() { root.sync(); }
    }
    HoverHandler {
        id: hover
        enabled: root.interactive
    }

    // Repli : surface opaque propre (effets réduits, thème fixe, style « actuel », fond pas encore prêt).
    Rectangle {
        anchors.fill: parent
        radius: root.radius
        visible: !root.active
        color: Colours.surfaceBase
        border.width: root.edge ? 1 : 0
        border.color: Qt.alpha(Colours.palette.m3onSurface, .16)
    }

    GlassPane {
        id: pane
        // Jamais hors des limites de l'élément : une ombre coupée par la fenêtre d'un menu laisserait des coins carrés.
        anchors.fill: parent
        visible: root.active && root.width > 0 && root.height > 0
        info: root.info
        level: root.level
        clarity: root.clarity
        edge: root.edge
        hovered: hover.hovered
        origin: root.origin
        box0: Qt.vector4d(0, 0, root.width, root.height)
        radii0: {
            var r = Math.min(root.radius, root.width / 2, root.height / 2);
            return Qt.vector4d(r, r, r, r);
        }
        params0: Qt.vector4d(0, 0, 1, pane.recipe.bound)
    }
}
