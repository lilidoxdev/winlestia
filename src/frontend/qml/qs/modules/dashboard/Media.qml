pragma ComponentBehavior: Bound

import qs.components
import qs.components.effects
import qs.components.controls
import qs.services
import qs.utils
import qs.config
import Caelestia.Services
import Quickshell
import Quickshell.Widgets
import Quickshell.Services.Mpris
import QtQuick
import QtQuick.Layouts
import QtQuick.Shapes
import "../../../lyrics"

Item {
    id: root

    required property PersistentProperties visibilities
    // Animations et timers ne tournent que lorsque cet onglet est réellement à l'écran.
    readonly property bool onScreen: (Bridge.window?.visible ?? false) && Bridge.window.pageMode === "dashboard"
        && Bridge.window.dashboardTab === 1
    readonly property bool spinning: onScreen && (Players.active?.isPlaying ?? false)
    // Paroles : elles remplacent le chat dans l'emplacement de droite (même géométrie) dès qu'un état les concerne.
    readonly property string lyricsPhase: Bridge.lyrics?.state ?? "idle"
    readonly property bool lyricsSlot: lyricsPhase !== "off" && lyricsPhase !== "idle"
    readonly property real restLevel: 0.05
    readonly property real restAlpha: 0.45

    property real playerProgress: {
        const active = Players.active;
        return active?.length ? active.position / active.length : 0;
    }

    function lengthStr(length: int): string {
        if (length < 0)
            return "-1:-1";

        const hours = Math.floor(length / 3600);
        const mins = Math.floor((length % 3600) / 60);
        const secs = Math.floor(length % 60).toString().padStart(2, "0");

        if (hours > 0)
            return `${hours}:${mins.toString().padStart(2, "0")}:${secs}`;
        return `${mins}:${secs}`;
    }

    // Taille fixe (la cellule du tableau de bord), jamais déduite des textes : un titre long ne doit rien élargir.
    readonly property int detailsWidth: Appearance.px(390)
    implicitWidth: Appearance.px(966)
    implicitHeight: Appearance.px(450)

    // Avance normale de la lecture : sans animation ; seul un saut (>= 4 %) à l'écran est animé.
    Behavior on playerProgress {
        id: progressSlide

        enabled: (Bridge.window?.visible ?? false) && Bridge.window.pageMode === "dashboard"
            && Bridge.window.dashboardTab === 1 && Math.abs(progressSlide.targetValue - root.playerProgress) >= 0.04

        Anim {
            duration: Appearance.anim.durations.large
        }
    }

    Timer {
        running: (Bridge.window?.visible ?? false) && Bridge.window.pageMode === "dashboard" && Bridge.window.dashboardTab === 1
            && (Players.active?.isPlaying ?? false)
        interval: Config.dashboard.mediaUpdateInterval
        triggeredOnStart: true
        repeat: true
        onTriggered: Players.active?.positionChanged()
    }

    // Capture cava / battements : seulement quand l'onglet est à l'écran et que l'animation du panneau est terminée.
    Loader {
        active: root.onScreen && Bridge.panelAnimating !== true

        sourceComponent: QtObject {
            readonly property ServiceRef cavaRef: ServiceRef {
                service: Audio.cava
            }
            readonly property ServiceRef beatRef: ServiceRef {
                service: Audio.beatTracker
            }
        }
    }

    Shape {
        id: visualiser

        readonly property real centerX: width / 2
        readonly property real centerY: height / 2
        readonly property real innerX: cover.implicitWidth / 2 + Appearance.spacing.small
        readonly property real innerY: cover.implicitHeight / 2 + Appearance.spacing.small

        anchors.fill: cover
        anchors.margins: -Config.dashboard.sizes.mediaVisualiserSize

        asynchronous: true
        preferredRendererType: Shape.CurveRenderer
        data: visualiserBars.instances
    }

    Variants {
        id: visualiserBars

        model: Array.from({
            length: Config.services.visualiserBars
        }, (_, i) => i)

        ShapePath {
            id: visualiserBar

            required property int modelData
            readonly property real value: Math.max(root.restLevel, Math.min(1, Audio.cava.values[modelData] ?? 0))

            readonly property real angle: modelData * 2 * Math.PI / Config.services.visualiserBars
            readonly property real magnitude: value * Config.dashboard.sizes.mediaVisualiserSize
            readonly property real cos: Math.cos(angle)
            readonly property real sin: Math.sin(angle)

            capStyle: Appearance.rounding.scale === 0 ? ShapePath.SquareCap : ShapePath.RoundCap
            strokeWidth: 360 / Config.services.visualiserBars - Appearance.spacing.small / 4
            // Une couronne de bâtonnets dont l'éclat suit le niveau ; au repos, un anneau de petits points.
            strokeColor: Qt.alpha(Colours.palette.m3primary, root.restAlpha + (1 - root.restAlpha) * value)

            startX: visualiser.centerX + (visualiser.innerX + strokeWidth / 2) * cos
            startY: visualiser.centerY + (visualiser.innerY + strokeWidth / 2) * sin

            PathLine {
                x: visualiser.centerX + (visualiser.innerX + visualiserBar.strokeWidth / 2 + visualiserBar.magnitude) * visualiserBar.cos
                y: visualiser.centerY + (visualiser.innerY + visualiserBar.strokeWidth / 2 + visualiserBar.magnitude) * visualiserBar.sin
            }
        }
    }

    StyledClippingRect {
        id: cover

        anchors.verticalCenter: parent.verticalCenter
        anchors.left: parent.left
        // Les trois colonnes forment un groupe centré dans le volet.
        anchors.leftMargin: Math.max(0, (root.width - root.implicitWidth) / 2) + Appearance.padding.large
            + Config.dashboard.sizes.mediaVisualiserSize

        implicitWidth: Config.dashboard.sizes.mediaCoverArtSize
        implicitHeight: Config.dashboard.sizes.mediaCoverArtSize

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
            RotationAnimator on rotation {
                from: 0
                to: 360
                duration: 16000
                loops: Animation.Infinite
                running: root.spinning && !Appearance.reducedEffects && !Appearance.reducedMotion
            }

            anchors.fill: parent

            source: Players.active?.trackArtUrl ?? ""
            asynchronous: true
            cache: true
            fillMode: Image.PreserveAspectCrop
            sourceSize.width: width
            sourceSize.height: height
            onStatusChanged: if (status === Image.Ready && Bridge.panelProfiling === true)
                Bridge.panelMark("media:first-data")
        }
    }

    ColumnLayout {
        id: details

        anchors.verticalCenter: parent.verticalCenter
        anchors.left: visualiser.right
        anchors.leftMargin: Appearance.spacing.normal

        width: root.detailsWidth
        spacing: Appearance.spacing.small

        StyledText {
            id: title

            Layout.preferredWidth: root.detailsWidth
            Layout.maximumWidth: root.detailsWidth
            // Deux lignes toujours réservées : les commandes ne bougent pas d'un titre à l'autre.
            Layout.preferredHeight: Math.ceil(titleMetrics.lineSpacing) * 2 + Appearance.spacing.small

            animate: true
            verticalAlignment: Text.AlignBottom
            horizontalAlignment: Text.AlignHCenter
            text: Players.active ? (Players.active.trackTitle || qsTr("Unknown title")) : qsTr("No media playing")
            color: Colours.palette.m3onSurface
            font.pointSize: Appearance.font.size.large * 1.15
            font.weight: Font.Bold
            elide: Text.ElideRight
            wrapMode: Text.Wrap
            maximumLineCount: 2

            FontMetrics {
                id: titleMetrics

                font: title.font
            }
        }

        StyledText {
            id: album

            Layout.preferredWidth: root.detailsWidth
            Layout.maximumWidth: root.detailsWidth

            animate: true
            horizontalAlignment: Text.AlignHCenter
            visible: !!Players.active
            text: Players.active?.trackAlbum || qsTr("Unknown album")
            color: Colours.palette.m3onSurfaceVariant
            font.pointSize: Appearance.font.size.normal
            elide: Text.ElideRight
            maximumLineCount: 1
        }

        StyledText {
            id: artist

            Layout.preferredWidth: root.detailsWidth
            Layout.maximumWidth: root.detailsWidth

            animate: true
            horizontalAlignment: Text.AlignHCenter
            text: (Players.active?.trackArtist ?? qsTr("Play some music for stuff to show up here!")) || qsTr("Unknown artist")
            color: Players.active ? Colours.palette.m3primary : Colours.palette.m3outlineText
            font.pointSize: Appearance.font.size.larger
            font.weight: Font.Medium
            elide: Text.ElideRight
            wrapMode: Text.Wrap
            maximumLineCount: Players.active ? 1 : 2
        }

        RowLayout {
            id: controls

            Layout.alignment: Qt.AlignHCenter
            Layout.topMargin: Appearance.spacing.large
            Layout.bottomMargin: Appearance.spacing.normal

            spacing: Appearance.spacing.normal

            PlayerControl {
                accessibleName: qsTr("Précédent")
                type: IconButton.Text
                icon: "skip_previous"
                font.pointSize: Math.round(Appearance.font.size.large * 2)
                disabled: !Players.active?.canGoPrevious
                onClicked: Players.active?.previous()
            }

            PlayerControl {
                accessibleName: Players.active?.isPlaying ? qsTr("Pause") : qsTr("Lecture")
                icon: Players.active?.isPlaying ? "pause" : "play_arrow"
                label.animate: true
                toggle: true
                padding: Appearance.padding.small / 2
                checked: Players.active?.isPlaying ?? false
                font.pointSize: Math.round(Appearance.font.size.large * 2)
                disabled: !Players.active?.canTogglePlaying
                onClicked: Players.active?.togglePlaying()
            }

            PlayerControl {
                accessibleName: qsTr("Suivant")
                type: IconButton.Text
                icon: "skip_next"
                font.pointSize: Math.round(Appearance.font.size.large * 2)
                disabled: !Players.active?.canGoNext
                onClicked: Players.active?.next()
            }
        }

        StyledSlider {
            accessibleName: qsTr("Position")
            id: slider
            // Piste visible sur les voiles translucides, derrière le remplissage du curseur.
            enabled: !!Players.active
            Layout.preferredWidth: root.detailsWidth
            implicitWidth: root.detailsWidth
            implicitHeight: Appearance.padding.normal * 3

            onMoved: {
                const active = Players.active;
                if (active?.canSeek && active?.positionSupported)
                    active.position = value * active.length;
            }

            Binding {
                target: slider
                property: "value"
                value: root.playerProgress
                when: !slider.pressed
            }

            CustomMouseArea {
                anchors.fill: parent
                acceptedButtons: Qt.NoButton

                function onWheel(event: WheelEvent) {
                    const active = Players.active;
                    if (!active?.canSeek || !active?.positionSupported)
                        return;

                    event.accepted = true;
                    const delta = event.angleDelta.y > 0 ? 10 : -10;    // Time 10 seconds
                    Qt.callLater(() => {
                        active.position = Math.max(0, Math.min(active.length, active.position + delta));
                    });
                }
            }
        }

        Item {
            Layout.preferredWidth: root.detailsWidth
            implicitHeight: Math.max(position.implicitHeight, length.implicitHeight)

            StyledText {
                id: position

                anchors.left: parent.left

                text: root.lengthStr(Players.active?.position ?? -1)
                color: Colours.palette.m3onSurfaceVariant
                font.pointSize: Appearance.font.size.small
            }

            StyledText {
                id: length

                anchors.right: parent.right

                text: Players.active?.lengthKnown === false ? "--:--" : root.lengthStr(Players.active?.length ?? -1)
                color: Colours.palette.m3onSurfaceVariant
                font.pointSize: Appearance.font.size.small
            }
        }

        RowLayout {
            Layout.alignment: Qt.AlignHCenter
            Layout.topMargin: Appearance.spacing.normal
            spacing: Appearance.spacing.small

            PlayerControl {
                accessibleName: qsTr("Volume")
                type: IconButton.Text
                icon: "volume_up"
                inactiveOnColour: Colours.palette.m3secondary
                padding: Appearance.padding.small
                font.pointSize: Appearance.font.size.large
                disabled: !Players.active?.available
                onClicked: {
                    mediaVolume.visible = !mediaVolume.visible;
                }
            }

            StyledSlider {
                accessibleName: qsTr("Volume")
                id: mediaVolume
                // Piste visible sur les voiles translucides, derrière le remplissage du curseur.
                visible: false
                from: 0
                to: 100
                implicitWidth: Appearance.px(100)
                implicitHeight: Appearance.px(28)
                onMoved: Bridge.action("mediaVolume", {
                    value: value
                })
                Binding {
                    target: mediaVolume
                    property: "value"
                    value: Players.active?.volume ?? 70
                    when: !mediaVolume.pressed
                }
            }

            SplitButton {
                id: playerSelector
                objectName: "playerSelector"

                disabled: !Players.list.length
                active: menuItems.find(m => m.modelData === Players.active) ?? menuItems[0] ?? null
                menu.onItemSelected: item => Players.manualActive = item.modelData

                menuItems: playerList.instances
                fallbackIcon: "music_off"
                fallbackText: qsTr("No players")

                label.Layout.maximumWidth: root.detailsWidth * (mediaVolume.visible ? 0.25 : 0.5)
                label.elide: Text.ElideRight

                stateLayer.disabled: true
                menuOnTop: true

                Variants {
                    id: playerList

                    model: Players.list

                    MenuItem {
                        required property var modelData

                        icon: modelData === Players.active ? "check" : ""
                        text: Players.getIdentity(modelData)
                        activeIcon: "animated_images"
                    }
                }
            }

            PlayerControl {
                type: IconButton.Text
                accessibleName: qsTr("Fermer")
                icon: "delete"
                inactiveOnColour: Colours.palette.m3error
                padding: Appearance.padding.small
                font.pointSize: Appearance.font.size.large
                disabled: !Players.active?.canQuit
                onClicked: Players.active?.quit()
            }
        }
    }

    Item {
        id: bongocat

        anchors.verticalCenter: parent.verticalCenter
        anchors.left: details.right
        anchors.leftMargin: Appearance.spacing.normal

        // La colonne de droite prend le reste de la largeur et toute la hauteur (paroles).
        anchors.right: parent.right
        anchors.rightMargin: Math.max(0, (root.width - root.implicitWidth) / 2) + Appearance.padding.large
        height: root.height - Appearance.padding.large * 2

        AnimatedImage {
            anchors.centerIn: parent
            visible: !root.lyricsSlot

            width: parent.width * 0.9
            height: width

            playing: visible && !Appearance.reducedEffects && (Bridge.window?.visible ?? false)
                && Bridge.window.pageMode === "dashboard" && Bridge.window.dashboardTab === 1
                && (Players.active?.isPlaying ?? false)
            speed: Audio.beatTracker.bpm / 300
            source: Paths.absolutePath(Config.paths.mediaGif)
            asynchronous: true
            fillMode: AnimatedImage.PreserveAspectFit
        }

        // Paroles : titre discret puis la vue complète, ligne en cours ancrée vers le centre.
        Item {
            // Sans lignes à dérouler, le bloc se resserre : « Paroles » reste contre son message.
            anchors.centerIn: parent
            width: parent.width
            height: root.lyricsPhase === "synced" || root.lyricsPhase === "plain" ? parent.height : Math.max(96, Appearance.px(120))
            opacity: root.lyricsSlot ? 1 : 0

            Behavior on opacity {
                enabled: !Appearance.reducedEffects
                Anim {
                    duration: Appearance.anim.durations.normal
                }
            }

            StyledText {
                id: lyricsCaption

                anchors.top: parent.top
                anchors.horizontalCenter: parent.horizontalCenter
                text: qsTr("Paroles")
                color: Colours.palette.m3onSurfaceVariant
                font.pointSize: Appearance.font.size.small
                font.weight: Font.Medium
            }

            LyricsView {
                anchors.top: lyricsCaption.bottom
                anchors.topMargin: Appearance.spacing.smaller
                anchors.bottom: parent.bottom
                anchors.left: parent.left
                anchors.right: parent.right

                active: root.onScreen
                fontSize: Appearance.font.size.larger
            }
        }
    }

    component PlayerControl: IconButton {
        Layout.preferredWidth: implicitWidth + (stateLayer.pressed ? Appearance.padding.large : internalChecked
            ? Appearance.padding.smaller : 0)
        radius: stateLayer.pressed ? Appearance.rounding.small / 2 : internalChecked ? Appearance.rounding.small : implicitHeight / 2
        radiusAnim.duration: Appearance.anim.durations.expressiveFastSpatial
        radiusAnim.easing.bezierCurve: Appearance.anim.curves.expressiveFastSpatial

        Behavior on Layout.preferredWidth {
            Anim {
                duration: Appearance.anim.durations.expressiveFastSpatial
                easing.bezierCurve: Appearance.anim.curves.expressiveFastSpatial
            }
        }
    }
}
