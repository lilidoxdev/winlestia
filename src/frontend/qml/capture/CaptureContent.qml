import QtQuick
import Winlestia.Capture
import qs.components
import qs.services
import qs.config

// Contenu de la capture : image figée, éditeur peint, barre d'outils, aide, messages. Créé et détruit par CaptureWindow.qml.
Item {
    id: root

    anchors.fill: parent
    readonly property var inkPalette: ({
            accent: Colours.palette.m3primary.toString(),
            onAccent: Colours.palette.m3onPrimary.toString(),
            surface: Colours.palette.m3surface.toString(),
            onSurface: Colours.palette.m3onSurface.toString(),
            scrim: Colours.palette.m3scrim.toString(),
            ui: Appearance.ui,
            ink: Colours.palette.m3error.toString(),
            font: Appearance.font.family.sans,
            shadow: Colours.palette.m3shadow.toString(),
            frame: [Colours.palette.m3primaryContainer.toString(), Colours.palette.m3tertiary.toString(),
                Colours.palette.m3secondaryContainer.toString()]
        })

    onInkPaletteChanged: {
        canvas.setPalette(inkPalette);
        canvas.setFrameColors(inkPalette.frame);
    }
    Component.onCompleted: {
        canvas.setPalette(inkPalette);
        canvas.setFrameColors(inkPalette.frame);
        keys.forceActiveFocus();
    }
    // Le canvas peut survivre un peu à la destruction du Loader : il ne doit pas retenir l'éditeur (et donc l'image) en attendant.
    Component.onDestruction: canvas.editor = null

    Image {
        anchors.fill: parent
        source: Bridge.capture.visible ? Bridge.capture.source : ""
        fillMode: Image.Stretch
        cache: false
    }
    CaptureCanvas {
        id: canvas
        objectName: "captureCanvas"
        anchors.fill: parent
        editor: Bridge.capture.editorObject
    }
    Item {
        id: keys
        anchors.fill: parent
        focus: true
        Keys.onPressed: event => {
            if (canvas.handleKey(event.key, event.text, event.modifiers))
                event.accepted = true;
        }
    }
    CaptureTextEdit {
        canvas: canvas
        onFinished: keys.forceActiveFocus()
    }
    CaptureHint {
        visible: canvas.phase === "select" && !Bridge.capture.quickMode && !canvas.helpOn
    }
    CaptureTools {
        canvas: canvas
        visible: canvas.phase === "edit" && !Bridge.capture.quickMode && !canvas.helpOn
    }
    CaptureHelp {
        visible: canvas.helpOn
    }
    CaptureToast {
        id: toast
    }
    CaptureError {
        message: Bridge.capture.errorText
        onDismissed: Bridge.capture.dismissError()
    }
    Connections {
        target: Bridge.capture
        function onToastChanged(text, arg) {
            toast.show(arg ? qsTr(text) + " " + arg : qsTr(text));
        }
    }
}
