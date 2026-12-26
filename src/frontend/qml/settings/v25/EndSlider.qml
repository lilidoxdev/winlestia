import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."

// Curseur fin : titre, valeur en direct, libellés aux deux bouts.
ColumnLayout {
    id: row

    property string title
    property string valueText
    property string low
    property string high
    property real from: 0
    property real to: 100
    property real stepSize: 1
    property real value: 0
    // Envoyer seulement au relâchement de la poignée.
    property bool commitOnRelease: false
    // Surface montrée pendant le geste (« dock », « bookmarks ») ; vide = aucune.
    property string previewSurface: ""
    property bool held: false
    property alias slider: sl
    readonly property real live: sl.value
    signal moved(real value)

    function hold(on: bool): void {
        if (previewSurface === "" || held === on)
            return;
        held = on;
        Bridge.previewSurface(previewSurface, on);
    }

    Component.onDestruction: hold(false)
    Layout.fillWidth: true
    spacing: Appearance.px(4)

    RowLayout {
        Layout.fillWidth: true
        visible: row.title !== ""

        T {
            text: row.title
            size: 16
            bold: true
        }
        T {
            Layout.fillWidth: false
            text: row.valueText
            size: 14
            bold: true
            color: Colours.palette.m3primary
        }
    }

    StyledSlider {
        id: sl

        Layout.fillWidth: true
        implicitHeight: Appearance.px(25)
        from: row.from
        to: row.to
        stepSize: row.stepSize
        accessibleName: row.title
        onMoved: if (!row.commitOnRelease)
            row.moved(value)
        onPressedChanged: {
            row.hold(pressed);
            if (!pressed && row.commitOnRelease)
                row.moved(value);
        }

        Binding {
            target: sl
            property: "value"
            value: row.value
            when: !sl.pressed
        }
    }

    RowLayout {
        Layout.fillWidth: true
        visible: row.low !== "" || row.high !== ""

        T {
            text: row.low
            size: 13
            secondary: true
        }
        T {
            text: row.high
            size: 13
            secondary: true
            horizontalAlignment: Text.AlignRight
        }
    }
}
