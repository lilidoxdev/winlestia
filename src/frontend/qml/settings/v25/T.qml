import QtQuick
import QtQuick.Layouts
import qs.components
import qs.config
import qs.services

// Texte des réglages 2.5 : taille en pixels de la maquette, mise à l'échelle, retour à la ligne.
StyledText {
    property real size: 14
    property bool secondary: false
    property bool bold: false

    Layout.fillWidth: true
    wrapMode: Text.WordWrap
    font.pointSize: Appearance.px(size) * 0.75
    font.weight: bold ? Font.DemiBold : Font.Normal
    color: secondary ? Colours.palette.m3onSurfaceVariant : Colours.palette.m3onSurface
}
