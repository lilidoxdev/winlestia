import QtQuick

// Une couche de la montgolfiere ou du bateau, derriere ou devant le robot : elle se gonfle, puis se replie.
Loader {
    id: ici
    required property var bot
    required property string couche
    sourceComponent: Image {
        width: ici.bot.cadre[0]
        height: ici.bot.cadre[1]
        sourceSize: Qt.size(Math.round(width * Troupe.echelle), Math.round(height * Troupe.echelle))
        source: ici.bot.engin ? Troupe.dossier + "/" + ici.bot.kind + "/" + ici.bot.engin + "_" + ici.couche + ".webp" : ""
        cache: false
        mirror: ici.bot.sens < 0 && ici.bot.engin === "bateau"
        property real gonfle: 0
        transform: Scale { origin.x: ici.bot.cadre[2]; origin.y: ici.bot.cadre[3]; xScale: gonfle; yScale: gonfle }
        Component.onCompleted: gonfle = Qt.binding(() => ici.bot.plie ? 0 : 1)
        Behavior on gonfle {
            enabled: ici.bot.animations
            NumberAnimation { duration: ici.bot.plie ? 300 : 800; easing.type: ici.bot.plie ? Easing.InCubic : Easing.OutBack;
                easing.overshoot: 1 }
        }
    }
}
