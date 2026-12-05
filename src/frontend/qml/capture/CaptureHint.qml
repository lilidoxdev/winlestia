import QtQuick
import qs.components
import qs.services
import qs.config

// Consigne de la phase de sélection.
StyledRect {
    id: root

    anchors.horizontalCenter: parent.horizontalCenter
    anchors.top: parent.top
    anchors.topMargin: Appearance.px(28)
    width: Math.min(label.implicitWidth + Appearance.padding.large * 2, parent.width - Appearance.px(40))
    height: label.implicitHeight + Appearance.padding.normal * 2
    radius: height / 2
    color: Colours.palette.m3surface
    Accessible.role: Accessible.StaticText
    Accessible.name: label.text

    StyledText {
        id: label
        anchors.centerIn: parent
        width: parent.width - Appearance.padding.large * 2
        horizontalAlignment: Text.AlignHCenter
        elide: Text.ElideRight
        text: qsTr("Glisse pour sélectionner · clique une fenêtre · Espace : tout l’écran · R : dernière zone · ? : aide")
        font.pointSize: Appearance.font.size.normal
    }
}
