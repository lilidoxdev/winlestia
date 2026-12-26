import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import "../../qs/components/controls/keys.js" as KeyNav

// Carte cliquable : icône, titre, description, valeur ou chevron.
Rectangle {
    id: card

    property string icon
    property string title
    property string hint
    property string value
    property string end
    signal clicked

    function activate(): void {
        clicked();
    }

    Layout.fillWidth: true
    Layout.fillHeight: true
    implicitHeight: line.implicitHeight + Appearance.px(32)
    radius: Appearance.px(22)
    color: Qt.alpha(Colours.palette.m3onSurface, 0.06)
    activeFocusOnTab: true
    Keys.onPressed: event => KeyNav.activate(event, activate)
    Accessible.role: Accessible.Button
    Accessible.name: title
    Accessible.description: hint
    Accessible.onPressAction: activate()

    StateLayer {
        function onClicked(): void {
            card.activate();
        }
    }

    RowLayout {
        id: line

        anchors.left: parent.left
        anchors.right: parent.right
        anchors.verticalCenter: parent.verticalCenter
        anchors.margins: Appearance.px(18)
        spacing: Appearance.px(14)

        Tile {
            icon: card.icon
            side: 40
        }
        Heading {
            title: card.title
            hint: card.hint
        }
        T {
            Layout.fillWidth: false
            visible: card.value !== ""
            text: card.value
            bold: true
            color: Colours.palette.m3primary
        }
        I {
            visible: card.end !== ""
            text: card.end
            size: 22
        }
    }

    FocusRing {
        target: card
        visible: card.activeFocus
    }
}
