import qs.components
import qs.components.controls
import qs.services
import qs.config
import qs.utils
import Caelestia.Services
import QtQuick
import QtQuick.Shapes

Item {
    id: root

    property real playerProgress: {
        const active = Players.active;
        return active?.lengthKnown && active?.length ? active.position / active.length : 0;
    }

    // Reconnaissance musicale (état poussé par le backend) : rien ne s'anime ni ne s'affiche tant qu'aucune écoute n'a été demandée.
    readonly property var music: Bridge.music ?? ({})
    readonly property string musicState: music.state ?? "idle"
    readonly property bool musicBusy: musicState === "listening" || musicState === "recognizing"
    readonly property var musicTrack: musicState === "result" ? (music.track ?? null) : null
    // Second rempart après le moteur : seules les adresses https:// atteignent Image ou le navigateur.
    function safeUrl(url) { return typeof url === "string" && url.startsWith("https://") && url.length > 8
        && "/\\".indexOf(url[8]) < 0 ? url : ""; }
    readonly property var musicHistory: (music.history ?? []).slice(musicTrack ? 1 : 0, (musicTrack ? 1 : 0) + 3)
    property bool musicHidden: false
    readonly property bool musicShown: (music.enabled ?? false) && musicState !== "idle" && !musicHidden

    onMusicStateChanged: if (musicBusy)
        musicHidden = false

    anchors.top: parent.top
    anchors.bottom: parent.bottom
    implicitWidth: Config.dashboard.sizes.mediaWidth

    // Avance normale de la lecture : sans animation ; seul un saut (>= 4 %) à l'écran est animé.
    Behavior on playerProgress {
        id: progressSlide

        enabled: (Bridge.window?.visible ?? false) && Bridge.window.pageMode === "dashboard"
            && Bridge.window.dashboardTab === 0 && Math.abs(progressSlide.targetValue - root.playerProgress) >= 0.04

        Anim {
            duration: Appearance.anim.durations.large
        }
    }

    Timer {
        running: (Bridge.window?.visible ?? false) && Bridge.window.pageMode === "dashboard" && Bridge.window.dashboardTab === 0
            && (Players.active?.isPlaying ?? false)
        interval: Config.dashboard.mediaUpdateInterval
        triggeredOnStart: true
        repeat: true
        onTriggered: Players.active?.positionChanged()
    }

    ServiceRef {
        service: Audio.beatTracker
    }

    Shape {
        preferredRendererType: Shape.CurveRenderer

        ShapePath {
            fillColor: "transparent"
            strokeColor: Colours.layer(Colours.palette.m3surfaceContainerHigh, 2)
            strokeWidth: Config.dashboard.sizes.mediaProgressThickness
            capStyle: Appearance.rounding.scale === 0 ? ShapePath.SquareCap : ShapePath.RoundCap

            PathAngleArc {
                centerX: cover.x + cover.width / 2
                centerY: cover.y + cover.height / 2
                radiusX: (cover.width + Config.dashboard.sizes.mediaProgressThickness) / 2 + Appearance.spacing.small
                radiusY: (cover.height + Config.dashboard.sizes.mediaProgressThickness) / 2 + Appearance.spacing.small
                startAngle: -90 - Config.dashboard.sizes.mediaProgressSweep / 2
                sweepAngle: Config.dashboard.sizes.mediaProgressSweep
            }

            Behavior on strokeColor {
                CAnim {}
            }
        }

        ShapePath {
            fillColor: "transparent"
            strokeColor: Colours.palette.m3primary
            strokeWidth: Config.dashboard.sizes.mediaProgressThickness
            capStyle: Appearance.rounding.scale === 0 ? ShapePath.SquareCap : ShapePath.RoundCap

            PathAngleArc {
                centerX: cover.x + cover.width / 2
                centerY: cover.y + cover.height / 2
                radiusX: (cover.width + Config.dashboard.sizes.mediaProgressThickness) / 2 + Appearance.spacing.small
                radiusY: (cover.height + Config.dashboard.sizes.mediaProgressThickness) / 2 + Appearance.spacing.small
                startAngle: -90 - Config.dashboard.sizes.mediaProgressSweep / 2
                sweepAngle: Config.dashboard.sizes.mediaProgressSweep * root.playerProgress
            }

            Behavior on strokeColor {
                CAnim {}
            }
        }
    }

    StyledClippingRect {
        id: cover

        anchors.top: parent.top
        anchors.left: parent.left
        anchors.right: parent.right
        anchors.margins: Appearance.padding.large + Config.dashboard.sizes.mediaProgressThickness + Appearance.spacing.small

        implicitHeight: width
        color: Colours.tPalette.m3surfaceContainerHigh
        radius: Infinity

        MaterialIcon {
            anchors.centerIn: parent

            grade: 200
            text: "art_track"
            color: Colours.palette.m3onSurfaceVariant
            font.pointSize: (parent.width * 0.4) || 1
        }

        Image {
            id: image

            anchors.fill: parent

            source: Players.active?.trackArtUrl ?? ""
            asynchronous: true
            fillMode: Image.PreserveAspectCrop
            sourceSize.width: width
            sourceSize.height: height
        }
    }

    StyledText {
        id: title

        anchors.top: cover.bottom
        anchors.horizontalCenter: parent.horizontalCenter
        anchors.topMargin: Appearance.spacing.normal

        animate: true
        horizontalAlignment: Text.AlignHCenter
        text: Players.active ? (Players.active.trackTitle || qsTr("Unknown title")) : qsTr("No media playing")
        color: Colours.palette.m3onSurface
        font.pointSize: Appearance.font.size.normal
        font.weight: 600

        width: parent.implicitWidth - Appearance.padding.large * 2
        elide: Text.ElideRight
    }

    FontMetrics {
        id: albumFm
        font: album.font
    }

    StyledText {
        id: album

        anchors.top: title.bottom
        anchors.horizontalCenter: parent.horizontalCenter
        anchors.topMargin: visible ? Appearance.spacing.small : 0

        visible: !!Players.active
        height: visible ? albumFm.height : 0
        animate: true
        horizontalAlignment: Text.AlignHCenter
        text: (Players.active?.trackAlbum ?? "") || qsTr("Unknown album")
        color: Colours.palette.m3onSurfaceVariant
        font.pointSize: Appearance.font.size.small

        width: parent.implicitWidth - Appearance.padding.large * 2
        elide: Text.ElideRight
    }

    FontMetrics {
        id: artistFm
        font: artist.font
    }

    StyledText {
        id: artist

        anchors.top: album.bottom
        anchors.horizontalCenter: parent.horizontalCenter
        anchors.topMargin: visible ? Appearance.spacing.small : 0

        visible: !!Players.active
        height: visible ? artistFm.height : 0
        animate: true
        horizontalAlignment: Text.AlignHCenter
        text: (Players.active?.trackArtist ?? "") || qsTr("Unknown artist")
        color: Colours.palette.m3onSurfaceVariant

        width: parent.implicitWidth - Appearance.padding.large * 2
        elide: Text.ElideRight
    }

    Row {
        id: controls

        anchors.top: artist.bottom
        anchors.horizontalCenter: parent.horizontalCenter
        anchors.topMargin: Appearance.spacing.smaller

        spacing: Appearance.spacing.small

        Control {
            icon: "skip_previous"
            canUse: Players.active?.canGoPrevious ?? false

            function onClicked(): void {
                Players.active?.previous();
            }
        }

        Control {
            icon: Players.active?.isPlaying ? "pause" : "play_arrow"
            canUse: Players.active?.canTogglePlaying ?? false
            emphasis: true

            function onClicked(): void {
                Players.active?.togglePlaying();
            }
        }

        Control {
            icon: "skip_next"
            canUse: Players.active?.canGoNext ?? false

            function onClicked(): void {
                Players.active?.next();
            }
        }

        Item {
            visible: root.music.enabled ?? false
            implicitWidth: recognize.implicitWidth
            implicitHeight: recognize.implicitHeight

            CircularIndicator {
                anchors.centerIn: parent
                implicitSize: parent.width + Appearance.padding.small
                strokeWidth: Appearance.padding.small * 0.5
                bgColour: "transparent"
                running: root.musicBusy
            }

            Control {
                id: recognize

                icon: root.musicBusy ? "stop" : "graphic_eq"
                canUse: true
                active: root.musicBusy

                function onClicked(): void {
                    Bridge.action("musicRecognize", {});
                }
            }
        }
    }

    Column {
        id: musicPanel

        anchors.top: controls.bottom
        anchors.left: parent.left
        anchors.right: parent.right
        anchors.topMargin: Appearance.spacing.normal
        anchors.leftMargin: Appearance.padding.large
        anchors.rightMargin: Appearance.padding.large

        spacing: Appearance.spacing.small
        opacity: root.musicShown ? 1 : 0
        visible: opacity > 0

        Behavior on opacity {
            Anim {}
        }

        Item {
            width: parent.width
            height: Math.max(status.implicitHeight, dismiss.implicitHeight)

            StyledText {
                id: status

                anchors.left: parent.left
                anchors.right: dismiss.left
                anchors.verticalCenter: parent.verticalCenter

                text: root.musicTrack ? qsTr("Reconnu") : (root.music.message ?? "")
                color: root.musicState === "error" ? Colours.palette.m3error : Colours.palette.m3outlineText
                font.pointSize: Appearance.font.size.small
                elide: Text.ElideRight
            }

            Control {
                id: dismiss

                anchors.right: parent.right
                anchors.verticalCenter: parent.verticalCenter
                visible: !root.musicBusy
                icon: "close"
                canUse: true
                small: true

                function onClicked(): void {
                    root.musicHidden = true;
                }
            }
        }

        Row {
            visible: !!root.musicTrack
            width: parent.width
            spacing: Appearance.spacing.small

            StyledClippingRect {
                id: found

                implicitWidth: Appearance.font.size.normal * 4
                implicitHeight: implicitWidth
                color: Colours.tPalette.m3surfaceContainerHigh
                radius: Appearance.rounding.small

                MaterialIcon {
                    anchors.centerIn: parent
                    text: "music_note"
                    color: Colours.palette.m3onSurfaceVariant
                }

                Image {
                    anchors.fill: parent
                    source: root.safeUrl(root.musicTrack?.cover)
                    asynchronous: true
                    fillMode: Image.PreserveAspectCrop
                    sourceSize.width: width
                    sourceSize.height: height
                }
            }

            Column {
                width: parent.width - found.width - parent.spacing
                anchors.verticalCenter: parent.verticalCenter

                StyledText {
                    width: parent.width
                    text: root.musicTrack?.title ?? ""
                    color: Colours.palette.m3primary
                    elide: Text.ElideRight
                }

                StyledText {
                    width: parent.width
                    text: root.musicTrack?.artist ?? ""
                    color: Colours.palette.m3secondary
                    font.pointSize: Appearance.font.size.small
                    elide: Text.ElideRight
                }
            }
        }

        Flow {
            visible: !!root.musicTrack
            width: parent.width
            spacing: Appearance.spacing.small

            LinkChip {
                label: root.musicTrack?.service === "audd" ? qsTr("Fiche") : "Shazam"
                url: root.musicTrack?.link ?? ""
            }

            LinkChip {
                label: "YouTube"
                url: root.musicTrack?.youtube ?? ""
            }

            LinkChip {
                label: "Spotify"
                url: root.musicTrack?.spotify ?? ""
            }
        }

        StyledText {
            visible: root.musicHistory.length > 0
            text: qsTr("Récemment")
            color: Colours.palette.m3outlineText
            font.pointSize: Appearance.font.size.smaller
        }

        Repeater {
            model: root.musicHistory

            StyledRect {
                id: past

                required property var modelData

                width: musicPanel.width
                implicitHeight: pastText.implicitHeight + Appearance.padding.small
                radius: Appearance.rounding.small

                StateLayer {
                    radius: Appearance.rounding.small

                    function onClicked(): void {
                        if (root.safeUrl(past.modelData.link)) Qt.openUrlExternally(past.modelData.link);
                    }
                }

                StyledText {
                    id: pastText

                    anchors.left: parent.left
                    anchors.right: parent.right
                    anchors.verticalCenter: parent.verticalCenter
                    anchors.leftMargin: Appearance.padding.small
                    anchors.rightMargin: Appearance.padding.small

                    text: past.modelData.artist ? past.modelData.title + " · " + past.modelData.artist : past.modelData.title
                    color: Colours.palette.m3onSurfaceVariant
                    font.pointSize: Appearance.font.size.small
                    elide: Text.ElideRight
                }
            }
        }
    }

    AudioBars {
        id: visualizer

        anchors.bottom: parent.bottom
        anchors.left: parent.left
        anchors.right: parent.right
        anchors.leftMargin: Appearance.padding.large * 2
        anchors.rightMargin: Appearance.padding.large * 2
        anchors.bottomMargin: Appearance.padding.large
    }

    AnimatedImage {
        id: bongocat

        anchors.top: controls.bottom
        anchors.bottom: visualizer.shown ? visualizer.top : parent.bottom
        anchors.left: parent.left
        anchors.right: parent.right
        anchors.topMargin: Appearance.spacing.small
        anchors.bottomMargin: Appearance.padding.large
        anchors.margins: Appearance.padding.large * 2

        visible: !root.musicShown
        playing: visible && !Appearance.reducedEffects && (Bridge.window?.visible ?? false)
            && Bridge.window.pageMode === "dashboard" && Bridge.window.dashboardTab === 0
            && (Players.active?.isPlaying ?? false)
        speed: Audio.beatTracker.bpm / 300
        source: Paths.absolutePath(Config.paths.mediaGif)
        asynchronous: true
        fillMode: AnimatedImage.PreserveAspectFit
    }

    component Control: StyledRect {
        id: control

        required property string icon
        required property bool canUse
        property bool active: false
        property bool small: false
        property bool emphasis: false
        color: emphasis && canUse ? Qt.alpha(Colours.palette.m3primary, 0.2) : "transparent"
        radius: Appearance.rounding.full
        function onClicked(): void {
        }

        implicitWidth: Math.max(icon.implicitHeight, icon.implicitHeight) + Appearance.padding.small
        implicitHeight: implicitWidth

        StateLayer {
            disabled: !control.canUse
            radius: Appearance.rounding.full

            function onClicked(): void {
                control.onClicked();
            }
        }

        MaterialIcon {
            id: icon

            anchors.centerIn: parent
            anchors.verticalCenterOffset: font.pointSize * 0.05

            animate: true
            fill: 1
            text: control.icon
            color: control.active ? Colours.palette.m3primary : control.canUse ? Colours.palette.m3onSurface : Colours.palette.m3outline
            font.pointSize: control.small ? Appearance.font.size.normal : Appearance.font.size.large
        }
    }

    // Lien du morceau reconnu, ouvert dans le navigateur par défaut.
    component LinkChip: StyledRect {
        id: chip

        required property string label
        required property string url

        visible: url.length > 0
        implicitWidth: chipText.implicitWidth + Appearance.padding.normal * 2
        implicitHeight: chipText.implicitHeight + Appearance.padding.small * 2
        radius: Appearance.rounding.full
        color: Colours.tPalette.m3surfaceContainerHigh

        StateLayer {
            radius: Appearance.rounding.full

            function onClicked(): void {
                if (root.safeUrl(chip.url)) Qt.openUrlExternally(chip.url);
            }
        }

        StyledText {
            id: chipText

            anchors.centerIn: parent
            text: chip.label
            color: Colours.palette.m3primary
            font.pointSize: Appearance.font.size.small
        }
    }
}
