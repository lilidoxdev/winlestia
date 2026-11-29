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
    // Émis après chaque clic envoyé : le conteneur (popup de débordement) peut se refermer.
    signal sent

    function send(kind) {
        Bridge.action("trayClick", {
            key: root.trayKey,
            kind: kind
        });
        root.sent();
    }

    objectName: "dockTrayIcon"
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
        onTapped: root.send("right")
    }
    Image {
        id: glyph
        anchors.centerIn: parent
        width: Appearance.px(22)
        height: Appearance.px(22)
        sourceSize.width: Math.ceil(22 * Screen.devicePixelRatio)
        sourceSize.height: Math.ceil(22 * Screen.devicePixelRatio)
        source: root.file !== "" ? Bridge.localUrl(root.file) : ""
        asynchronous: true
        fillMode: Image.PreserveAspectFit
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
    ShellToolTip {
        visible: hover.hovered && text !== ""
        delay: 400
        text: root.tip !== "" ? root.tip : root.label
    }
}
