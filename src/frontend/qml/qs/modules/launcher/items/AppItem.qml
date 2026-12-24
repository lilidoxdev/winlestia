import "../services"
import qs.components
import qs.services
import qs.config
import Quickshell
import Quickshell.Widgets
import QtQuick

Item {
    id: root

    required property var modelData
    required property PersistentProperties visibilities

    implicitHeight: Config.launcher.sizes.itemHeight

    anchors.left: parent?.left
    anchors.right: parent?.right

    StateLayer {
        radius: Appearance.rounding.normal

        function onClicked(): void {
            Apps.launch(root.modelData);
            root.visibilities.launcher = false;
        }
    }

    MouseArea {
        anchors.fill: parent
        acceptedButtons: Qt.RightButton
        enabled: root.modelData?.kind === "app"
        onClicked: mouse => {
            const point = mapToGlobal(mouse.x, mouse.y);
            Apps.openMenu(root.modelData, point.x, point.y);
        }
    }

    Component.onCompleted: {
        if (modelData.kind === "app" || modelData.kind === "systemRecent")
            Bridge.action("icon", {
                id: modelData.id
            });
    }
    Item {
        anchors.fill: parent
        anchors.leftMargin: Appearance.padding.larger
        anchors.rightMargin: Appearance.padding.larger
        anchors.margins: Appearance.padding.smaller

        // Les symboles (commandes, réglages) reposent sur une pastille ; les vraies icônes d'application restent nues.
        // Rayon concentrique avec la sélection : rayon extérieur − marge.
        StyledRect {
            anchors.fill: icon
            visible: !icon.source.toString()
            radius: Math.max(0, Appearance.rounding.normal - Appearance.padding.smaller)
            color: Qt.alpha(Colours.palette.m3primary, 0.16)
        }

        IconImage {
            id: icon

            source: Bridge.iconUrl(root.modelData.id, Bridge.iconRevision)
            implicitSize: parent.height * 0.8

            anchors.verticalCenter: parent.verticalCenter
        }

        MaterialIcon {
            anchors.centerIn: icon
            text: root.modelData.icon || "apps"
            visible: !icon.source.toString()
            color: Colours.palette.m3primary
            fill: 1
        }
        Item {
            anchors.left: icon.right
            anchors.leftMargin: Appearance.spacing.normal
            anchors.verticalCenter: icon.verticalCenter

            implicitWidth: parent.width - icon.width
            implicitHeight: name.implicitHeight + (comment.visible ? comment.implicitHeight : 0)
            height: implicitHeight

            StyledText {
                id: name

                text: root.modelData?.name ?? ""
                font.pointSize: Appearance.font.size.normal
                elide: Text.ElideRight
                width: comment.width
            }

            StyledText {
                id: comment

                // Sous-titre vide, réduit à la ponctuation ou répétant le nom : masqué, le nom se centre.
                readonly property string detail: String(root.modelData?.comment || root.modelData?.genericName || "").trim()
                text: detail
                visible: !/^[.·•…-]*$/.test(detail) && detail !== root.modelData?.name
                font.pointSize: Appearance.font.size.small
                color: Colours.palette.m3onSurfaceVariant

                elide: Text.ElideRight
                width: root.width - icon.width - Appearance.rounding.normal * 2

                anchors.top: name.bottom
            }
        }
    }
}
