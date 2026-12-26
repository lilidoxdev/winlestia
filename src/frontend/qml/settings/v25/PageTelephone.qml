import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."

Page {
    id: page

    readonly property var link: Bridge.link
    readonly property var devices: Array.from(link?.devices ?? [])
    readonly property string deviceName: String(Bridge.settings["link.deviceName"] ?? Bridge.settings.link?.deviceName ?? "")
    readonly property string inbox: String(Bridge.settings["link.inbox"] ?? Bridge.settings.link?.inbox ?? "")

    pageId: "telephone"
    resetText: qsTr("Winlestia Link sera coupé. Le nom du PC, le dossier de réception et tes appareils restent.")
    title: qsTr("Téléphone")
    subtitle: qsTr("Échange des fichiers entre ton téléphone et ton PC, par le Wi-Fi.")
    Component.onCompleted: Bridge.linkTools.refresh()

    Wall {
        Layout.fillWidth: true
        Layout.preferredHeight: Appearance.px(236)
        radius: Appearance.px(24)

        Row {
            anchors.centerIn: parent
            spacing: Appearance.px(20)
            scale: Math.min(1, (parent.width - Appearance.px(24)) / Math.max(1, width))

            Pane {
                anchors.verticalCenter: parent.verticalCenter
                width: Appearance.px(86)
                height: Appearance.px(166)
                radius: Appearance.px(20)

                I {
                    anchors.centerIn: parent
                    text: "photo_library"
                    size: 34
                }
            }
            Repeater {
                model: ["dot", "dot", "dot", "sync_alt", "dot", "dot", "dot"]

                I {
                    required property string modelData

                    anchors.verticalCenter: parent.verticalCenter
                    text: modelData === "dot" ? "fiber_manual_record" : modelData
                    size: modelData === "dot" ? 8 : 32
                    opacity: modelData === "dot" ? 0.6 : 1
                }
            }
            Pane {
                anchors.verticalCenter: parent.verticalCenter
                width: Appearance.px(266)
                height: Appearance.px(156)
                radius: Appearance.px(16)

                I {
                    anchors.centerIn: parent
                    text: "folder_open"
                    size: 40
                }
            }
        }
    }

    Card {
        SwitchRow {
            objectName: "linkEnabled"
            title: qsTr("Winlestia Link")
            hint: (page.link?.enabled ?? false)
                ? qsTr("Ton PC est visible sous le nom « %1 »").arg(page.deviceName !== "" ? page.deviceName : "Winlestia")
                : qsTr("Ton PC est masqué")
            value: page.link?.enabled ?? false
            onToggled: v => Bridge.action("linkSetEnabled", {
                enabled: v
            })
        }
    }

    Card {
        objectName: "linkNetworkNotice"
        visible: page.link?.networkBlocked ?? false

        Field {
            title: qsTr("Réseau bloqué")
            hint: qsTr("Le téléphone ne peut pas joindre le PC : le Wi-Fi est en réseau public ou le pare-feu bloque Winlestia. "
                + "Passe le réseau en « Privé » dans Paramètres Windows › Réseau, puis autorise Winlestia.")

            Btn {
                objectName: "linkNetworkSettings"
                text: qsTr("Réglages réseau")
                onClicked: Bridge.linkTools.openNetworkSettings()
            }
        }
    }

    Columns {
        count: 2
        min: 300

        Card {
            Layout.fillHeight: true

            Heading {
                title: qsTr("Mes appareils")
            }
            T {
                visible: page.devices.length === 0
                text: qsTr("Aucun appareil pour l’instant.")
                secondary: true
            }
            Repeater {
                model: page.devices

                RowLayout {
                    id: device

                    required property var modelData

                    spacing: Appearance.px(12)

                    Tile {
                        icon: device.modelData.icon || "smartphone"
                        side: 46
                    }
                    Heading {
                        title: device.modelData.name ?? ""
                        hint: (device.modelData.reachable ? qsTr("● Connecté") : qsTr("● Hors ligne"))
                    }
                    Btn {
                        objectName: "linkSend-" + device.modelData.id
                        visible: (device.modelData.reachable ?? false) && (page.link.canSend ?? false)
                        primary: true
                        icon: "upload_file"
                        text: qsTr("Envoyer")
                        onClicked: Bridge.linkTools.pickAndSend(device.modelData.id)
                    }
                    Btn {
                        objectName: "linkForget-" + device.modelData.id
                        visible: device.modelData.paired ?? false
                        icon: "link_off"
                        text: (device.modelData.reachable ?? false) ? "" : qsTr("Oublier")
                        Accessible.name: qsTr("Oublier")
                        onClicked: Bridge.action("linkUnpair", {
                            deviceId: device.modelData.id
                        })
                    }
                }
            }
        }

        Card {
            Layout.fillHeight: true

            Heading {
                title: qsTr("Ajouter un téléphone")
            }
            Repeater {
                model: [qsTr("Installe LocalSend sur le téléphone"), qsTr("Connecte-le au même Wi-Fi"), qsTr("Il apparaît ici tout seul")]

                RowLayout {
                    id: stepRow

                    required property string modelData
                    required property int index

                    spacing: Appearance.px(12)

                    Rectangle {
                        implicitWidth: Appearance.px(30)
                        implicitHeight: Appearance.px(30)
                        radius: width / 2
                        color: Colours.palette.m3primary

                        T {
                            anchors.centerIn: parent
                            text: stepRow.index + 1
                            bold: true
                            color: Colours.palette.m3onPrimary
                        }
                    }
                    T {
                        text: stepRow.modelData
                    }
                }
            }
        }
    }

    Card {
        Field {
            title: qsTr("Fichiers reçus")
            hint: page.inbox !== "" ? page.inbox : qsTr("Dossier Téléchargements")

            Btn {
                objectName: "linkInbox"
                icon: "edit"
                text: qsTr("Changer")
                onClicked: {
                    const dir = Bridge.linkTools.pickFolder(page.inbox);
                    if (dir)
                        page.pref("link.inbox", dir);
                }
            }
            Btn {
                objectName: "linkOpenInbox"
                icon: "folder_open"
                text: qsTr("Ouvrir")
                onClicked: Bridge.action("linkOpenInbox", {})
            }
        }
    }

    Advanced {
        summary: qsTr("Nom du PC vu par le téléphone")
        content: Component {
            Card {
                Heading {
                    title: qsTr("Nom du PC")
                    hint: qsTr("Enregistré quand tu quittes le champ.")
                }
                Rectangle {
                    Layout.fillWidth: true
                    implicitHeight: nameInput.implicitHeight + Appearance.px(14)
                    radius: Appearance.px(12)
                    color: Qt.alpha(Colours.palette.m3onSurface, 0.08)
                    border.width: 1
                    border.color: nameInput.activeFocus ? Colours.palette.m3primary : Colours.palette.m3outlineVariant

                    StyledTextField {
                        id: nameInput

                        objectName: "linkDeviceName"
                        anchors.centerIn: parent
                        width: parent.width - Appearance.px(20)
                        text: page.deviceName
                        placeholderText: "Winlestia"

                        // Enregistré sur Entrée, à la perte de focus et à la fermeture ; une seule fois, jamais vide.
                        property bool dirty: false

                        function commit(): void {
                            if (!dirty)
                                return;
                            dirty = false;
                            const name = text.trim();
                            if (name === "" || name === page.deviceName)
                                text = page.deviceName;
                            else
                                page.pref("link.deviceName", name);
                        }

                        onTextEdited: dirty = true
                        onEditingFinished: commit()
                        onVisibleChanged: if (!visible)
                            commit()
                        Component.onDestruction: commit()

                        Connections {
                            target: page

                            function onDeviceNameChanged(): void {
                                nameInput.dirty = false;
                                nameInput.text = page.deviceName;
                            }
                        }
                    }
                }
            }
        }
    }
}
