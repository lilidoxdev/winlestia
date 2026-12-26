import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."

Page {
    id: page

    readonly property var social: Bridge.social ?? ({})
    readonly property bool sound: social.sound ?? true

    pageId: "notifications"
    title: qsTr("Notifications")
    subtitle: qsTr("Les messages qui apparaissent dans le coin de l’écran.")

    Wall {
        Layout.fillWidth: true
        Layout.preferredHeight: Appearance.px(280)
        radius: Appearance.px(24)

        Column {
            anchors.top: parent.top
            anchors.right: parent.right
            anchors.margins: Appearance.px(20)
            width: Math.min(parent.width - Appearance.px(40), Appearance.px(350))
            spacing: Appearance.px(10)

            Repeater {
                model: [
                    {icon: "forum", title: qsTr("Nouveau message"), text: qsTr("On se voit ce soir ?"), time: "12:34"},
                    {icon: "smartphone", title: qsTr("Photo reçue"), text: qsTr("Depuis ton téléphone"), time: "12:31"}
                ]

                Pane {
                    id: toast

                    required property var modelData

                    width: parent.width
                    height: toastRow.implicitHeight + Appearance.px(24)
                    radius: Appearance.px(18)

                    RowLayout {
                        id: toastRow

                        anchors.fill: parent
                        anchors.margins: Appearance.px(12)
                        spacing: Appearance.px(12)

                        Tile {
                            icon: toast.modelData.icon
                            side: 40
                        }
                        Heading {
                            title: toast.modelData.title
                            hint: toast.modelData.text
                        }
                        T {
                            Layout.fillWidth: false
                            text: toast.modelData.time
                            size: 12.5
                            wrapMode: Text.NoWrap
                        }
                    }
                }
            }
        }
    }

    Card {
        SwitchRow {
            objectName: "socialGlobalMute"
            title: qsTr("Ne pas me déranger")
            hint: qsTr("Coupe toutes les notifications d’un coup")
            value: page.social.muted ?? false
            onToggled: v => Bridge.action("socialGlobalMute", {
                muted: v
            })
        }
    }

    Card {
        SwitchRow {
            objectName: "socialSound"
            title: qsTr("Son")
            hint: qsTr("Un petit son à chaque notification")
            value: page.sound
            onToggled: v => Bridge.action("socialSound", {
                enabled: v
            })
        }
        Line {}
        EndSlider {
            objectName: "socialVolume"
            enabled: page.sound
            opacity: page.sound ? 1 : 0.5
            title: qsTr("Volume")
            valueText: qsTr("%1 %").arg(Math.round(live))
            low: qsTr("Bas")
            high: qsTr("Fort")
            commitOnRelease: true
            value: page.social.volume ?? 60
            onMoved: v => Bridge.action("socialVolume", {
                value: Math.round(v)
            })
        }
        Line {}
        Field {
            title: qsTr("Essayer")
            hint: qsTr("Affiche une fausse notification avec ces réglages")

            Btn {
                objectName: "socialTestSound"
                primary: true
                icon: "play_arrow"
                text: qsTr("Tester")
                onClicked: Bridge.action("socialTestSound", {})
            }
        }
    }
}
