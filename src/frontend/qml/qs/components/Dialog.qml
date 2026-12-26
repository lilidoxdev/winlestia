import qs.services
import qs.config
import QtQuick
import QtQuick.Layouts

// Voile + carte surfaceContainerHigh. S'ancre sur son parent ; Échap ou un clic sur le voile la ferme.
Item {
    id: root

    property bool open
    property string title
    property real cardWidth: 400
    property bool dismissOnScrim: true
    default property alias content: body.data
    property alias actions: actionRow.data

    // Arrondi bas du voile, pour épouser un panneau arrondi.
    property real scrimRadius: 0

    signal closed

    function close(): void {
        if (!open)
            return;
        open = false;
        closed();
    }

    anchors.fill: parent
    z: 100
    visible: opacity > 0
    opacity: open ? 1 : 0
    focus: open

    onOpenChanged: if (open)
        forceActiveFocus()

    // Raccourci au niveau fenêtre pour primer sur (et être exclusif avec) le raccourci Échap de la fenêtre hôte, conditionné par !open.
    Shortcut {
        sequence: "Escape"
        context: Qt.WindowShortcut
        enabled: root.open
        onActivated: root.close()
    }

    Behavior on opacity {
        Anim {
            duration: Appearance.anim.durations.expressiveEffects
        }
    }

    Rectangle {
        anchors.fill: parent
        bottomLeftRadius: root.scrimRadius
        bottomRightRadius: root.scrimRadius
        color: Qt.alpha(Colours.palette.m3scrim, 0.45)

        MouseArea {
            anchors.fill: parent
            enabled: root.open
            onClicked: if (root.dismissOnScrim)
                root.close()
        }
    }

    StyledRect {
        anchors.centerIn: parent
        width: Math.min(root.cardWidth, root.width - Appearance.padding.large * 2)
        implicitHeight: column.implicitHeight + Appearance.padding.large * 2
        height: implicitHeight
        radius: Appearance.rounding.large
        // Opaque : la couche de verre laisserait lire le contenu situé dessous.
        color: Qt.alpha(Colours.palette.m3surfaceContainerHigh, 1)
        scale: root.open ? 1 : 0.94

        Behavior on scale {
            Anim {
                duration: Appearance.anim.durations.expressiveEffects
            }
        }

        // Avale les clics pour qu'ils n'atteignent jamais le voile.
        MouseArea {
            anchors.fill: parent
        }

        ColumnLayout {
            id: column

            anchors.fill: parent
            anchors.margins: Appearance.padding.large + Appearance.padding.small
            spacing: Appearance.spacing.larger

            StyledText {
                Layout.fillWidth: true
                visible: root.title !== ""
                text: root.title
                font.pointSize: Appearance.font.size.large
                elide: Text.ElideRight
            }

            ColumnLayout {
                id: body

                Layout.fillWidth: true
                spacing: Appearance.spacing.normal
            }

            RowLayout {
                id: actionRow

                Layout.fillWidth: true
                Layout.alignment: Qt.AlignRight
                spacing: Appearance.spacing.small
            }
        }
    }
}
