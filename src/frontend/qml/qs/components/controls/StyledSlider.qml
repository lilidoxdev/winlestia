import qs.components
import qs.services
import qs.config
import QtQuick
import QtQuick.Templates
import "keys.js" as KeyNav

Slider {
    id: root

    property string accessibleName
    property alias focusRing: ring
    readonly property color accent: enabled ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3onSurface, 0.38)
    readonly property color track: Qt.alpha(Colours.palette.m3onSurface, enabled ? 0.18 : 0.12)

    hoverEnabled: true
    activeFocusOnTab: true
    Keys.onPressed: event => KeyNav.slide(root, event)
    Keys.onReleased: event => KeyNav.release(root, event)
    onActiveFocusChanged: if (!activeFocus && pressed)
        pressed = false
    Accessible.name: accessibleName

    FocusRing {
        id: ring

        target: root
    }

    background: Item {
        StyledRect {
            anchors.top: parent.top
            anchors.bottom: parent.bottom
            anchors.left: parent.left
            anchors.topMargin: root.implicitHeight / 3
            anchors.bottomMargin: root.implicitHeight / 3

            implicitWidth: root.handle.x - root.implicitHeight / 6

            color: root.accent
            radius: Appearance.rounding.full
            topRightRadius: root.implicitHeight / 15
            bottomRightRadius: root.implicitHeight / 15
        }

        StyledRect {
            anchors.top: parent.top
            anchors.bottom: parent.bottom
            anchors.right: parent.right
            anchors.topMargin: root.implicitHeight / 3
            anchors.bottomMargin: root.implicitHeight / 3

            implicitWidth: parent.width - root.handle.x - root.handle.implicitWidth - root.implicitHeight / 6

            color: root.track
            radius: Appearance.rounding.full
            topLeftRadius: root.implicitHeight / 15
            bottomLeftRadius: root.implicitHeight / 15
        }
    }

    handle: StyledRect {
        x: root.visualPosition * root.availableWidth - implicitWidth / 2

        implicitWidth: root.implicitHeight / 4.5
        implicitHeight: root.implicitHeight

        color: root.accent
        radius: Appearance.rounding.full

        // Couche d'état du survol et de l'appui autour de la poignée.
        StyledRect {
            anchors.centerIn: parent
            implicitWidth: parent.width * 3
            implicitHeight: parent.height
            radius: Appearance.rounding.full
            color: Qt.alpha(Colours.palette.m3primary, !root.enabled ? 0 : root.pressed ? 0.12 : root.hovered ? 0.08 : 0)
        }

        MouseArea {
            anchors.fill: parent
            acceptedButtons: Qt.NoButton
            cursorShape: Qt.PointingHandCursor
        }
    }
}
