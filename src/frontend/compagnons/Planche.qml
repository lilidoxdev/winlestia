import QtQuick

// Un robot anime : une fenetre sur la planche d'images, deplacee case par case.
Item {
    id: planche
    property string robot
    property string anim: "repos"
    property real allure: 1
    property bool joue: true
    readonly property var infos: Troupe.planches[anim]
    // [tours, pause en ms] : les longues poses s'animent par moments, puis ne coutent plus rien.
    readonly property var rythme: ({ repos: [1, 5000], assis: [1, 4000],
        perche: [1, 2600], dort: [1, 4500], travail: [4, 1800], lit: [1, 3500],
        cafe: [1, 4500], ecoute_d: [1, 1200], ecoute_g: [1, 1200], question: [2, 2200], coucou: [3, 2000] })[anim]
    readonly property bool unique: anim === "fini" || anim === "tire_d" || anim === "tire_g" || anim === "atterrit"
    property int image: 0
    property int tours: 0
    width: 168
    height: 204
    clip: true
    onAnimChanged: { image = 0; tours = 0; battement.interval = Qt.binding(() => 1000 / (infos.fps * allure)); battement.restart() }

    Image {
        source: Troupe.dossier + "/" + planche.robot + "/" + planche.anim + ".webp"
        cache: false
        x: -(planche.image % planche.infos.cols) * 168
        y: -Math.floor(planche.image / planche.infos.cols) * 204
    }
    Timer {
        id: battement
        interval: 60
        repeat: true
        running: planche.visible && planche.joue && !(planche.unique && planche.image === planche.infos.n - 1)
        onTriggered: {
            const suivante = (planche.image + 1) % planche.infos.n
            planche.image = suivante
            const normal = 1000 / (planche.infos.fps * planche.allure)
            if (suivante === 0 && planche.rythme && ++planche.tours >= planche.rythme[0]) {
                planche.tours = 0
                interval = planche.rythme[1]
            } else if (interval !== normal) {
                interval = normal
            }
        }
    }
}
