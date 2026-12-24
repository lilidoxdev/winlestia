import QtQuick
import QtQuick.Layouts
import qs.components.controls
import qs.config
import qs.services
import "."

// Ligne avec un fin curseur d'accent ; la valeur en direct s'affiche à droite du titre à la couleur d'accent.
SettingsRow {
    id: row

    property real from: 0
    property real to: 100
    property real stepSize: 1
    // Valeur enregistrée ; suit le backend tant que la poignée n'est pas tenue.
    property real value: 0
    // Envoyer seulement au relâchement de la poignée.
    property bool commitOnRelease: false
    property alias slider: sl
    // Aperçu en direct : « dock », « bookmarks » ou « social ». Tant que la poignée est tenue puis 1,5 s après le dernier geste,
    // cette surface reste affichée à côté des réglages (sans prendre le focus) ; vide = aucun aperçu.
    property string previewSurface: ""
    property bool previewHeld: false

    function previewTouch() {
        if (previewSurface === "")
            return;
        if (!previewHeld) {
            previewHeld = true;
            Bridge.previewSurface(previewSurface, true);
        }
        previewTimer.restart();
    }
    function previewRelease() {
        previewTimer.stop();
        if (previewHeld) {
            previewHeld = false;
            Bridge.previewSurface(previewSurface, false);
        }
    }
    Component.onDestruction: previewRelease()

    // Minuteur unique : n'existe en marche que pendant et juste après un geste.
    Timer {
        id: previewTimer
        interval: 1500
        repeat: false
        onTriggered: if (!sl.pressed)
            row.previewRelease()
    }

    signal moved(real value)
    // Valeur en direct pendant le geste quand commitOnRelease (aperçu local, aucun envoi).
    signal previewed(real value)

    below: true

    StyledSlider {
        id: sl

        accessibleName: row.title
        focusRing.visible: false
        Layout.fillWidth: true
        implicitHeight: 20
        from: row.from
        to: row.to
        stepSize: row.stepSize
        onMoved: {
            row.previewTouch();
            row.commitOnRelease ? row.previewed(value) : row.moved(value);
        }
        onPressedChanged: {
            if (pressed)
                row.previewTouch();
            else if (row.commitOnRelease)
                row.moved(value);
            if (!pressed && row.previewHeld)
                previewTimer.restart();
        }

        Binding {
            target: sl
            property: "value"
            value: row.value
            when: !sl.pressed
        }
    }
}
