// Les compagnons IA cachés derrière le dock ouvert : une petite tête et deux mains par application suivie, sa bulle de quota au survol.
// Un clic fait sortir le personnage en entier ; un second ouvre son application. Il se recache quand la souris s'en va.
// Fenêtre à part, posée sur le bord haut du dock ; elle n'existe à l'écran que pendant que le dock est ouvert.
import QtQuick
import QtQuick.Controls as C
import QtQuick.Window
import qs.components
import qs.config
import qs.services
import "CompagnonsPlace.js" as Place

Window {
    id: root

    required property var dock
    // Boutons visibles au-dessus desquels la troupe se centre, et bouton de repli quand aucun n'est affiché.
    property var anchors: []
    property Item fallback: null
    signal menuRequested(var bot, real x, real y)

    readonly property var link: typeof Compagnons === "undefined" ? null : Compagnons
    readonly property var bots: Array.from(link?.bots ?? [])
    // Le nombre et l'ordre seuls recréent les personnages : un changement d'état garde son animation.
    readonly property string keys: bots.map(b => b.key).join(" ")
    readonly property bool open: dock.visible && (dock.shown || dock.pinned) && dock.ready && bots.length > 0
    // Tailles proportionnelles à l'écran (dock.sz). La planche est agrandie huit fois puis réduite à la taille exacte :
    // au quart de pixel près, chaque image tombe sur des pixels entiers et les traits gardent la même épaisseur.
    function dot(value) {
        const k = Screen.devicePixelRatio;
        return Math.max(1, Math.round(dock.sz(value) / 50 * k * 4) / 4) / k;
    }
    function snap(value) {
        return Math.round(value * Screen.devicePixelRatio) / Screen.devicePixelRatio;
    }
    readonly property real cell: dot(100)
    readonly property real size: cell * 36
    // Caché, il est dessiné plus petit.
    readonly property real fine: dot(75)
    readonly property real nook: fine * 39
    readonly property real peekHeight: Math.ceil(fine * 27)
    // Le compagnon sorti de sa cachette, et ceux qui y retournent encore.
    property string selected: ""
    readonly property bool grown: selected !== "" || settling.running
    readonly property real span: nook * bots.length + (selected !== "" ? pitch - nook : 0)
    property string hovered: ""
    readonly property real pitch: cell * 33
    readonly property real jump: cell * 6
    readonly property real middle: {
        const items = anchors.length > 0 ? anchors : fallback ? [fallback] : [];
        if (items.length === 0)
            return width / 2;
        const first = items[0], last = items[items.length - 1];
        return (leftOf(first) + leftOf(last) + last.width) / 2;
    }
    // Chaque position lue ici est suivie : mapToItem gardait celle d'avant quand le dock changeait de largeur.
    function leftOf(item) {
        let left = 0;
        for (let it = item; it; it = it.parent)
            left += it.x;
        return left;
    }

    transientParent: null
    title: "Winlestia – Compagnons"
    color: "transparent"
    flags: (Bridge.preview ? Qt.Window : Qt.Tool) | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint
        | Qt.WindowDoesNotAcceptFocus
    width: Math.max(1, Math.round(nook * bots.length + pitch - nook + cell * 4))
    height: Math.round(size + jump)
    // -1 : automatique, au-dessus des boutons d’`anchors`. Sinon la place choisie dans les réglages, qui ne bouge pas quand un
    // compagnon sort de sa cachette.
    readonly property real place: link?.position ?? -1
    x: Math.round(dock.x + (place < 0 ? Math.max(dock.sz(20) + span / 2, middle)
        : (dock.width - dock.visualWidth) / 2 + Place.centre(place, dock.visualWidth, nook * bots.length, dock.sz(20))) - width / 2)
    y: dock.y - height + cell
    visible: open || lingering
    // Le temps de redescendre derrière le dock.
    property bool lingering: false
    onOpenChanged: {
        lingering = !open && !dock.reduced && dock.visible;
        if (lingering)
            leave.restart();
        if (!open)
            selected = "";
    }
    onSelectedChanged: {
        settling.restart();
        if (selected !== "" && hovered === "")
            away.restart();
        else
            away.stop();
    }
    onHoveredChanged: hovered === "" ? away.restart() : away.stop()
    Timer {
        id: settling
        interval: 320
    }
    Timer {
        id: away
        interval: 1400
        onTriggered: {
            if (root.dock.menuOpen)
                restart();
            else
                root.selected = "";
        }
    }
    Timer {
        id: leave
        interval: 260
        onTriggered: root.lingering = false
    }

    function activate(key) {
        if (selected === key) {
            link.open(key);
            selected = "";
        } else {
            selected = key;
        }
    }
    // Hors des têtes, la fenêtre laisse passer la souris : seule la zone dessinée existe pour Windows.
    readonly property rect zone: grown ? Qt.rect(0, 0, width, height) :
        Qt.rect(Math.floor((width - span) / 2), Math.floor(height - peekHeight),
        Math.ceil(span), Math.ceil(peekHeight))
    onZoneChanged: Qt.callLater(reportZone)
    onVisibleChanged: Qt.callLater(reportZone)
    function reportZone() {
        if (link)
            link.setZone(root, zone.x, zone.y, zone.width, zone.height);
    }
    function reportPlaces() {
        if (!link)
            return;
        const places = {};
        bots.forEach((b, i) => places[b.key] = [x + width / 2 + nook * (i + .5 - bots.length / 2), y + height]);
        link.setPlaces(places);
    }
    onKeysChanged: {
        selected = "";
        Qt.callLater(reportPlaces);
    }
    onXChanged: Qt.callLater(reportPlaces)
    onYChanged: Qt.callLater(reportPlaces)

    Repeater {
        model: root.keys === "" ? [] : root.keys.split(" ")

        Item {
            id: pal

            required property string modelData
            required property int index
            readonly property var bot: root.bots.find(b => b.key === modelData) ?? ({})
            readonly property bool out: root.open && root.selected === modelData
            // question | done | work | sleep | calm
            readonly property string mood: bot.status === "question" ? "question" : bot.status === "fini" ? "done"
                : bot.empty ? "sleep" : bot.status === "travail" ? "work" : bot.open ? "calm" : "sleep"
            readonly property var frames: hover.hovered && (mood === "calm" || mood === "sleep") ? [8, 9]
                : ({
                        question: [6, 7],
                        done: [8, 9],
                        work: [2, 3, 4, 5],
                        sleep: [10, 11],
                        calm: [0]
                    })[mood]
            property int step: 0
            property bool blink: false
            readonly property string stateText: mood === "question" ? qsTr("Attend ta réponse") : mood === "done" ? qsTr("A terminé")
                : bot.empty ? qsTr("Quota épuisé") : mood === "work" ? qsTr("Travaille") : mood === "calm" ? qsTr("Disponible")
                : qsTr("Application fermée")

            // Rangées de la tête visibles au-dessus du dock : il dort au ras du bord, se redresse pour appeler ou quand on le survole.
            // L'écran d'Antigravity est dessiné deux rangées plus bas que les autres.
            readonly property int seen: (mood === "question" || mood === "done" || hover.hovered ? 22 :
                mood === "sleep" ? 16 : mood === "work" ? 19 : 18)
                + (modelData === "antigravity" ? 2 : 0)
            readonly property real headTop: out ? root.jump : height - root.fine * (seen + 1)
            readonly property int current: blink ? 1 : frames[step % frames.length]

            x: (root.width - root.span) / 2 + root.nook * index
                + (root.selected !== "" && root.keys.split(" ").indexOf(root.selected) < index ? root.pitch - root.nook : 0)
            width: out ? root.pitch : root.nook
            Behavior on x {
                enabled: !root.dock.reduced && root.open
                NumberAnimation {
                    duration: Appearance.anim.durations.small
                    easing.type: Easing.BezierSpline
                    easing.bezierCurve: Appearance.anim.curves.expressiveEffects
                }
            }
            Behavior on width {
                enabled: !root.dock.reduced && root.open
                NumberAnimation {
                    duration: Appearance.anim.durations.small
                    easing.type: Easing.BezierSpline
                    easing.bezierCurve: Appearance.anim.curves.expressiveEffects
                }
            }
            height: root.height
            clip: true
            objectName: "compagnon_" + modelData
            activeFocusOnTab: true
            Accessible.role: Accessible.Button
            Accessible.name: (bot.name ?? "") + " · " + stateText
            Accessible.onPressAction: root.activate(modelData)
            onFramesChanged: step = 0

            // Image par image, seulement quand il a quelque chose à dire et que le dock est ouvert.
            Timer {
                interval: pal.mood === "sleep" && !hover.hovered ? 1100 : 170
                repeat: true
                running: root.open && !root.dock.reduced && pal.frames.length > 1 &&
                    !(root.dock.pinned && pal.mood === "sleep" && !hover.hovered)
                onTriggered: pal.step = (pal.step + 1) % pal.frames.length
            }
            // Un clin d'œil de temps en temps ; jamais sur un dock fixe, qui reste affiché en permanence.
            Timer {
                interval: pal.blink ? 140 : 2600 + pal.index * 730
                repeat: true
                running: root.open && !root.dock.reduced && !root.dock.pinned && pal.mood === "calm" && !hover.hovered
                onTriggered: pal.blink = !pal.blink
                onRunningChanged: pal.blink = false
            }

            // Caché : la tête dépasse, les mains tiennent le bord. Il monte à l'ouverture du dock, l'un après l'autre.
            Item {
                id: nook

                property bool up: false
                readonly property bool wanted: root.open && !pal.out
                property real rise: up ? pal.seen : -4
                width: root.fine * 36
                height: root.peekHeight
                anchors.bottom: parent.bottom
                x: root.snap((pal.width - width) / 2)
                clip: true
                visible: rise > -4
                opacity: root.dock.reduced ? root.dock.fade : 1
                Component.onCompleted: up = wanted
                onWantedChanged: wanted && !root.dock.reduced ? enter.restart() : (enter.stop(), up = wanted)
                Timer {
                    id: enter
                    interval: root.selected === "" && !settling.running ? 90 + pal.index * 55 : 150
                    onTriggered: nook.up = nook.wanted
                }
                Behavior on rise {
                    enabled: !root.dock.reduced
                    NumberAnimation {
                        duration: nook.up ? Appearance.anim.durations.small * 1.3 : Appearance.anim.durations.small * 0.6
                        easing.type: Easing.BezierSpline
                        easing.bezierCurve: nook.up ? Appearance.anim.curves.expressiveFastSpatial : Appearance.anim.curves.emphasizedAccel
                    }
                }

                Repeater {
                    // Tête puis mains : rangée de départ et hauteur dans la planche.
                    model: [[36, 36], [72, 16]]
                    Item {
                        required property var modelData
                        required property int index
                        width: nook.width
                        height: root.fine * modelData[1]
                        clip: true
                        y: nook.height - root.snap(root.fine * (1 + (index === 0 ? nook.rise : Math.min(16, nook.rise + 4))))
                        Image {
                            x: -nook.width * pal.current
                            y: -root.fine * modelData[0]
                            width: nook.width * 12
                            height: root.fine * 88
                            sourceSize.width: Math.round(width * Screen.devicePixelRatio)
                            source: Qt.resolvedUrl("../assets/compagnons/" + pal.modelData + ".png")
                        }
                    }
                }
            }
            Item {
                id: body

                width: root.size
                height: root.size
                x: root.snap((pal.width - width) / 2)
                property real rise: 0
                y: root.jump + root.snap((1 - rise) * root.size - (hover.hovered ? root.cell * 2 : 0))
                opacity: root.dock.reduced ? root.dock.fade : 1

                states: State {
                    name: "up"
                    when: pal.out
                    PropertyChanges {
                        body.rise: 1
                    }
                }
                transitions: [
                    Transition {
                        to: "up"
                        enabled: !root.dock.reduced
                        SequentialAnimation {
                            PauseAnimation {
                                duration: Appearance.anim.durations.small * 0.45
                            }
                            NumberAnimation {
                                property: "rise"
                                duration: Appearance.anim.durations.normal * 0.95
                                easing.type: Easing.BezierSpline
                                easing.bezierCurve: Appearance.anim.curves.expressiveFastSpatial
                            }
                        }
                    },
                    Transition {
                        from: "up"
                        enabled: !root.dock.reduced
                        NumberAnimation {
                            property: "rise"
                            duration: Appearance.anim.durations.small * 0.85
                            easing.type: Easing.BezierSpline
                            easing.bezierCurve: Appearance.anim.curves.emphasizedAccel
                        }
                    }
                ]

                Item {
                    anchors.fill: parent
                    clip: true
                    Image {
                        x: -root.size * pal.current
                        width: root.size * 12
                        height: root.cell * 88
                        sourceSize.width: Math.round(width * Screen.devicePixelRatio)
                        source: Qt.resolvedUrl("../assets/compagnons/" + pal.modelData + ".png")
                    }
                }
            }
            FocusRing {
                target: pal
            }
            HoverHandler {
                id: hover
                cursorShape: Qt.PointingHandCursor
                onHoveredChanged: if (hovered)
                    root.hovered = pal.modelData
                else if (root.hovered === pal.modelData)
                    root.hovered = ""
            }
            TapHandler {
                onTapped: root.activate(pal.modelData)
            }
            TapHandler {
                acceptedButtons: Qt.RightButton
                onTapped: root.menuRequested(pal.bot, root.x + pal.x + pal.width / 2, root.y + pal.headTop)
            }

            C.ToolTip {
                id: bubble

                popupType: C.Popup.Window
                visible: (hover.hovered || pal.activeFocus) && root.open && !root.dock.menuOpen
                delay: 120
                x: root.snap((pal.width - width) / 2)
                y: Math.round(pal.headTop - height - Appearance.spacing.small)
                padding: Appearance.padding.larger
                topPadding: Appearance.padding.normal
                background: GlassSurface {
                    radius: Appearance.rounding.normal
                    level: "menu"
                }
                contentItem: CompagnonFiche {
                    bot: pal.bot
                    mood: pal.mood
                    stateText: pal.stateText
                    shown: bubble.visible
                }
            }
        }
    }
}
