// Pastille de dictée push-to-talk. Laisse passer les clics, ne prend jamais le focus, totalement masquée (ni animation ni rendu) au repos.
import QtQuick
import QtQuick.Window
import qs.components
import qs.services
import qs.config

Window {
    id: root
    objectName: "dictationOverlay"
    title: "Winlestia · " + qsTr("Dictée")
    transientParent: null
    color: "transparent"
    flags: Qt.Tool | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint | Qt.WindowDoesNotAcceptFocus
        | Qt.WindowTransparentForInput
    // Le fond n'est pas dessiné ici : ScreenFrame le dessine (même surfaceColor, même silhouette dock_path
    // fusionnée avec la bande du cadre, voir surface_geometry.py).
    // Cette fenêtre ne porte que le contenu, qui sort de la bande basse exactement comme Dock.qml.
    property var dock: null
    readonly property rect area: Qt.rect(Bridge.dictationArea.x ?? 0, Bridge.dictationArea.y ?? 0, Bridge.dictationArea.width ?? 0,
        Bridge.dictationArea.height ?? 0)
    readonly property bool reduced: Appearance.reducedEffects
    readonly property string st: Bridge.dictationState
    readonly property real r: 26
    property bool shown: false
    property bool live: false
    // La dictée partage l'emplacement bas-centre avec le dock : le dock se rétracte d'abord
    // (et revient une fois la pastille partie), la pastille n'émerge que lorsque l'emplacement est libre.
    property bool dockWas: false
    readonly property bool dockClear: !dock || !dock.visible || dock.pinned || (!dock.shown && (dock.reduced ? dock.fade < 0.05
        : dock.offset >= dock.height - 2))
    readonly property bool open: shown && dockClear
    property real fade: open ? 1 : 0
    Behavior on fade {
        enabled: root.reduced
        Anim {
            duration: Appearance.anim.durations.expressiveFastEffects
            easing.bezierCurve: Appearance.anim.curves.expressiveFastEffects
        }
    }
    property real offset: reduced || open ? 0 : height
    Behavior on offset {
        Anim {
            duration: Appearance.anim.durations.expressiveFastSpatial
            easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
        }
    }
    readonly property real contentOpacity: reduced ? fade : Math.max(0, Math.min(1, 1 - offset / (height * 0.6)))
    // Largeur du contenu animée vers la taille propre à l'état ; pillWidth (corps + deux épaules concaves)
    // est lue par la scène de surface côté Python.
    property real animW: targetWidth
    Behavior on animW {
        NumberAnimation {
            duration: root.reduced ? Appearance.anim.durations.small : Appearance.anim.durations.expressiveDefaultSpatial * 0.8
            easing.type: Easing.BezierSpline
            easing.bezierCurve: root.reduced ? Appearance.anim.curves.standard : Appearance.anim.curves.emphasized
        }
    }
    readonly property real pillWidth: animW + 2 * r
    width: Appearance.px(480)
    height: Appearance.px(64)
    x: area.x + (area.width - width) / 2
    y: area.y + area.height - height - (Bridge.screenFullscreen ? 12 : Math.max(0, Config.border.thickness))
        - (dock && dock.pinned ? dock.height + 8 : 0)
    visible: area.width > 0 && live
    function settle() {
        if (open)
            live = true;
        else if (live && (reduced ? fade <= 0.01 : offset >= height - 1))
            live = false;
        if (!shown && !live && dockWas) {
            dockWas = false;
            if (dock)
                dock.shown = true;
        }
    }
    onOpenChanged: settle()
    onOffsetChanged: {
        Bridge.updateSurfaces();
        settle();
    }
    onFadeChanged: settle()
    onReducedChanged: settle()
    onPillWidthChanged: Bridge.updateSurfaces()
    onLiveChanged: if (live) {
        raise();
        Bridge.updateSurfaces();
    }
    onStChanged: {
        var want = st !== "idle";
        if (want && !shown && dock && dock.shown) {
            dockWas = true;
            dock.shown = false;
        }
        shown = want;
        settle();
    }
    Connections {
        target: root.dock
        function onShownChanged() {
            if (root.dock.shown && root.shown) {
                root.dockWas = true;
                root.dock.shown = false;
            }
        }
    }
    Timer {
        id: hideTimer
        interval: root.st === "error" ? 2800 : 1500
        running: root.st === "done" || root.st === "error"
        onTriggered: root.shown = false
    }
    // Hauteurs de barres lissées, pilotées à chaque image seulement quand la fenêtre est visible.
    property real t: 0
    property real lvl: 0
    property var smooth: new Array(32).fill(0)
    FrameAnimation {
        running: root.visible
        onTriggered: {
            var dt = Math.min(frameTime, 0.05);
            root.t += dt;
            var levels = Bridge.dictationLevels, s = root.st, tt = root.t, active = (s === "listening");
            var up = 1 - Math.exp(-dt * 28), down = 1 - Math.exp(-dt * 9);
            for (var i = 0; i < 32; i++) {
                var x = (i - 15.5) / 15.5, env = 0.55 + 0.45 * Math.exp(-x * x * 2.2), target;
                if (s === "listening")
                    target = Math.min(1,
                        (levels[i] || 0) * env * 1.15) + (root.reduced ? 0.04
                        : 0.05 + 0.05 * Math.sin(tt * 2.2 + i * 0.45) * (1 - Bridge.dictationLevel));
                else if (s === "loading")
                    target = root.reduced ? 0.06 : 0.1 + 0.07 * Math.sin(tt * 3 - i * 0.3);
                else if (s === "transcribing")
                    target = (0.2 + 0.16 * Math.sin(tt * 4 - i * 0.5) + 0.06 * Math.sin(tt * 7 + i * 0.9)) * env;
                else
                    target = 0.04;
                var v = root.smooth[i];
                v += (target - v) * (target > v ? up : down);
                root.smooth[i] = v;
                var bar = bars.itemAt(i);
                if (bar)
                    bar.v = v;
            }
            root.lvl += ((active ? Bridge.dictationLevel : 0) - root.lvl) * (active ? up : down);
        }
    }
    readonly property real contentX: 68
    readonly property real targetWidth: {
        if (st === "loading")
            return contentX + loadLabel.implicitWidth + 32;
        if (st === "transcribing")
            return contentX + 96 + 10 + transLabel.implicitWidth + 10 + 24 + 24;
        if (st === "typing" || st === "done")
            return contentX + (chip.visible ? chip.width + 8 : 0) + Math.min(preview.implicitWidth, Appearance.px(240)) + 28;
        if (st === "error")
            return contentX + Math.min(errLabel.implicitWidth, Appearance.px(300)) + 28;
        return contentX + 192 + 24;
    }
    // Boîte de rognage fixe = bornes de la silhouette ; seul le contenu glisse (comme Dock.qml).
    Item {
        anchors.horizontalCenter: parent.horizontalCenter
        anchors.bottom: parent.bottom
        width: root.pillWidth
        height: parent.height
        clip: true
        Item {
            id: pill
            x: root.r
            width: root.animW
            height: parent.height
            opacity: root.contentOpacity
            transform: Translate {
                y: root.offset
            }
            // Cercle du micro + halo de niveau
            Rectangle {
                id: halo
                visible: !root.reduced && root.st === "listening"
                width: 40 + root.lvl * 24
                height: width
                radius: width / 2
                x: 34 - width / 2
                anchors.verticalCenter: parent.verticalCenter
                color: Colours.palette.m3primary
                opacity: 0.1 + 0.4 * root.lvl
            }
            Rectangle {
                id: badge
                width: Appearance.px(40)
                height: Appearance.px(40)
                radius: Appearance.rounding.full
                x: 14
                anchors.verticalCenter: parent.verticalCenter
                color: root.st === "error" ? Colours.palette.m3error : Colours.palette.m3primary
                Behavior on color {
                    ColorAnimation {
                        duration: Appearance.anim.durations.small
                    }
                }
                MaterialIcon {
                    anchors.centerIn: parent
                    fill: 1
                    font.pointSize: Appearance.font.size.large
                    color: root.st === "error" ? Colours.palette.m3onError : Colours.palette.m3onPrimary
                    text: root.st === "error" ? "error" : root.st === "done" ? "check" : root.st === "typing" ? "keyboard" : "mic"
                }
            }
            // Sonograph
            Item {
                id: barsBox
                x: root.contentX
                width: root.st === "transcribing" ? 96 : 192
                height: parent.height
                opacity: (root.st === "listening" || root.st === "transcribing") ? 1 : 0
                visible: opacity > 0.01
                Behavior on opacity {
                    NumberAnimation {
                        duration: Appearance.anim.durations.small
                    }
                }
                Behavior on width {
                    NumberAnimation {
                        duration: root.reduced ? Appearance.anim.durations.small : Appearance.anim.durations.expressiveDefaultSpatial * 0.8
                        easing.type: Easing.BezierSpline
                        easing.bezierCurve: root.reduced ? Appearance.anim.curves.standard : Appearance.anim.curves.emphasized
                    }
                }
                Repeater {
                    id: bars
                    model: 32
                    Rectangle {
                        required property int index
                        property real v: 0
                        readonly property real slot: barsBox.width / 32
                        width: Math.max(1.5, slot * 0.55)
                        height: Math.max(width, v * 38)
                        radius: width / 2
                        x: index * slot + (slot - width) / 2
                        anchors.verticalCenter: parent.verticalCenter
                        color: root.reduced ? Colours.palette.m3primary : Qt.tint(Colours.palette.m3primary,
                            Qt.alpha(Colours.palette.m3tertiary, index / 31))
                    }
                }
            }
            // Libellé de transcription + points
            StyledText {
                id: transLabel
                x: root.contentX + 96 + 10
                anchors.verticalCenter: parent.verticalCenter
                text: qsTr("Transcription")
                color: Colours.palette.m3onSurface
                opacity: root.st === "transcribing" ? 1 : 0
                visible: opacity > 0.01
                Behavior on opacity {
                    NumberAnimation {
                        duration: Appearance.anim.durations.small
                    }
                }
            }
            Row {
                x: transLabel.x + transLabel.implicitWidth + 8
                anchors.verticalCenter: parent.verticalCenter
                spacing: Appearance.px(4)
                opacity: root.st === "transcribing" ? 1 : 0
                visible: opacity > 0.01
                Repeater {
                    model: 3
                    Rectangle {
                        required property int index
                        width: Appearance.px(5)
                        height: Appearance.px(5)
                        radius: Appearance.rounding.full
                        color: Colours.palette.m3primary
                        opacity: 0.3 + 0.7 * Math.max(0, Math.sin(root.t * 6 - index * 0.9))
                    }
                }
            }
            // Libellé de chargement avec scintillement
            Item {
                id: loadBox
                x: root.contentX
                width: loadLabel.implicitWidth
                height: parent.height
                clip: true
                opacity: root.st === "loading" ? 1 : 0
                visible: opacity > 0.01
                Behavior on opacity {
                    NumberAnimation {
                        duration: Appearance.anim.durations.small
                    }
                }
                StyledText {
                    id: loadLabel
                    anchors.verticalCenter: parent.verticalCenter
                    text: Bridge.dictationDownload >= 0 ? qsTr("Téléchargement : %1 % de %2 Mo").arg(
                        Math.floor(Bridge.dictationDownload * 100))
                        .arg(Bridge.dictationDownloadMb) : qsTr("Préparation du modèle…")
                    color: Colours.palette.m3onSurface
                }
                Rectangle {
                    visible: !root.reduced
                    width: Appearance.px(44)
                    height: parent.height
                    x: ((root.t * 0.9) % 1.6 - 0.3) * (loadBox.width + 44) - 44
                    gradient: Gradient {
                        orientation: Gradient.Horizontal
                        GradientStop {
                            position: 0
                            color: "transparent"
                        }
                        GradientStop {
                            position: 0.5
                            color: Qt.alpha(Colours.palette.m3primary, 0.35)
                        }
                        GradientStop {
                            position: 1
                            color: "transparent"
                        }
                    }
                }
            }
            // Terminé / saisie : pastille de langue + aperçu
            Rectangle {
                id: chip
                visible: (root.st === "done" || root.st === "typing") && Bridge.dictationLang !== ""
                x: root.contentX
                width: Appearance.px(34)
                height: Appearance.px(22)
                radius: Appearance.rounding.full
                anchors.verticalCenter: parent.verticalCenter
                color: Colours.palette.m3secondaryContainer
                StyledText {
                    anchors.centerIn: parent
                    text: Bridge.dictationLang.toUpperCase()
                    font.pointSize: Appearance.font.size.smaller
                    font.bold: true
                    color: Colours.palette.m3onSecondaryContainer
                }
            }
            StyledText {
                id: preview
                color: Colours.palette.m3onSurface
                x: root.contentX + (chip.visible ? chip.width + 8 : 0)
                width: Math.min(implicitWidth, Appearance.px(240))
                anchors.verticalCenter: parent.verticalCenter
                elide: Text.ElideRight
                maximumLineCount: 1
                text: Bridge.dictationText
                opacity: (root.st === "done" || root.st === "typing") ? 1 : 0
                visible: opacity > 0.01
                Behavior on opacity {
                    NumberAnimation {
                        duration: Appearance.anim.durations.small
                    }
                }
            }
            StyledText {
                id: errLabel
                x: root.contentX
                width: Math.min(implicitWidth, Appearance.px(300))
                anchors.verticalCenter: parent.verticalCenter
                elide: Text.ElideRight
                wrapMode: Text.WordWrap
                maximumLineCount: 2
                font.pointSize: Appearance.font.size.small
                text: Bridge.dictationError ? qsTr(Bridge.dictationError) : qsTr("Dictée impossible")
                color: Colours.palette.m3error
                opacity: root.st === "error" ? 1 : 0
                visible: opacity > 0.01
                Behavior on opacity {
                    NumberAnimation {
                        duration: Appearance.anim.durations.small
                    }
                }
            }
        }
    }
}
