import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import "../../qs/components/controls/keys.js" as KeyNav

// Section repliée « Réglages avancés » ; son contenu n'existe qu'une fois ouverte.
ColumnLayout {
    id: adv

    property string summary
    property bool open: false
    property Component content

    Layout.fillWidth: true
    Layout.minimumWidth: 0
    spacing: Appearance.px(14)

    Rectangle {
        id: head

        function activate(): void {
            adv.open = !adv.open;
            if (!adv.open)
                return;
            for (let up = adv.parent; up; up = up.parent) {
                if (up.bringUp) {
                    up.bringUp(adv);
                    return;
                }
            }
        }

        objectName: "advancedToggle"
        Layout.fillWidth: true
        implicitHeight: line.implicitHeight + Appearance.px(26)
        radius: Appearance.px(18)
        color: Qt.alpha(Colours.palette.m3onSurface, 0.06)
        activeFocusOnTab: true
        Keys.onPressed: event => KeyNav.activate(event, activate)
        Accessible.role: Accessible.Button
        Accessible.name: qsTr("Réglages avancés")
        Accessible.description: adv.summary
        Accessible.onPressAction: activate()

        StateLayer {
            function onClicked(): void {
                head.activate();
            }
        }

        RowLayout {
            id: line

            anchors.left: parent.left
            anchors.right: parent.right
            anchors.verticalCenter: parent.verticalCenter
            anchors.leftMargin: Appearance.px(18)
            anchors.rightMargin: Appearance.px(18)
            spacing: Appearance.px(12)

            I {
                text: "tune"
                size: 20
            }
            T {
                id: heading

                Layout.maximumWidth: implicitWidth
                Layout.minimumWidth: 0
                text: qsTr("Réglages avancés")
                size: 15
                bold: true
            }
            T {
                visible: line.width - heading.implicitWidth > Appearance.px(220)
                Layout.preferredWidth: 0
                Layout.minimumWidth: 0
                text: adv.summary
                size: 13.5
                secondary: true
            }
            Item {
                Layout.fillWidth: true
                visible: line.width - heading.implicitWidth <= Appearance.px(220)
            }
            I {
                Layout.fillWidth: false
                text: adv.open ? "expand_less" : "expand_more"
                size: 22
            }
        }

        FocusRing {
            target: head
            visible: head.activeFocus
        }
    }

    // Largeur imposée par la section : le contenu déplié ne peut pas l’élargir.
    Item {
        Layout.fillWidth: true
        Layout.minimumWidth: 0
        implicitHeight: loader.height
        visible: adv.open

        Loader {
            id: loader

            width: parent.width
            active: adv.open
            sourceComponent: adv.content
        }
    }
}
