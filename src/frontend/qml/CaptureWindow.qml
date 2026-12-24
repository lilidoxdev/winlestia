import QtQuick
import QtQuick.Window
import "capture"

// Fenêtre plein écran figée sur l'écran de la capture. Au repos elle est invisible et vide : l'éditeur, l'image et la barre d'outils
// n'existent que le temps d'une capture (Loader). Une Window chargée directement par un Loader ne s'affiche pas, d'où ce découpage.
Window {
    id: root

    objectName: "captureWindow"
    title: "Winlestia · Capture"
    flags: Qt.Tool | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint
    x: Bridge.capture.screenX
    y: Bridge.capture.screenY
    width: Bridge.capture.screenWidth
    height: Bridge.capture.screenHeight
    // L'écran est choisi avant l'affichage : la fenêtre n'apparaît jamais sur le mauvais moniteur.
    function arrange() {
        for (const candidate of Qt.application.screens) {
            if (candidate.name === Bridge.capture.screenName)
                screen = candidate;
        }
        return true;
    }
    // Binding plutôt que `visible:` : après un close() ou un masquage système, la liaison déclarative serait rompue et la capture suivante
    // ne s'afficherait plus.
    Binding {
        target: root
        property: "visible"
        value: Bridge.capture.visible && root.arrange()
        restoreMode: Binding.RestoreNone
    }
    color: "transparent"

    // Alt+F4 / WM_CLOSE : la fenêtre ne se détruit pas, la capture se ferme (reprenable avec R).
    onClosing: close => {
        if (Bridge.capture.visible) {
            close.accepted = false;
            Bridge.capture.cancel();
        }
    }
    onVisibleChanged: {
        if (visible) {
            requestActivate();
            Bridge.capture.focusWindow();
        } else if (Bridge.capture.visible) {
            Bridge.capture.windowLost();
        }
    }

    Loader {
        anchors.fill: parent
        active: Bridge.capture.visible
        sourceComponent: CaptureContent {}
    }
}
