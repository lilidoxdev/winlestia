import QtQuick
import qs.config
import qs.services

// Texte (ou icône) de la page finale : taille en pixels, donnée par l'échelle de la scène et non par celle des panneaux.
Text {
    property real size: 16
    property int weight: Font.Normal
    property bool icon: false
    property real fill: 0

    textFormat: Text.PlainText
    color: Colours.palette.m3onSurface
    wrapMode: icon ? Text.NoWrap : Text.WordWrap
    font.family: icon ? Appearance.font.family.material : Appearance.font.family.sans
    font.pixelSize: size
    font.weight: weight
    font.variableAxes: icon ? ({
            FILL: fill,
            opsz: size
        }) : ({
            wght: weight
        })
}
