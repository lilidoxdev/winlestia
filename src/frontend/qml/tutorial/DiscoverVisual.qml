import QtQuick
import qs.components
import qs.config
import qs.services
import "../settings/v25"

// Visuel d'une fonction, sur le vrai fond d'écran. Dessiné en 400 x 250 puis mis à l'échelle.
// `t` va de 0 à 1 une seule fois (play) ; au repos il vaut 1, l'image finale.
Wall {
    id: visual

    property string kind
    property real t: 1
    readonly property bool still: Appearance.reducedMotion || Appearance.reducedEffects

    function play(): void {
        if (still)
            return;
        run.restart();
    }

    // Part de l'animation comprise entre a et b, ramenée de 0 à 1.
    function part(a: real, b: real): real {
        return Math.max(0, Math.min(1, (t - a) / (b - a)));
    }

    function u(v: real): real {
        return Appearance.px(v);
    }

    NumberAnimation {
        id: run

        target: visual
        property: "t"
        from: 0
        to: 1
        duration: Appearance.anim.durations.extraLarge * 1.6
        easing.type: Easing.InOutSine
    }

    // Voile de l'écran verrouillé, sur toute l'image : l'heure et la date restent lisibles.
    Rectangle {
        anchors.fill: parent
        visible: visual.kind === "verrouillage"
        color: Qt.alpha(Colours.surfaceBase, 0.55)
    }

    Loader {
        id: canvas

        width: visual.u(400)
        height: visual.u(250)
        anchors.centerIn: parent
        scale: Math.min(visual.width / width, visual.height / height)
        sourceComponent: ({
                dictee: dictation,
                musique: music,
                capture: capture,
                telephone: phone,
                ia: companions,
                verrouillage: lock,
                fichiers: files,
                bureau: desktop
            })[visual.kind] ?? null
    }

    component Dot: Rectangle {
        width: visual.u(8)
        height: width
        radius: width / 2
        color: Qt.alpha(Colours.palette.m3onSurface, 0.35)
    }

    // La fenêtre active et la pastille de dictée qui sort du bord bas.
    Component {
        id: dictation

        Item {
            Pane {
                x: visual.u(48)
                y: visual.u(28)
                width: visual.u(304)
                height: visual.u(130)
                radius: visual.u(16)
                strength: 0.95

                Row {
                    x: visual.u(14)
                    y: visual.u(12)
                    spacing: visual.u(6)

                    Repeater {
                        model: 3

                        Dot {}
                    }
                }
                Label {
                    readonly property string said: qsTr("On se retrouve à 18 h devant la gare.")

                    x: visual.u(18)
                    y: visual.u(42)
                    width: parent.width - visual.u(36)
                    text: said.slice(0, Math.round(said.length * visual.part(0.25, 0.95))) + "|"
                    size: 19
                }
            }
            Rectangle {
                anchors.horizontalCenter: parent.horizontalCenter
                y: parent.height - height * visual.part(0, 0.2)
                width: visual.u(266)
                height: visual.u(58)
                topLeftRadius: visual.u(26)
                topRightRadius: visual.u(26)
                color: Colours.surfaceBase

                Rectangle {
                    x: visual.u(14)
                    anchors.verticalCenter: parent.verticalCenter
                    width: visual.u(40)
                    height: width
                    radius: width / 2
                    color: Colours.palette.m3primary

                    I {
                        anchors.centerIn: parent
                        text: "mic"
                        size: 22
                        color: Colours.palette.m3onPrimary
                    }
                }
                Repeater {
                    model: 32

                    Rectangle {
                        required property int index

                        x: visual.u(66 + index * 5.8)
                        anchors.verticalCenter: parent?.verticalCenter
                        width: visual.u(3)
                        height: visual.u(4 + 30 * Math.abs(Math.sin(index * 0.9 + visual.t * 9) * Math.sin(index / 31 * Math.PI)))
                        radius: width / 2
                        color: Colours.palette.m3primary
                    }
                }
            }
        }
    }

    // La carte Média : écoute puis titre trouvé.
    Component {
        id: music

        Item {
            readonly property bool found: visual.t > 0.65

            Pane {
                anchors.centerIn: parent
                width: visual.u(210)
                height: visual.u(230)
                radius: visual.u(24)
                strength: 0.95

                Rectangle {
                    anchors.horizontalCenter: parent.horizontalCenter
                    y: visual.u(18)
                    width: visual.u(104)
                    height: width
                    radius: width / 2
                    color: Qt.alpha(Colours.palette.m3onSurface, 0.1)
                    border.width: visual.u(4)
                    border.color: Colours.palette.m3primary

                    I {
                        anchors.centerIn: parent
                        text: "music_note"
                        size: 44
                        color: Colours.palette.m3primary
                    }
                }
                Label {
                    y: visual.u(132)
                    width: parent.width
                    horizontalAlignment: Text.AlignHCenter
                    text: parent.parent.found ? qsTr("Titre trouvé") : qsTr("Écoute…")
                    size: 17
                    bold: true
                }
                Label {
                    y: visual.u(155)
                    width: parent.width
                    horizontalAlignment: Text.AlignHCenter
                    text: parent.parent.found ? qsTr("Artiste") : ""
                    size: 13
                    secondary: true
                }
                Row {
                    anchors.horizontalCenter: parent.horizontalCenter
                    y: visual.u(180)
                    spacing: visual.u(10)

                    Repeater {
                        model: ["skip_previous", "play_arrow", "skip_next", "graphic_eq"]

                        Rectangle {
                            required property string modelData
                            readonly property bool listen: modelData === "graphic_eq"

                            width: visual.u(36)
                            height: width
                            radius: width / 2
                            color: listen ? Colours.palette.m3primary : "transparent"
                            scale: listen ? 1 + 0.18 * Math.abs(Math.sin(visual.part(0, 0.65) * Math.PI * 3)) : 1

                            I {
                                anchors.centerIn: parent
                                text: parent.modelData
                                size: 22
                                color: parent.listen ? Colours.palette.m3onPrimary : Colours.palette.m3onSurface
                            }
                        }
                    }
                }
            }
        }
    }

    // Sélection sur l'image figée puis barre d'outils.
    Component {
        id: capture

        Item {
            id: shot

            readonly property real grow: visual.part(0, 0.65)
            readonly property rect crop: Qt.rect(visual.u(70), visual.u(36), visual.u(30 + 230 * grow), visual.u(20 + 120 * grow))
            readonly property color veil: Qt.alpha(Colours.surfaceBase, 0.6)
            // Ce que l'image montre autour du dessin : le voile va jusqu'à ses bords.
            readonly property real ox: Math.max(0, visual.width / canvas.scale - width) / 2
            readonly property real oy: Math.max(0, visual.height / canvas.scale - height) / 2

            Rectangle {
                x: -shot.ox
                y: -shot.oy
                width: parent.width + 2 * shot.ox
                height: shot.crop.y + shot.oy
                color: shot.veil
            }
            Rectangle {
                x: -shot.ox
                y: shot.crop.y
                width: shot.crop.x + shot.ox
                height: shot.crop.height
                color: shot.veil
            }
            Rectangle {
                x: shot.crop.x + shot.crop.width
                y: shot.crop.y
                width: parent.width - x + shot.ox
                height: shot.crop.height
                color: shot.veil
            }
            Rectangle {
                x: -shot.ox
                y: shot.crop.y + shot.crop.height
                width: parent.width + 2 * shot.ox
                height: parent.height - y + shot.oy
                color: shot.veil
            }
            Rectangle {
                x: shot.crop.x
                y: shot.crop.y
                width: shot.crop.width
                height: shot.crop.height
                color: "transparent"
                border.width: visual.u(2)
                border.color: Colours.palette.m3primary
            }
            Pane {
                anchors.horizontalCenter: parent.horizontalCenter
                y: visual.u(196)
                width: tools.width + visual.u(20)
                height: visual.u(40)
                radius: height / 2
                strength: 1
                opacity: visual.part(0.65, 0.9)

                Row {
                    id: tools

                    anchors.centerIn: parent
                    spacing: visual.u(12)

                    Repeater {
                        model: ["arrow_selector_tool", "crop_square", "circle", "north_east", "edit", "ink_highlighter", "title",
                            "blur_on", "content_copy", "save"]

                        I {
                            required property string modelData

                            text: modelData
                            size: 20
                            color: modelData === "content_copy" ? Colours.palette.m3primary : Colours.palette.m3onSurface
                        }
                    }
                }
            }
        }
    }

    // Le dessin est mis à l'échelle : le rendu natif y écarte mal les lettres.
    component Label: T {
        renderType: Text.QtRendering
    }

    // Vignette de photo : un cadrage du fond d'écran.
    component Photo: Rectangle {
        id: photo

        property real atX: 0
        property real atY: 0

        radius: visual.u(6)
        clip: true
        color: Qt.tint(Colours.palette.m3primaryContainer, Qt.alpha(Colours.palette.m3tertiary, photo.atX * 0.6))

        Image {
            width: parent.width * 3
            height: parent.height * 3
            x: -parent.width * 2 * photo.atX
            y: -parent.height * 2 * photo.atY
            source: visual.image
            sourceSize.width: 480
            fillMode: Image.PreserveAspectCrop
            asynchronous: true
        }
    }

    // Une photo glisse du téléphone à la carte de réception du PC, comme celle de Winlestia Link.
    Component {
        id: phone

        Item {
            id: link

            readonly property real go: visual.part(0.15, 0.85)
            readonly property bool done: visual.t > 0.85

            Rectangle {
                x: visual.u(28)
                y: visual.u(20)
                width: visual.u(108)
                height: visual.u(210)
                radius: visual.u(20)
                color: Colours.surfaceBase
                border.width: visual.u(3)
                border.color: Colours.palette.m3outline

                Rectangle {
                    anchors.horizontalCenter: parent.horizontalCenter
                    y: visual.u(9)
                    width: visual.u(36)
                    height: visual.u(10)
                    radius: height / 2
                    color: Colours.palette.m3outline
                }
                Grid {
                    x: visual.u(10)
                    y: visual.u(30)
                    columns: 2
                    spacing: visual.u(6)

                    Repeater {
                        model: 4

                        Photo {
                            required property int index

                            width: visual.u(41)
                            height: visual.u(81)
                            atX: index % 2
                            atY: index < 2 ? 0.3 : 0.9
                        }
                    }
                }
            }
            Pane {
                x: visual.u(186)
                y: visual.u(36)
                width: visual.u(194)
                height: visual.u(178)
                radius: visual.u(18)
                strength: 0.97

                Row {
                    x: visual.u(14)
                    y: visual.u(10)
                    spacing: visual.u(6)

                    I {
                        text: "devices"
                        size: 14
                    }
                    Label {
                        text: "Winlestia Link"
                        size: 11
                        secondary: true
                        wrapMode: Text.NoWrap
                    }
                }
                I {
                    x: parent.width - visual.u(28)
                    y: visual.u(10)
                    text: "close"
                    size: 14
                }
                Rectangle {
                    x: visual.u(14)
                    y: visual.u(36)
                    width: visual.u(34)
                    height: width
                    radius: width / 2
                    color: Colours.palette.m3primaryContainer

                    I {
                        anchors.centerIn: parent
                        text: link.done ? "check" : "smartphone"
                        size: 20
                        color: Colours.palette.m3onPrimaryContainer
                    }
                }
                Label {
                    x: visual.u(56)
                    y: visual.u(44)
                    text: link.done ? qsTr("Photo reçue") : qsTr("Réception en cours")
                    size: 13
                    bold: true
                    wrapMode: Text.NoWrap
                }
                Rectangle {
                    x: visual.u(14)
                    y: visual.u(80)
                    width: parent.width - visual.u(28)
                    height: visual.u(86)
                    radius: visual.u(10)
                    color: Qt.alpha(Colours.palette.m3onSurface, 0.08)
                }
            }
            Photo {
                x: visual.u(38) + (visual.u(200) - visual.u(38)) * link.go
                y: visual.u(50) + (visual.u(116) - visual.u(50)) * link.go - visual.u(46) * Math.sin(link.go * Math.PI)
                width: visual.u(41) + (visual.u(166) - visual.u(41)) * link.go
                height: visual.u(81) + (visual.u(86) - visual.u(81)) * link.go
                atY: 0.3
                border.width: visual.u(2)
                border.color: Colours.palette.m3primary
            }
        }
    }

    // Les compagnons qui dépassent du bord du dock, avec les vraies planches.
    Component {
        id: companions

        Item {
            id: troop

            readonly property var link: typeof Compagnons === "undefined" ? null : Compagnons
            readonly property var mine: Array.from(link?.activeKeys ?? [])
            readonly property var keys: mine.concat(["claude", "codex", "opencode"]).filter((k, i, all) => all.indexOf(k) === i)
                .slice(0, 3)

            Repeater {
                model: troop.keys

                Item {
                    required property string modelData
                    required property int index
                    readonly property real rise: visual.part(index * 0.2, 0.5 + index * 0.2)

                    x: visual.u(78 + index * 88)
                    y: visual.u(170) - height
                    width: visual.u(72)
                    height: visual.u(54)
                    clip: true

                    // La planche est dessinée à 8 pixels par point : 12 poses de 36 points.
                    Image {
                        y: parent.height * (1 - parent.rise)
                        width: parent.width
                        height: parent.height
                        source: Qt.resolvedUrl("../../assets/compagnons/" + parent.modelData + ".png")
                        sourceClipRect: Qt.rect(0, 8 * 36, 288, 8 * 27)
                        smooth: false
                    }
                }
            }
            Pane {
                anchors.horizontalCenter: parent.horizontalCenter
                y: visual.u(170)
                width: apps.width + visual.u(24)
                height: visual.u(58)
                radius: visual.u(20)
                strength: 0.95

                Row {
                    id: apps

                    anchors.centerIn: parent
                    spacing: visual.u(8)

                    Repeater {
                        model: ["grid_view", "delete", "folder", "search", "language", "music_note", "chat"]

                        Tile {
                            required property string modelData

                            icon: modelData
                            side: 38
                        }
                    }
                }
            }
            Row {
                anchors.horizontalCenter: parent.horizontalCenter
                y: visual.u(30)
                spacing: visual.u(16)

                Repeater {
                    model: troop.keys

                    Pane {
                        required property string modelData

                        width: visual.u(48)
                        height: width
                        radius: visual.u(14)
                        strength: 0.95

                        Image {
                            anchors.centerIn: parent
                            width: visual.u(28)
                            height: width
                            sourceSize: Qt.size(64, 64)
                            source: Qt.resolvedUrl("../../assets/marques/" + parent.modelData + ".svg")
                        }
                    }
                }
            }
        }
    }

    Component {
        id: lock

        Item {
            Column {
                anchors.centerIn: parent
                spacing: visual.u(10)

                StyledText {
                    anchors.horizontalCenter: parent.horizontalCenter
                    text: "12:34"
                    font.pointSize: visual.u(64) * 0.75
                    font.weight: Font.Bold
                    color: Colours.palette.m3onSurface
                }
                Label {
                    anchors.horizontalCenter: parent.horizontalCenter
                    text: new Date().toLocaleDateString(Qt.locale(Bridge.language || "en"), "dddd d MMMM")
                    wrapMode: Text.NoWrap
                }
                Pane {
                    anchors.horizontalCenter: parent.horizontalCenter
                    width: visual.u(248)
                    height: visual.u(46)
                    radius: height / 2
                    strength: 0.95

                    Row {
                        anchors.centerIn: parent
                        spacing: visual.u(10)

                        I {
                            text: visual.t > 0.92 ? "lock_open" : "lock"
                        }
                        Label {
                            anchors.verticalCenter: parent.verticalCenter
                            text: visual.t < 0.15 || visual.t === 1 ?
                                qsTr("Mot de passe") : "••••••".slice(0, Math.ceil(visual.part(0.15, 0.85) * 6))
                            wrapMode: Text.NoWrap
                        }
                    }
                }
            }
        }
    }

    // Winlestia Fichiers : onglets, volet de gauche, dossiers.
    Component {
        id: files

        Item {
            Pane {
                anchors.centerIn: parent
                anchors.verticalCenterOffset: visual.u(16 * (1 - visual.part(0, 0.3)))
                width: visual.u(352)
                height: visual.u(212)
                radius: visual.u(16)
                strength: 0.97

                Row {
                    x: visual.u(12)
                    y: visual.u(9)
                    spacing: visual.u(6)

                    Repeater {
                        model: [qsTr("Accueil"), qsTr("Documents")]

                        Rectangle {
                            required property string modelData
                            required property int index

                            width: visual.u(96)
                            height: visual.u(24)
                            radius: visual.u(8)
                            color: Qt.alpha(Colours.palette.m3onSurface, index === 0 ? 0.14 : 0.05)

                            Label {
                                anchors.centerIn: parent
                                text: parent.modelData
                                size: 11
                                wrapMode: Text.NoWrap
                            }
                        }
                    }
                    I {
                        anchors.verticalCenter: parent.verticalCenter
                        text: "add"
                        size: 16
                    }
                }
                Column {
                    x: visual.u(14)
                    y: visual.u(48)
                    spacing: visual.u(10)

                    Repeater {
                        model: ["home", "download", "description", "image", "music_note"]

                        Row {
                            required property string modelData

                            spacing: visual.u(8)

                            I {
                                text: parent.modelData
                                size: 16
                                color: Colours.palette.m3primary
                            }
                            Rectangle {
                                anchors.verticalCenter: parent.verticalCenter
                                width: visual.u(46)
                                height: visual.u(5)
                                radius: height / 2
                                color: Qt.alpha(Colours.palette.m3onSurface, 0.3)
                            }
                        }
                    }
                }
                Grid {
                    x: visual.u(108)
                    y: visual.u(46)
                    columns: 4
                    spacing: visual.u(8)

                    Repeater {
                        model: 8

                        Rectangle {
                            required property int index

                            width: visual.u(52)
                            height: visual.u(70)
                            radius: visual.u(10)
                            color: visual.t > 0.3 && index === Math.round(visual.part(0.35, 0.95) * 5)
                                ? Qt.alpha(Colours.palette.m3primary, 0.25) : "transparent"

                            I {
                                anchors.horizontalCenter: parent.horizontalCenter
                                y: visual.u(8)
                                text: parent.index < 5 ? "folder" : "draft"
                                size: 34
                                fill: 1
                                color: parent.index < 5 ? Colours.palette.m3primary : Colours.palette.m3onSurfaceVariant
                            }
                            Rectangle {
                                anchors.horizontalCenter: parent.horizontalCenter
                                y: visual.u(52)
                                width: visual.u(34)
                                height: visual.u(5)
                                radius: height / 2
                                color: Qt.alpha(Colours.palette.m3onSurface, 0.3)
                            }
                        }
                    }
                }
            }
        }
    }

    // Des Winjets posés sur le bureau ; l'un d'eux se déplace.
    Component {
        id: desktop

        Item {
            Vignette {
                x: visual.u(30)
                y: visual.u(30)
                width: visual.u(130)
                height: visual.u(92)
                radius: visual.u(16)
                kind: "horloge"
            }
            Vignette {
                x: visual.u(172)
                y: visual.u(30)
                width: visual.u(92)
                height: visual.u(92)
                radius: visual.u(16)
                kind: "meteo"
            }
            Vignette {
                x: visual.u(30 + 226 * visual.part(0.2, 0.8))
                y: visual.u(134 - 40 * visual.part(0.2, 0.8))
                width: visual.u(116)
                height: visual.u(64)
                radius: visual.u(16)
                kind: "lecteur"
                lit: visual.t > 0.15 && visual.t < 0.85
            }
            Pane {
                anchors.horizontalCenter: parent.horizontalCenter
                y: visual.u(208)
                width: dockRow.width + visual.u(14)
                height: visual.u(36)
                radius: visual.u(14)

                Row {
                    id: dockRow

                    anchors.centerIn: parent
                    spacing: visual.u(6)

                    Repeater {
                        model: ["grid_view", "folder", "language", "music_note", "chat"]

                        Tile {
                            required property string modelData

                            icon: modelData
                            side: 26
                        }
                    }
                }
            }
        }
    }
}
