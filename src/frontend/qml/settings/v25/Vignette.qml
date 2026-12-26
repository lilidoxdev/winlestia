import QtQuick
import qs.components
import qs.services
import qs.config
import "."

// Vignette dessinée d’un Winjet courant (maquette 5).
Pane {
    id: vignette

    property string kind
    readonly property date today: new Date()

    visible: kind !== ""

    Column {
        anchors.centerIn: parent
        visible: vignette.kind === "calendrier"

        T {
            anchors.horizontalCenter: parent.horizontalCenter
            text: vignette.today.toLocaleDateString(Qt.locale(), "MMMM")
            size: 10
            secondary: true
            wrapMode: Text.NoWrap
        }
        T {
            anchors.horizontalCenter: parent.horizontalCenter
            text: vignette.today.getDate()
            size: 18
            bold: true
            wrapMode: Text.NoWrap
        }
    }

    T {
        anchors.centerIn: parent
        visible: vignette.kind === "horloge"
        text: "12:34"
        size: 18
        bold: true
        wrapMode: Text.NoWrap
    }

    Row {
        anchors.centerIn: parent
        visible: vignette.kind === "meteo"
        spacing: Appearance.px(5)

        I {
            anchors.verticalCenter: parent.verticalCenter
            text: "partly_cloudy_day"
            size: 18
        }
        T {
            anchors.verticalCenter: parent.verticalCenter
            text: "14°"
            size: 17
            bold: true
            wrapMode: Text.NoWrap
        }
    }

    Row {
        anchors.centerIn: parent
        visible: vignette.kind === "lecteur"
        spacing: Appearance.px(3)

        Repeater {
            model: ["skip_previous", "play_arrow", "skip_next"]

            I {
                required property string modelData

                text: modelData
                size: 17
                color: Colours.palette.m3primary
            }
        }
    }

    Row {
        anchors.centerIn: parent
        height: parent.height * 0.6
        visible: vignette.kind === "systeme"
        spacing: Appearance.px(4)

        Repeater {
            model: [0.45, 0.8, 0.6, 1, 0.7]

            Rectangle {
                required property real modelData

                anchors.bottom: parent.bottom
                width: Appearance.px(6)
                height: parent.height * modelData
                radius: width / 2
                color: Colours.palette.m3primary
            }
        }
    }

    Column {
        anchors.centerIn: parent
        visible: vignette.kind === "notes"
        spacing: Appearance.px(5)

        Repeater {
            model: [0.7, 0.5, 0.62]

            Rectangle {
                required property real modelData

                width: vignette.width * modelData
                height: Appearance.px(5)
                radius: height / 2
                color: Qt.alpha(Colours.palette.m3onSurface, 0.35)
            }
        }
    }
}
