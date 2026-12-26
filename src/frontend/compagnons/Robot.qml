import QtQuick
import QtQuick.Shapes
import QtQuick.Window

QtObject {
    id: ici
    required property var bot
    // Taille des robots, proportionnelle a l'ecran.
    readonly property real e: Troupe.echelle
    readonly property int fenetre: Qt.Tool | Qt.FramelessWindowHint | Qt.NoDropShadowWindowHint | Qt.WindowDoesNotAcceptFocus

    property Window marcheur: Window {
        id: marcheur
        objectName: "marcheur-" + ici.bot.kind
        title: ici.bot.robot
        // [largeur, hauteur, pieds x, pieds y, pieds du robot, taille du robot] ; plus grand avec un engin ou une bulle
        readonly property var cadre: ici.bot.cadre
        readonly property bool monte: ici.bot.engin === "ballon" || ici.bot.engin === "bateau"
        visible: ici.bot.dehors && !ici.bot.bord && !ici.bot.cache
        color: "transparent"
        flags: ici.fenetre

        Item {
            scale: ici.e
            transformOrigin: Item.TopLeft
            width: marcheur.cadre[0]
            height: marcheur.cadre[1]
            // Ombre de contact, seulement quand il est pose
            // Sur un widget, elle ne se voit que sur sa face, sous le bord
            Loader {
                active: ici.bot.auSol
                sourceComponent: Item {
                    x: marcheur.cadre[2] - width / 2
                    y: marcheur.cadre[3] - (ici.bot.perche ? 0 : 16)
                    width: ici.bot.ombre + 36
                    height: ici.bot.perche ? 16 : 30
                    clip: ici.bot.perche
                    Image { y: ici.bot.perche ? -15 : 0; width: parent.width; height: 30; source: Troupe.dossier + "/ombre.png" }
                }
            }
            Couche { bot: ici.bot; couche: "fond"; active: marcheur.monte }
            // Windows laisse passer la souris la ou l'image est vide : ce voile, invisible, la retient autour de lui
            Rectangle {
                x: marcheur.cadre[2] - 84
                y: marcheur.cadre[4] - 180
                width: 168
                height: 190
                color: "#03000000"
            }
            Planche {
                x: marcheur.cadre[2] - 84
                y: marcheur.cadre[4] - 180
                transform: [
                    Scale { origin.x: 84; origin.y: 180; xScale: ici.bot.taille * marcheur.cadre[5];
                        yScale: ici.bot.taille * marcheur.cadre[5] },
                    Rotation { origin.x: 84; origin.y: 70; angle: ici.bot.roulis }
                ]
                robot: ici.bot.kind
                anim: ici.bot.anim
                allure: ici.bot.allure
                visible: marcheur.visible
                joue: ici.bot.vivant
            }
            Couche { bot: ici.bot; couche: "devant"; active: marcheur.monte }
            Loader {
                active: ici.bot.engin === "bateau"
                y: marcheur.cadre[1] - 50
                sourceComponent: Item {
                    width: 260
                    height: 50
                    clip: true
                    opacity: ici.bot.plie ? 0 : 1
                    Image { x: -260 * vague.image; width: 2080; height: 50;
                        sourceSize: Qt.size(Math.round(2080 * ici.e), Math.round(50 * ici.e));
                        source: Troupe.dossier + "/eau.webp" }
                    Timer { id: vague; property int image: 0; interval: 170; repeat: true; running: marcheur.visible && ici.bot.vivant;
                        onTriggered: image = (image + 1) % 8 }
                }
            }
            Loader {
                active: ici.bot.engin.startsWith("balle")
                sourceComponent: Image {
                    x: marcheur.cadre[2] + ici.bot.balle.x / ici.e - 20
                    y: marcheur.cadre[3] + ici.bot.balle.y / ici.e - 36
                    width: 40; height: 40
                    sourceSize: Qt.size(Math.round(40 * ici.e), Math.round(40 * ici.e))
                    rotation: ici.bot.balle.x * 3
                    source: Troupe.dossier + "/balle.webp"
                }
            }
            // Ce qu'il dit a un autre robot
            Loader {
                active: ici.bot.mots !== ""
                sourceComponent: Item {
                    width: 300
                    height: 62
                    Rectangle { anchors.horizontalCenter: parent.horizontalCenter; y: 38; width: 13; height: 13; radius: 2; rotation: 45;
                        antialiasing: true; color: ici.bot.teintes[1] }
                    Rectangle {
                        anchors.horizontalCenter: parent.horizontalCenter
                        y: 10
                        width: Math.min(296, dit.implicitWidth + 30)
                        height: 36
                        radius: 18
                        antialiasing: true
                        color: ici.bot.teintes[1]
                        Text { id: dit; anchors.centerIn: parent; text: ici.bot.mots; color: "white";
                            font { family: "Rubik"; pixelSize: 15; weight: Font.Medium } }
                    }
                }
            }
        }
        // La souris dessus, il s'arrete ; appuyer et bouger le prend aussitot, un simple clic le fait saluer.
        MouseArea {
            anchors.fill: parent
            acceptedButtons: Qt.LeftButton
            hoverEnabled: true
            pressAndHoldInterval: 180
            preventStealing: true
            cursorShape: pressed ? Qt.ClosedHandCursor : Qt.OpenHandCursor
            property bool porte: false
            property point depart
            function prendre() { porte = true; ici.bot.attraper() }
            function finir() { if (porte) ici.bot.lacher(); else if (!attente.running) ici.bot.reprendre() }
            onEntered: { ici.bot.patienter(); attente.restart() }
            onExited: { attente.stop(); if (!pressed) ici.bot.reprendre() }
            onPressed: e => { depart = Qt.point(e.x, e.y); porte = false; attente.stop(); ici.bot.patienter() }
            onPressAndHold: if (!porte) prendre()
            onPositionChanged: e => { if (pressed && !porte && Math.abs(e.x - depart.x) + Math.abs(e.y - depart.y) > 3) prendre() }
            onReleased: finir()
            onCanceled: finir()
            onClicked: if (!porte) ici.bot.saluer()
            // Une souris oubliee sur lui ne le retient pas
            Timer { id: attente; interval: 4000; onTriggered: ici.bot.reprendre() }
        }
    }

    // Il a quelque chose a dire : il surgit du bord de l'ecran, penche, sa bulle a cote de lui.
    // Le bord gauche de la fenetre est le contour de Winlestia : ce qui depasse a gauche est cache.
    property Window guetteur: Window {
        id: guetteur
        objectName: "guetteur-" + ici.bot.kind
        title: ici.bot.robot + " – Message"
        property bool question: false
        readonly property bool la: ici.bot.bord && !ici.bot.cache
        property real sorti: la ? 1 : 0
        Behavior on sorti {
            enabled: ici.bot.animations
            NumberAnimation { duration: guetteur.la ? 520 : 260; easing.type: guetteur.la ? Easing.OutBack : Easing.InCubic;
                easing.overshoot: 1.2 }
        }
        width: Math.ceil((bulle.x + bulle.width + 14) * ici.e)
        height: Math.ceil(216 * ici.e)
        color: "transparent"
        flags: ici.fenetre | Qt.WindowStaysOnTopHint
        visible: la || sorti > 0
        // Il garde sa place et ses mots pendant qu'il se retire.
        onLaChanged: if (la) { x = Math.round(ici.bot.rx); y = Math.round(ici.bot.ry - height / 2); question = ici.bot.parole === "ask" }
        function delimiter() {
            const e = ici.e
            ici.bot.delimiter([[0, 0, 124 * e, 200 * e], [(bulle.x - 10) * e, (bulle.y - 2) * e,
                (bulle.width + 14) * e, (bulle.height + 4) * e]])
        }
        onVisibleChanged: if (visible) delimiter()
        onWidthChanged: if (visible) delimiter()

        Item {
            scale: ici.e
            transformOrigin: Item.TopLeft
            width: guetteur.width / ici.e
            height: 216
            HoverHandler { onHoveredChanged: ici.bot.survoler(hovered) }
            Planche {
                x: -129 - 130 * (1 - guetteur.sorti)
                y: -14
                rotation: 42
                transformOrigin: Item.Bottom
                smooth: true
                robot: ici.bot.kind
                anim: guetteur.question ? "question" : "coucou"
                visible: guetteur.visible
                joue: ici.bot.animations
                MouseArea { anchors.fill: parent; cursorShape: Qt.PointingHandCursor; onClicked: ici.bot.ouvrir() }
            }
            Item {
                id: bulle
                readonly property real ouverte: Math.max(0, Math.min(1, guetteur.sorti * 2 - 1))
                x: 134
                y: 34
                width: Math.max(titre.implicitWidth + 58, detail.implicitWidth + 40)
                height: 128
                opacity: ouverte
                scale: .8 + .2 * ouverte
                transformOrigin: Item.Left
                // Une forme plutot qu'un Rectangle : le rendu logiciel ne lisse pas les coins d'un degrade.
                Shape {
                    anchors.fill: parent
                    ShapePath {
                        strokeColor: "transparent"
                        fillGradient: LinearGradient {
                            x1: 0; y1: 0; x2: 0; y2: bulle.height
                            GradientStop { position: 0; color: ici.bot.teintes[0] }
                            GradientStop { position: 1; color: ici.bot.teintes[1] }
                        }
                        startX: 24; startY: 0
                        PathLine { x: bulle.width - 24; y: 0 }
                        PathArc { x: bulle.width; y: 24; radiusX: 24; radiusY: 24 }
                        PathLine { x: bulle.width; y: bulle.height - 24 }
                        PathArc { x: bulle.width - 24; y: bulle.height; radiusX: 24; radiusY: 24 }
                        PathLine { x: 24; y: bulle.height }
                        PathArc { x: 0; y: bulle.height - 24; radiusX: 24; radiusY: 24 }
                        PathLine { x: 0; y: 82 }
                        PathLine { x: -8; y: 73 }
                        PathArc { x: -8; y: 67; radiusX: 4; radiusY: 4 }
                        PathLine { x: 0; y: 58 }
                        PathLine { x: 0; y: 24 }
                        PathArc { x: 24; y: 0; radiusX: 24; radiusY: 24 }
                    }
                }
                Text { id: titre; x: 20; y: 16; text:
                    Troupe.textes[guetteur.question ? "J’ai une question à te poser" : "J’ai fini mon travail !"];
                    color: "white"; font { family: "Rubik"; pixelSize: 17; weight: Font.DemiBold } }
                Text { id: detail; x: 20; y: 41; text:
                    Troupe.textes[guetteur.question ? "%1 attend ta réponse" : "%1 a terminé, viens voir"].replace("%1", ici.bot.nom);
                    color: "white"; font { family: "Rubik"; pixelSize: 14 } }
                Bouton { x: 20; y: 76; texte: Troupe.textes[guetteur.question ? "Répondre" : "Aller voir"]; encre: ici.bot.teintes[1];
                    onClic: ici.bot.ouvrir() }
                Item {
                    x: parent.width - 36
                    y: 10
                    width: 26
                    height: 26
                    Accessible.role: Accessible.Button
                    Accessible.name: Troupe.textes["Plus tard"]
                    Accessible.onPressAction: ici.bot.plusTard()
                    Rectangle { anchors.fill: parent; radius: 13; color: "white"; opacity: croix.containsMouse ? .22 : 0 }
                    Repeater {
                        model: [45, -45]
                        Rectangle { required property int modelData; anchors.centerIn: parent; width: 12; height: 2; radius: 1;
                            color: "white"; rotation: modelData; antialiasing: true }
                    }
                    MouseArea { id: croix; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor;
                        onClicked: ici.bot.plusTard() }
                }
            }
        }
    }
}
