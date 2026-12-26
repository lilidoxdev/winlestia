import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."

// Carte arrondie ; son contenu s'empile verticalement.
Rectangle {
    id: card

    default property alias content: body.data
    property real pad: 18
    property alias gap: body.spacing
    // Contenu centré en hauteur quand une voisine rend la carte plus haute ; sinon calé en haut.
    property bool centered: false

    Layout.fillWidth: true
    Layout.fillHeight: true
    Layout.alignment: Qt.AlignTop
    implicitHeight: body.implicitHeight + Appearance.px(pad) * 2
    radius: Appearance.px(22)
    color: Qt.alpha(Colours.palette.m3onSurface, 0.06)

    ColumnLayout {
        id: body

        anchors.left: parent.left
        anchors.right: parent.right
        anchors.top: card.centered ? undefined : parent.top
        anchors.verticalCenter: card.centered ? parent.verticalCenter : undefined
        anchors.topMargin: Appearance.px(card.pad)
        anchors.leftMargin: Appearance.px(card.pad + 2)
        anchors.rightMargin: Appearance.px(card.pad + 2)
        spacing: Appearance.px(10)
    }
}
