// Une icône de la zone de notification standard : mêmes clics que la zone native (gauche, double, droit) relayés au backend, qui poste
// les messages de l'icône à son application. Le menu contextuel appartient à l'application.
import QtQuick
import qs.components
import qs.config
import qs.services

StyledRect {
    id: root

    property string trayKey
    property string tip
    property string label
    property string file
    // Croix d'arrêt au survol : seulement si le backend autorise l'arrêt du processus (canKill).
    property bool canKill: false
    signal killRequested
    // Clic à relayer (kind, centre en pixels écran) : le conteneur ferme son panneau puis l'envoie au backend.
    signal relay(string kind, var point)

    // Centre de l'icône en pixels écran physiques. Qt 6 garde l'origine native (physique) dans la géométrie de l'écran (virtualX/Y) et
    // exprime la taille en pixels logiques : x natif = origine + (x global - origine) * échelle, avec l'écran qui contient le point
    // (pas forcément celui de la fenêtre, DPI mixte). Peut être négatif (moniteur à gauche ou au-dessus du principal).
    function screenPoint() {
        const g = root.mapToGlobal(root.width / 2, root.height / 2);
        let s = null;
        for (const candidate of Qt.application.screens)
            if (g.x >= candidate.virtualX && g.x < candidate.virtualX + candidate.width && g.y >= candidate.virtualY
                    && g.y < candidate.virtualY + candidate.height) {
                s = candidate;
                break;
            }
        const r = s && s.devicePixelRatio > 0 ? s.devicePixelRatio : 1;
        const ox = s ? s.virtualX : 0;
        const oy = s ? s.virtualY : 0;
        return {
            x: Math.round(ox + (g.x - ox) * r),
            y: Math.round(oy + (g.y - oy) * r)
        };
    }

    function send(kind) {
        root.relay(kind, root.screenPoint());
    }

    objectName: "dockTrayIcon"
    activeFocusOnTab: true
    Accessible.role: Accessible.Button
    Accessible.name: label || tip
    Accessible.onPressAction: send("left")
    Keys.onReturnPressed: send("left")
    Keys.onEnterPressed: send("left")
    Keys.onMenuPressed: send("right")
    FocusRing {
        target: parent
    }
    implicitWidth: Appearance.px(36)
    implicitHeight: Appearance.px(36)
    radius: Appearance.rounding.normal
    color: "transparent"
    scale: press.pressed ? 0.9 : 1
    Behavior on scale {
        enabled: !Appearance.reducedEffects
        Anim {
            duration: Appearance.anim.durations.small
        }
    }
    StateLayer {
        id: press
        function onClicked() {
            root.send("left");
        }
        onDoubleClicked: root.send("double")
    }
    TapHandler {
        acceptedButtons: Qt.RightButton
        enabled: !crossArea.containsMouse
        onTapped: root.send("right")
    }
    Image {
        id: glyph
        anchors.centerIn: parent
        width: Appearance.px(22)
        height: Appearance.px(22)
        sourceSize.width: Math.ceil(22 * Screen.devicePixelRatio)
        sourceSize.height: Math.ceil(22 * Screen.devicePixelRatio)
        // Révision de relecture : après une erreur de chargement, un seul nouvel essai avec une URL distincte (le cache d'images de Qt
        // garde sinon l'échec pour la même URL). Sans minuterie au repos : le Timer ne démarre que sur erreur. En cas d'échec définitif,
        // la pastille « apps » ci-dessous reste affichée à la place d'une image cassée.
        property int rev: 0
        source: root.file !== "" ? Bridge.localUrl(root.file) + (rev > 0 ? "?r=" + rev : "") : ""
        cache: false
        asynchronous: true
        onStatusChanged: if (status === Image.Error && rev === 0)
            retry.start()
        fillMode: Image.PreserveAspectFit
    }
    Timer {
        id: retry
        interval: 1500
        repeat: false
        onTriggered: glyph.rev = 1
    }
    // Nouveau fichier publié par le backend : nouvel essai complet.
    onFileChanged: {
        retry.stop();
        glyph.rev = 0;
    }
    MaterialIcon {
        anchors.centerIn: parent
        visible: glyph.status !== Image.Ready
        text: "apps"
        color: Colours.palette.m3onSurfaceVariant
    }
    HoverHandler {
        id: hover
    }
    // Pastille translucide + croix, en fondu et léger zoom ; le clic sur la croix ne touche pas au clic de l'icône.
    Rectangle {
        id: cross
        objectName: "dockTrayKill"
        readonly property bool shown: root.canKill && (hover.hovered || crossArea.containsMouse)
        width: Appearance.px(16)
        height: width
        radius: width / 2
        anchors.top: parent.top
        anchors.right: parent.right
        anchors.margins: Appearance.px(1)
        color: Qt.alpha(Colours.palette.m3surfaceContainerHighest, crossArea.containsMouse ? .95 : .75)
        border.width: 1
        border.color: Qt.alpha(Colours.palette.m3outlineVariant, .6)
        opacity: shown ? 1 : 0
        scale: shown ? 1 : 0.7
        visible: opacity > 0.01
        Behavior on opacity {
            enabled: !Appearance.reducedEffects
            Anim {
                duration: Appearance.anim.durations.small
            }
        }
        Behavior on scale {
            enabled: !Appearance.reducedEffects
            Anim {
                duration: Appearance.anim.durations.small
            }
        }
        MaterialIcon {
            anchors.centerIn: parent
            text: "close"
            font.pointSize: Appearance.font.size.small
            color: Colours.palette.m3onSurface
        }
        MouseArea {
            id: crossArea
            anchors.fill: parent
            hoverEnabled: true
            acceptedButtons: Qt.LeftButton
            onClicked: root.killRequested()
        }
        ShellToolTip {
            visible: crossArea.containsMouse
            delay: 400
            text: qsTr("Arrêter")
        }
    }
    ShellToolTip {
        visible: hover.hovered && text !== ""
        delay: 400
        text: root.tip !== "" ? root.tip : root.label
    }
}
