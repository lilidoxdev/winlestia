// Une pastille par bureau virtuel Windows (pilotée par le registre, voir VirtualDesktops.cs).
// Pastille active = primaire de la palette ; clic = bascule, molette = suivant/précédent, clic droit = menu de fermeture.
import QtQuick
import qs.components
import qs.components.controls
import qs.config
import qs.services

Item {
    id: root
    objectName: "dockDesktops"
    readonly property var info: Bridge.virtualDesktops || ({})
    readonly property int count: info.count || 0
    readonly property int current: info.current || 0
    property bool menuOpen: false
    property real wheelAcc: 0
    // Clic droit sur un point : Dock.qml ouvre le menu partagé du dock (kind « desktop ») ancré sur ce point. Absent avec un seul bureau.
    signal menuRequested(Item anchor, var data)
    visible: (Bridge.settings.desktopIndicator ?? true) && count > 0
    implicitWidth: visible ? pills.width + 8 + addButton.implicitWidth + 4 : 0
    implicitHeight: Appearance.px(32)
    Accessible.name: qsTr("Bureaux virtuels")
    // « + » = Win+Ctrl+D sur geste utilisateur (VirtualDesktops.CreateNew) ; Windows crée le bureau et y bascule.
    IconButton {
        id: addButton
        objectName: "dockDesktopAdd"
        anchors.right: parent.right
        anchors.rightMargin: Appearance.px(2)
        anchors.verticalCenter: parent.verticalCenter
        icon: "add"
        type: IconButton.Text
        Accessible.name: qsTr("Nouveau bureau")
        onClicked: Bridge.action("desktopNew", {})
        HoverHandler {
            id: addHover
        }
        ShellToolTip {
            visible: addHover.hovered
            delay: 400
            text: qsTr("Nouveau bureau")
        }
    }
    Row {
        id: pills
        anchors.verticalCenter: parent.verticalCenter
        anchors.left: parent.left
        spacing: 0
        Repeater {
            model: root.count
            delegate: Item {
                id: cell
                required property int index
                readonly property bool active: index === root.current
                width: pill.width + 8
                height: root.implicitHeight
                readonly property string title: (root.info.names && root.info.names[index]) || qsTr("Bureau %1").arg(index + 1)
                function activate() {
                    Bridge.action("desktopSwitch", {
                        index: index
                    });
                }
                function openMenu() {
                    if (root.count > 1)
                        root.menuRequested(cell, {
                            index: index,
                            name: (root.info.names && root.info.names[index]) || "",
                            canClose: true
                        });
                }
                activeFocusOnTab: true
                Accessible.role: Accessible.Button
                Accessible.name: title
                Accessible.onPressAction: activate()
                Keys.onReturnPressed: activate()
                Keys.onEnterPressed: activate()
                Keys.onSpacePressed: activate()
                Keys.onMenuPressed: openMenu()
                FocusRing {
                    target: cell
                }
                Rectangle {
                    id: pill
                    anchors.centerIn: parent
                    height: Appearance.px(8)
                    radius: Appearance.px(4)
                    width: cell.active ? 18 : 8
                    color: cell.active ? Colours.palette.m3primary : Colours.palette.m3outline
                    Behavior on width {
                        enabled: !Appearance.reducedEffects
                        Anim {
                            duration: Appearance.anim.durations.small
                        }
                    }
                    Behavior on color {
                        enabled: !Appearance.reducedEffects
                        ColorAnimation {
                            duration: Appearance.anim.durations.small
                        }
                    }
                }
                HoverHandler {
                    id: hover
                    cursorShape: Qt.PointingHandCursor
                }
                TapHandler {
                    onTapped: cell.activate()
                }
                TapHandler {
                    acceptedButtons: Qt.RightButton
                    enabled: root.count > 1
                    onTapped: cell.openMenu()
                }
                ShellToolTip {
                    visible: hover.hovered && !root.menuOpen
                    delay: 400
                    text: cell.title
                }
            }
        }
    }
    WheelHandler {
        acceptedDevices: PointerDevice.Mouse | PointerDevice.TouchPad
        onWheel: event => {
            root.wheelAcc += event.angleDelta.y;
            if (Math.abs(root.wheelAcc) >= 120) {
                Bridge.action("desktopSwitch", {
                    relative: root.wheelAcc > 0 ? -1 : 1
                });
                root.wheelAcc = 0;
            }
        }
    }
}
