import QtQuick
import QtQuick.Layouts
import qs.components
import qs.services
import qs.config

// Message d'échec : la capture reste ouverte, le travail est intact ; un clic ferme le message.
StyledRect {
    id: root

    property string message: ""
    signal dismissed

    anchors.horizontalCenter: parent.horizontalCenter
    anchors.bottom: parent.bottom
    anchors.bottomMargin: Appearance.px(36)
    width: Math.min(Appearance.px(620), parent.width - Appearance.px(40))
    height: row.implicitHeight + Appearance.padding.large * 2
    radius: Appearance.rounding.large
    color: Colours.palette.m3surface
    border.width: 2
    border.color: Colours.palette.m3error
    visible: message.length > 0
    Accessible.role: Accessible.AlertMessage
    Accessible.name: message

    StateLayer {
        function onClicked() {
            root.dismissed();
        }
    }
    RowLayout {
        id: row
        anchors.fill: parent
        anchors.margins: Appearance.padding.large
        spacing: Appearance.spacing.normal
        MaterialIcon {
            text: "error"
            color: Colours.palette.m3error
        }
        StyledText {
            Layout.fillWidth: true
            text: qsTr(root.message)
            wrapMode: Text.Wrap
            font.pointSize: Appearance.font.size.normal
        }
        MaterialIcon {
            text: "close"
            color: Colours.palette.m3outline
        }
    }
}
