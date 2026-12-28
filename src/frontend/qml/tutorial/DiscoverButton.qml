import QtQuick
import qs.components
import qs.components.controls
import qs.config
import qs.services
import ".."
import "../qs/components/controls/keys.js" as KeyNav

// Bouton en pilule à l'échelle de la scène.
Rectangle {
    id: btn

    property real k: 1
    property string text
    property string icon
    property bool primary: false
    // Invitation Discord : le logo remplace l'icône, sur une teinte entre le bouton principal et les autres.
    property bool discord: false
    readonly property color ink: primary ? Colours.palette.m3onPrimary
        : discord ? Colours.palette.m3onPrimaryContainer : Colours.palette.m3onSurface
    signal clicked

    function activate(): void {
        clicked();
    }

    implicitHeight: Math.round(44 * k)
    implicitWidth: text === "" ? implicitHeight : row.implicitWidth + Math.round(44 * k)
    width: implicitWidth
    height: implicitHeight
    radius: height / 2
    color: primary ? Colours.palette.m3primary
        : discord ? Colours.palette.m3primaryContainer : Colours.palette.m3surfaceContainerHigh
    activeFocusOnTab: true
    Keys.onPressed: event => KeyNav.activate(event, activate)
    Accessible.role: Accessible.Button
    Accessible.name: text
    Accessible.onPressAction: activate()

    StateLayer {
        color: btn.ink
        function onClicked(): void {
            btn.activate();
        }
    }

    Row {
        id: row

        anchors.centerIn: parent
        spacing: Math.round(8 * btn.k)

        DiscordLogo {
            anchors.verticalCenter: parent.verticalCenter
            visible: btn.discord
            size: Math.round(20 * btn.k)
            color: btn.ink
        }
        DiscoverText {
            anchors.verticalCenter: parent.verticalCenter
            visible: btn.icon !== ""
            icon: true
            text: btn.icon
            size: Math.round(20 * btn.k)
            color: btn.ink
        }
        DiscoverText {
            anchors.verticalCenter: parent.verticalCenter
            visible: btn.text !== ""
            text: btn.text
            size: Math.max(13, Math.round(15.5 * btn.k))
            weight: primary ? Font.DemiBold : Font.Medium
            color: btn.ink
            wrapMode: Text.NoWrap
        }
    }

    FocusRing {
        target: btn
        visible: btn.activeFocus
    }
}
