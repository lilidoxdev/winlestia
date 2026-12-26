import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."

// Mini-écran : fond d'écran, et selon les drapeaux une fenêtre, des Winjets, les panneaux des bords et le dock.
Wall {
    id: desk

    property bool app: true
    property bool clock: false
    property bool panel: false
    property bool leftRail: false
    property bool rightRail: false
    property bool dock: true
    property int icons: 8
    property string lit
    property string tone
    readonly property var mine: Bridge.settings.customPalette ?? ({})
    readonly property color accentInk: tone === "custom" ? (mine.primary ?? Colours.palette.m3primary) : Colours.palette.m3primary
    readonly property color ink: tone === "light" ? "black" : tone === "dark" ? "white"
        : tone === "custom" ? (mine.text ?? Colours.palette.m3onSurface) : Colours.palette.m3onSurface
    property bool floating: true
    property bool hidden: false
    // Grossissement du dock seul, borné par la largeur du mini-écran.
    property real dockZoom: 1
    // Marge ajoutée en haut du dock pour y accrocher une étiquette sans cacher d’icône.
    property real dockHead: 0
    readonly property real dockTop: dockPane.y + dockPane.height * (1 - dockPane.scale)
    // Échelle propre : le dessin suit la largeur du mini-écran.
    readonly property real u: Math.max(0.2, Math.min(width / 560, height / 250))
    readonly property var appIcons: ["folder", "language", "music_note", "chat", "sports_esports", "code", "image", "mail"]

    component Mini: Rectangle {
        property string icon
        property bool accent: false

        width: 30 * desk.u
        height: width
        radius: width * 0.24
        color: accent ? desk.accentInk : Qt.alpha(desk.ink, 0.14)

        MaterialIcon {
            anchors.centerIn: parent
            text: parent.icon
            font.pointSize: Math.max(1, 13 * desk.u)
            color: parent.accent ? Colours.palette.m3onPrimary : desk.accentInk
        }
    }

    Pane {
        tone: desk.tone
        visible: desk.app
        x: desk.width * 0.25
        y: desk.height * 0.38
        width: desk.width * 0.34
        height: desk.height * 0.38

        Column {
            anchors.fill: parent
            anchors.margins: parent.width * 0.06
            spacing: parent.height * 0.1

            Repeater {
                model: [0.35, 0.9, 0.78, 0.84]

                Rectangle {
                    required property real modelData

                    width: parent.width * modelData
                    height: Math.max(2, 6 * desk.u)
                    radius: height / 2
                    color: Qt.alpha(desk.ink, 0.25)
                }
            }
        }
    }

    Pane {
        tone: desk.tone
        visible: desk.clock
        x: Math.min(desk.width * 0.64, desk.width - width - desk.width * 0.04)
        y: desk.height * 0.40
        // Jamais plus petit que son texte : l'heure ne touche pas les bords.
        width: Math.max(desk.width * 0.18, time.implicitWidth + 28 * desk.u)
        height: Math.max(desk.height * 0.29, time.implicitHeight + 18 * desk.u)

        Column {
            id: time

            anchors.centerIn: parent

            StyledText {
                anchors.horizontalCenter: parent.horizontalCenter
                text: "12:34"
                font.pointSize: Math.max(1, 26 * desk.u)
                font.weight: Font.DemiBold
                color: desk.ink
            }
            StyledText {
                anchors.horizontalCenter: parent.horizontalCenter
                text: qsTr("ven. 25 déc.")
                font.pointSize: Math.max(1, 10 * desk.u)
                color: desk.ink
            }
        }
    }

    Pane {
        tone: desk.tone
        visible: desk.panel
        lit: desk.lit === "top"
        anchors.horizontalCenter: parent.horizontalCenter
        y: -radius
        width: desk.width * 0.34
        height: desk.height * 0.25 + radius

        Row {
            anchors.fill: parent
            anchors.margins: parent.width * 0.04
            anchors.topMargin: parent.radius + parent.width * 0.04
            spacing: parent.width * 0.03

            Repeater {
                model: [1, 1.6, 1]

                Rectangle {
                    required property real modelData

                    width: (parent.width - parent.spacing * 2) * modelData / 3.6
                    height: parent.height
                    radius: Appearance.px(5)
                    color: Qt.alpha(desk.ink, 0.1)
                }
            }
        }
    }

    component Rail: Pane {
        id: rail

        tone: desk.tone

        property var icons_: []

        width: col.width + 10 * desk.u
        height: col.height + 10 * desk.u
        anchors.verticalCenter: parent?.verticalCenter

        Column {
            id: col

            anchors.centerIn: parent
            spacing: 6 * desk.u

            Repeater {
                model: rail.icons_

                Mini {
                    required property string modelData

                    icon: modelData
                }
            }
        }
    }

    Rail {
        visible: desk.leftRail
        lit: desk.lit === "left"
        x: desk.width * 0.018
        icons_: ["star", "play_circle", "newspaper", "shopping_bag"].slice(0, desk.height < Appearance.px(180) ? 3 : 4)
    }
    Rail {
        visible: desk.rightRail
        lit: desk.lit === "right"
        x: desk.width - width - desk.width * 0.018
        icons_: ["forum", "photo_camera", "send"]
    }

    Pane {
        id: dockPane

        tone: desk.tone
        visible: desk.dock && !desk.hidden
        anchors.horizontalCenter: parent.horizontalCenter
        y: desk.height - height - (desk.floating ? desk.height * 0.026 : 0)
        width: dockRow.width + 14 * desk.u
        height: dockRow.height + 12 * desk.u + desk.dockHead
        radius: 14 * desk.u
        transformOrigin: Item.Bottom
        scale: Math.min(desk.dockZoom, desk.width * 0.94 / Math.max(1, width))

        Row {
            id: dockRow

            anchors.centerIn: parent
            anchors.verticalCenterOffset: desk.dockHead / 2
            spacing: 6 * desk.u

            Mini {
                icon: "grid_view"
                accent: true
            }
            Repeater {
                model: desk.appIcons.slice(0, desk.icons)

                Mini {
                    required property string modelData

                    icon: modelData
                }
            }
            Mini {
                icon: "volume_up"
            }
            Mini {
                icon: "wifi"
            }
        }
    }

    Rectangle {
        visible: desk.dock && desk.hidden
        anchors.horizontalCenter: parent.horizontalCenter
        anchors.bottom: parent.bottom
        width: desk.width * 0.28
        height: Math.max(3, 7 * desk.u)
        radius: height / 2
        color: desk.accentInk
    }
}
