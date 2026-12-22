import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.services
import qs.config
import "."

// Winlestia Link : appareils, réception et envoi de fichiers (LocalSend en priorité). L'état vient du push `link` du backend.
ColumnLayout {
    id: page

    property var host

    readonly property var link: Bridge.link
    readonly property string deviceName: String(Bridge.settings["link.deviceName"] ?? Bridge.settings.link?.deviceName ?? "")
    readonly property string inbox: String(Bridge.settings["link.inbox"] ?? Bridge.settings.link?.inbox ?? "")

    spacing: Appearance.spacing.larger
    Component.onCompleted: Bridge.linkTools.refresh()

    readonly property string pcName: deviceName !== "" ? deviceName : "Winlestia"

    function isTrusted(id: string): bool {
        const t = link.trusted ?? [];
        for (let i = 0; i < t.length; i++)
            if (t[i].id === id)
                return true;
        return false;
    }

    function setPref(key: string, value: string): void {
        Bridge.action("preference", {
            key: key,
            value: value
        });
    }

    // Carte d'en-tête : avatar, état de visibilité sur le réseau et interrupteur du PC.
    StyledRect {
        id: header

        property string rowId: "linkEnabled"
        property string sectionId: "link"

        Layout.fillWidth: true
        implicitHeight: headerRow.implicitHeight + Appearance.padding.larger * 2
        radius: Appearance.rounding.large
        color: Qt.alpha(Colours.palette.m3surfaceContainer, 0.62)
        border.width: 1
        border.color: Qt.alpha(Colours.palette.m3outlineVariant, 0.45)

        RowLayout {
            id: headerRow

            anchors.fill: parent
            anchors.margins: Appearance.padding.larger
            spacing: Appearance.spacing.larger

            StyledRect {
                Layout.preferredWidth: 56
                Layout.preferredHeight: 56
                radius: 28
                color: Colours.palette.m3primaryContainer

                MaterialIcon {
                    anchors.centerIn: parent
                    text: "devices"
                    color: Colours.palette.m3onPrimaryContainer
                    font.pointSize: Appearance.font.size.extraLarge
                }
            }

            ColumnLayout {
                Layout.fillWidth: true
                spacing: 0

                StyledText {
                    Layout.fillWidth: true
                    text: qsTr("Winlestia Link")
                    font.pointSize: Appearance.font.size.larger
                    font.weight: Font.Medium
                    elide: Text.ElideRight
                }

                StyledText {
                    objectName: "linkStatus"
                    Layout.fillWidth: true
                    text: page.link.enabled ? qsTr("Visible sur le réseau sous « %1 »").arg(page.pcName) : qsTr("Masqué")
                    font.pointSize: Appearance.font.size.small
                    color: Colours.palette.m3outline
                    wrapMode: Text.WordWrap
                }
            }

            SettingsSwitch {
                id: enable

                objectName: "linkEnabledToggle"
                value: page.link.enabled
                onToggled: Bridge.action("linkSetEnabled", {
                    enabled: checked
                })
            }
        }
    }

    RowLayout {
        objectName: "linkNetworkNotice"
        Layout.fillWidth: true
        Layout.margins: Appearance.padding.normal
        visible: page.link.networkBlocked
        spacing: Appearance.spacing.normal

        MaterialIcon {
            text: "wifi_off"
            color: Colours.palette.m3error
            font.pointSize: Appearance.font.size.larger
        }

        StyledText {
            Layout.fillWidth: true
            text: qsTr("Le téléphone ne peut pas joindre le PC : le Wi-Fi est en réseau public ou le pare-feu bloque Winlestia. Passez le réseau en « Privé » dans Paramètres Windows › Réseau, puis autorisez Winlestia.")
            font.pointSize: Appearance.font.size.small
            color: Colours.palette.m3onSurfaceVariant
            wrapMode: Text.WordWrap
        }

        IconTextButton {
            objectName: "linkNetworkSettings"
            text: qsTr("Réseau")
            icon: "settings"
            type: IconTextButton.Tonal
            onClicked: Bridge.linkTools.openNetworkSettings()
        }
    }

    SettingsSection {
        sectionId: "linkDevices"
        label: qsTr("Appareils")
        shown: page.link.enabled

        SettingsRow {
            rowId: "linkName"

            StyledRect {
                Layout.preferredWidth: 220
                Layout.maximumWidth: 220
                Layout.minimumWidth: 120
                Layout.fillWidth: true
                implicitHeight: nameInput.implicitHeight + Appearance.padding.small * 2
                color: Colours.layer(Colours.palette.m3surfaceContainer, 2)
                radius: Appearance.rounding.small
                border.width: 1
                border.color: nameInput.activeFocus ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3outline, 0.3)

                StyledTextField {
                    id: nameInput

                    objectName: "linkNameField"
                    anchors.centerIn: parent
                    width: parent.width - Appearance.padding.normal
                    // Posé à l'ouverture et à chaque valeur enregistrée, jamais lié : le champ réécrit son texte à la frappe.
                    Component.onCompleted: text = page.deviceName
                    onEditingFinished: if (text.trim() !== "" && text.trim() !== page.deviceName)
                        page.setPref("link.deviceName", text.trim())
                }
            }
        }

        Repeater {
            model: page.link.devices

            delegate: RowLayout {
                id: entry

                required property var modelData
                readonly property bool trusted: page.isTrusted(modelData.id)

                Layout.fillWidth: true
                Layout.margins: Appearance.padding.normal
                spacing: Appearance.spacing.normal

                StyledRect {
                    Layout.preferredWidth: 40
                    Layout.preferredHeight: 40
                    radius: 20
                    color: Colours.palette.m3secondaryContainer

                    MaterialIcon {
                        anchors.centerIn: parent
                        text: entry.modelData.icon
                        color: Colours.palette.m3onSecondaryContainer
                        font.pointSize: Appearance.font.size.larger
                    }
                }

                ColumnLayout {
                    Layout.fillWidth: true
                    spacing: 0

                    StyledText {
                        Layout.fillWidth: true
                        text: entry.modelData.name
                        elide: Text.ElideRight
                    }

                    RowLayout {
                        Layout.fillWidth: true
                        spacing: Appearance.spacing.small

                        Rectangle {
                            Layout.preferredWidth: 8
                            Layout.preferredHeight: 8
                            radius: 4
                            color: entry.modelData.reachable ? Colours.palette.m3primary : Colours.palette.m3outline
                        }

                        StyledText {
                            Layout.fillWidth: true
                            text: entry.modelData.protocolLabel + " · " + (entry.modelData.reachable ? qsTr("Joignable") : qsTr("Hors ligne"))
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3outline
                            elide: Text.ElideRight
                        }
                    }
                }

                StyledRect {
                    objectName: "linkTrustedChip-" + entry.modelData.id
                    visible: entry.trusted
                    implicitWidth: chipRow.implicitWidth + Appearance.padding.normal * 2
                    implicitHeight: chipRow.implicitHeight + Appearance.padding.small * 2
                    radius: height / 2
                    color: Colours.palette.m3secondaryContainer

                    RowLayout {
                        id: chipRow

                        anchors.centerIn: parent
                        spacing: Appearance.spacing.small

                        StyledText {
                            text: qsTr("Confiance")
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3onSecondaryContainer
                        }

                        MaterialIcon {
                            text: "close"
                            color: Colours.palette.m3onSecondaryContainer
                            font.pointSize: Appearance.font.size.small

                            MouseArea {
                                objectName: "linkTrustedRemove-" + entry.modelData.id
                                anchors.fill: parent
                                anchors.margins: -Appearance.padding.small
                                cursorShape: Qt.PointingHandCursor
                                onClicked: Bridge.linkTools.removeTrusted(entry.modelData.id)
                            }
                        }
                    }
                }

                IconTextButton {
                    objectName: "linkForget-" + entry.modelData.id
                    visible: entry.modelData.paired
                    text: qsTr("Oublier")
                    icon: "link_off"
                    type: IconTextButton.Tonal
                    onClicked: Bridge.action("linkUnpair", {
                        deviceId: entry.modelData.id
                    })
                }
            }
        }

        StyledText {
            objectName: "linkEmpty"
            Layout.fillWidth: true
            Layout.margins: Appearance.padding.normal
            visible: page.link.devices.length === 0
            text: qsTr("Aucun appareil pour le moment. Ouvre LocalSend sur le téléphone, sur le même Wi-Fi, puis choisis « %1 ».").arg(page.pcName)
            font.pointSize: Appearance.font.size.small
            color: Colours.palette.m3outline
            wrapMode: Text.WordWrap
        }
    }

    SettingsSection {
        sectionId: "linkReception"
        label: qsTr("Réception")
        shown: page.link.enabled

        SettingsRow {
            rowId: "linkInbox"
            shown: page.link.enabled
            below: true
            hint: (page.inbox !== "" ? page.inbox + " · " : "") + SettingsIndex.desc("linkInbox")

            Flow {
                Layout.fillWidth: true
                spacing: Appearance.spacing.small

                IconTextButton {
                    text: qsTr("Choisir")
                    icon: "create_new_folder"
                    type: IconTextButton.Tonal
                    onClicked: {
                        const dir = Bridge.linkTools.pickFolder(page.inbox);
                        if (dir !== "")
                            page.setPref("link.inbox", dir);
                    }
                }

                IconTextButton {
                    text: qsTr("Ouvrir")
                    icon: "folder_open"
                    type: IconTextButton.Tonal
                    onClicked: Bridge.action("linkOpenInbox", {})
                }
            }
        }
    }

    IconTextButton {
        objectName: "linkSendFile"
        visible: page.link.enabled && page.link.canSend
        text: qsTr("Envoyer un fichier au téléphone")
        icon: "upload_file"
        checked: true
        onClicked: Bridge.linkTools.pickAndSend(page.link.sendTarget.id)
    }
}
