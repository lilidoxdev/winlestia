import QtQuick
import QtQuick.Layouts
import qs.components
import qs.services
import qs.config

// Confirmation brève (copie réussie, couleur copiée) : visible le temps d'un minuteur à un coup, arrêté au repos.
StyledRect {
    id: root

    property string message: ""
    function show(text) {
        message = text;
        hideTimer.restart();
    }

    anchors.horizontalCenter: parent.horizontalCenter
    anchors.bottom: parent.bottom
    anchors.bottomMargin: Appearance.px(36)
    width: row.implicitWidth + Appearance.padding.large * 2
    height: row.implicitHeight + Appearance.padding.normal * 2
    radius: height / 2
    color: Colours.palette.m3inverseSurface
    opacity: hideTimer.running ? 1 : 0
    visible: opacity > 0.01
    Behavior on opacity {
        enabled: !Appearance.reducedEffects
        Anim {}
    }
    Accessible.role: Accessible.AlertMessage
    Accessible.name: message

    Timer {
        id: hideTimer
        interval: 1600
    }
    RowLayout {
        id: row
        anchors.centerIn: parent
        spacing: Appearance.spacing.small
        MaterialIcon {
            text: "check_circle"
            color: Colours.palette.m3inverseOnSurface
        }
        StyledText {
            text: root.message
            color: Colours.palette.m3inverseOnSurface
            font.pointSize: Appearance.font.size.normal
        }
    }
}
