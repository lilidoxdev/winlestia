import QtQuick
import QtQuick.Controls
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import "../.."
import "../../DockItems.js" as DockItems

// Bouton carré de la réplique du dock : clic ou Entrée pour le régler, glisser pour le ranger ; flèches et Suppr au clavier.
Rectangle {
    id: tile

    property string itemId
    property string zoneName
    property var editor
    readonly property real side: editor?.side ?? Appearance.px(44)
    readonly property string label: qsTr(DockItems.label(itemId))
    readonly property bool current: editor.selected === itemId

    function activate(): void {
        editor.pick(itemId);
    }

    objectName: "dockItem-" + itemId
    width: side
    height: side
    radius: side * 0.27
    color: Qt.alpha(Colours.palette.m3onSurface, hover.hovered || current ? 0.18 : 0.08)
    border.width: current ? 2 : 0
    border.color: Colours.palette.m3primary
    opacity: editor.dragged === itemId ? 0.35 : 1
    activeFocusOnTab: true
    Accessible.role: Accessible.Button
    Accessible.name: label
    Accessible.checkable: true
    Accessible.checked: current
    Accessible.onPressAction: activate()
    Keys.onLeftPressed: editor.step(itemId, -1)
    Keys.onRightPressed: editor.step(itemId, 1)
    Keys.onDeletePressed: editor.put(itemId, "hidden", "")
    Keys.onReturnPressed: editor.pickAndChoose(itemId)
    Keys.onEnterPressed: editor.pickAndChoose(itemId)
    Keys.onSpacePressed: editor.pickAndChoose(itemId)
    Component.onCompleted: editor.refocus(tile)

    Column {
        anchors.centerIn: parent
        width: parent.width - Appearance.px(4)
        spacing: Appearance.px(2)

        I {
            anchors.horizontalCenter: parent.horizontalCenter
            // « tray » partage son icône avec le menu démarrer : la sienne est distincte ici.
            text: tile.itemId === "tray" ? "expand_less" : DockItems.icon(tile.itemId)
            size: tile.side / tile.editor.unit * 0.4
        }
        // Nom entier ou rien : l’infobulle le donne toujours.
        T {
            objectName: "dockItemName"
            visible: tile.side >= Appearance.px(56) && implicitWidth <= parent.width
            width: parent.width
            text: tile.editor.caption(tile.itemId)
            size: 10.5
            secondary: true
            wrapMode: Text.NoWrap
            horizontalAlignment: Text.AlignHCenter
        }
    }

    I {
        visible: DockItems.kind(tile.itemId) === "shortcut"
        anchors.top: parent.top
        anchors.right: parent.right
        anchors.margins: Appearance.px(2)
        text: "open_in_new"
        size: 10
        color: Colours.palette.m3outline
    }

    HoverHandler {
        id: hover
    }

    ShellToolTip {
        visible: hover.hovered && tile.editor.dragged === ""
        delay: 350
        text: tile.label
    }

    MouseArea {
        property point start
        property bool moving: false

        anchors.fill: parent
        preventStealing: true
        cursorShape: Qt.OpenHandCursor
        onPressed: mouse => {
            start = Qt.point(mouse.x, mouse.y);
            moving = false;
        }
        onPositionChanged: mouse => {
            if (!moving && Math.abs(mouse.x - start.x) + Math.abs(mouse.y - start.y) < Appearance.px(8))
                return;
            moving = true;
            const p = mapToItem(tile.editor, mouse.x, mouse.y);
            tile.editor.drag(tile.itemId, p.x, p.y);
        }
        onReleased: mouse => {
            if (!moving) {
                tile.activate();
                return;
            }
            const p = mapToItem(tile.editor, mouse.x, mouse.y);
            tile.editor.drop(tile.itemId, p.x, p.y);
        }
        onCanceled: tile.editor.cancelDrag()
    }

    FocusRing {
        target: tile
        visible: tile.activeFocus
    }
}
