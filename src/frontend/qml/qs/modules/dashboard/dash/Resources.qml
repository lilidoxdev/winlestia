import qs.components
import qs.components.misc
import qs.services
import qs.config
import QtQuick

Row {
    id: root

    anchors.top: parent.top
    anchors.bottom: parent.bottom

    padding: Appearance.padding.large
    spacing: Appearance.spacing.normal

    // Hors écran ou pour un petit écart (< 4 %), la valeur s'applique sans animation.
    readonly property bool onScreen: (Bridge.window?.visible ?? false) && Bridge.window.pageMode === "dashboard"
        && Bridge.window.dashboardTab === 0

    Ref {
        service: SystemUsage
    }

    Resource {
        icon: "memory"
        label: "CPU"
        value: SystemUsage.cpuPerc
    }

    Resource {
        icon: "memory_alt"
        label: qsTr("Memory")
        value: SystemUsage.memPerc
    }

    Resource {
        icon: "hard_disk"
        label: qsTr("Storage")
        value: SystemUsage.storagePerc
    }

    component Resource: Item {
        id: res

        required property string icon
        required property string label
        required property real value

        anchors.top: parent.top
        anchors.bottom: parent.bottom
        anchors.margins: Appearance.padding.large
        implicitWidth: Math.max(icon.implicitWidth, amount.implicitWidth, caption.implicitWidth)

        MaterialIcon {
            id: icon

            anchors.top: parent.top
            anchors.horizontalCenter: parent.horizontalCenter

            text: res.icon
            color: Colours.palette.m3onSurfaceVariant
        }

        StyledRect {
            anchors.horizontalCenter: parent.horizontalCenter
            anchors.top: icon.bottom
            anchors.bottom: amount.top
            anchors.topMargin: Appearance.spacing.small
            anchors.bottomMargin: Appearance.spacing.small

            implicitWidth: Config.dashboard.sizes.resourceProgessThickness

            color: Qt.alpha(Colours.palette.m3onSurface, 0.18)
            radius: Appearance.rounding.full

            StyledRect {
                anchors.left: parent.left
                anchors.right: parent.right
                anchors.bottom: parent.bottom
                implicitHeight: res.value * parent.height

                color: Colours.palette.m3primary
                radius: Appearance.rounding.full
            }
        }

        StyledText {
            id: amount

            anchors.bottom: caption.top
            anchors.horizontalCenter: parent.horizontalCenter

            text: Math.round(res.value * 100) + " %"
            font.pointSize: Appearance.font.size.small
            font.weight: 600
        }

        StyledText {
            id: caption

            anchors.bottom: parent.bottom
            anchors.horizontalCenter: parent.horizontalCenter

            text: res.label
            font.pointSize: Appearance.font.size.smaller
            color: Colours.palette.m3onSurfaceVariant
        }

        Behavior on value {
            id: slide

            enabled: root.onScreen && Math.abs(slide.targetValue - res.value) >= 0.04

            Anim {
                duration: Appearance.anim.durations.large
            }
        }
    }
}
