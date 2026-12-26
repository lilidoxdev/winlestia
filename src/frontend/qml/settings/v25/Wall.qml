import QtQuick
import qs.components
import qs.config
import qs.services

// Fond des aperçus : le vrai fond d'écran s'il est connu, sinon un dégradé tiré de la palette.
StyledClippingRect {
    id: wall

    readonly property string image: Bridge.localUrl(Bridge.wallpaperInfo?.image ?? "")

    radius: Appearance.px(13)
    color: Colours.surfaceBase

    Rectangle {
        anchors.fill: parent
        visible: photo.status !== Image.Ready

        gradient: Gradient {
            orientation: Gradient.Horizontal

            GradientStop {
                position: 0
                color: Colours.palette.m3primaryContainer
            }
            GradientStop {
                position: 0.55
                color: Colours.palette.m3secondaryContainer
            }
            GradientStop {
                position: 1
                color: Qt.darker(Colours.palette.m3primary, 2.2)
            }
        }
    }

    Image {
        id: photo

        anchors.fill: parent
        source: wall.image
        sourceSize.width: 960
        fillMode: Image.PreserveAspectCrop
        asynchronous: true
    }
}
