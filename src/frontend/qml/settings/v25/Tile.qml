import QtQuick
import qs.components
import qs.config
import qs.services

// Case d'icône dans un aperçu ou une liste à ranger.
Rectangle {
    id: tile

    property string icon
    // Image à la place de l’icône ; tant qu’elle manque, l’initiale.
    property string image
    property string letter
    property bool accent: false
    property real side: 30

    implicitWidth: Appearance.px(side)
    implicitHeight: Appearance.px(side)
    width: implicitWidth
    height: implicitHeight
    radius: width * 0.24
    color: accent ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3onSurface, 0.14)

    Image {
        id: picture
        objectName: "tileImage"
        anchors.centerIn: parent
        width: Math.round(tile.width * 0.6)
        height: width
        visible: status === Image.Ready
        source: tile.image
        asynchronous: true
        fillMode: Image.PreserveAspectFit
        sourceSize.width: 64
        sourceSize.height: 64
    }
    StyledText {
        objectName: "tileLetter"
        anchors.centerIn: parent
        visible: tile.letter !== "" && !picture.visible
        text: tile.letter
        color: Colours.palette.m3onSurface
        font.bold: true
        font.pointSize: Appearance.font.size.normal
    }
    I {
        anchors.centerIn: parent
        visible: tile.letter === "" && !picture.visible
        text: tile.icon
        size: tile.side * 0.55
        color: tile.accent ? Colours.palette.m3onPrimary : Colours.palette.m3primary
    }
}
