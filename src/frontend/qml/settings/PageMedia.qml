import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.services
import qs.config
import ".."
import "."

// Indicateurs à l'écran, dictée vocale et reconnaissance musicale.
ColumnLayout {
    id: page

    property var host

    spacing: Appearance.spacing.larger

    SettingsSection {
        sectionId: "osd"
        label: qsTr("Affichage à l’écran")

        SettingsRow {
            rowId: "osd"
            preview: Component {
                SystemPreview {
                    kind: "osd"
                    value: osd.checked
                }
            }
            target: osd

            SettingsSwitch {
                id: osd

                objectName: "osdToggle"
                value: Bridge.settings.osd ?? true
                onToggled: Bridge.action("preference", {
                    key: "osd",
                    enabled: checked
                })
            }
        }

        SettingsRow {
            rowId: "pill"
            preview: Component {
                SystemPreview {
                    kind: "pill"
                    value: pill.checked
                }
            }
            target: pill

            SettingsSwitch {
                id: pill

                objectName: "pillToggle"
                value: Bridge.settings.pill ?? true
                onToggled: Bridge.action("preference", {
                    key: "pill",
                    enabled: checked
                })
            }
        }

        SettingsRow {
            rowId: "lyrics"
            preview: Component {
                SystemPreview {
                    kind: "lyrics"
                    value: lyrics.checked
                }
            }
            target: lyrics

            SettingsSwitch {
                id: lyrics

                objectName: "lyricsToggle"
                value: Bridge.settings.lyrics ?? true
                onToggled: Bridge.action("preference", {
                    key: "lyrics",
                    enabled: checked
                })
            }
        }
    }

    SettingsSection {
        sectionId: "dictation"
        label: qsTr("Dictée vocale")

        SettingsRow {
            rowId: "dictationEnabled"
            preview: Component {
                SystemPreview {
                    kind: "dictation"
                    value: dictation.checked
                    value2: ""
                }
            }
            target: dictation
            hint: Bridge.dictationDownload >= 0 ? qsTr("Téléchargement : %1 % de %2 Mo")
                .arg(Math.floor(Bridge.dictationDownload * 100)).arg(Bridge.dictationDownloadMb)
                : qsTr("Premier usage : télécharge un modèle d’environ 550 Mo.")

            TextButton {
                objectName: "dictationDownloadCancel"
                visible: Bridge.dictationDownload >= 0
                text: qsTr("Annuler")
                type: TextButton.Tonal
                onClicked: Bridge.action("dictationCancelDownload", {})
            }

            SettingsSwitch {
                id: dictation

                objectName: "dictationToggle"
                value: Bridge.settings.dictationEnabled ?? false
                onToggled: Bridge.action("preference", {
                    key: "dictationEnabled",
                    enabled: checked
                })
            }
        }

        SettingsRow {
            rowId: "dictationKey"
            preview: Component {
                SystemPreview {
                    kind: "dictation"
                    value: true
                    value2: Bridge.vkName(Bridge.settings.dictationKey ?? 0xA5)
                }
            }
            sub: true
            shown: Bridge.settings.dictationEnabled ?? false

            DictationKeyButton {
                objectName: "dictationKey"
            }
        }
    }

    SettingsSection {
        sectionId: "music"
        label: qsTr("Reconnaissance musicale")

        SettingsRow {
            rowId: "musicEnabled"
            target: musicEnabled

            SettingsSwitch {
                id: musicEnabled

                objectName: "musicToggle"
                value: Bridge.settings.music?.enabled ?? true
                onToggled: Bridge.action("preference", {
                    key: "music.enabled",
                    enabled: checked
                })
            }
        }

        SettingsRow {
            rowId: "musicService"
            sub: true
            shown: Bridge.settings.music?.enabled ?? true

            SettingsChips {
                namePrefix: "musicService-"
                model: [
                    {
                        label: qsTr("Shazam (par défaut)"),
                        value: "shazam"
                    },
                    {
                        label: qsTr("AudD"),
                        value: "audd"
                    }
                ]
                current: Bridge.settings.music?.service ?? "shazam"
                onChosen: value => Bridge.action("preference", {
                    key: "music.service",
                    value: value
                })
            }
        }

        SettingsRow {
            rowId: "musicAuddKey"
            sub: true
            shown: (Bridge.settings.music?.enabled ?? true) && (Bridge.settings.music?.service ?? "shazam") === "audd"

            // Champ en écriture seule : la clé part chiffrée côté backend (DPAPI) et n'est jamais relue ni affichée.
            StyledRect {
                id: keyBox

                function submit(): void {
                    if (keyInput.text.trim().length === 0)
                        return;
                    Bridge.action("preference", {
                        key: "music.auddKey",
                        value: keyInput.text
                    });
                    keyInput.text = "";
                }

                Layout.preferredWidth: 220
                Layout.maximumWidth: 220
                Layout.minimumWidth: 120
                Layout.fillWidth: true
                implicitHeight: keyInput.implicitHeight + Appearance.padding.small * 2
                color: Colours.layer(Colours.palette.m3surfaceContainer, 2)
                radius: Appearance.rounding.small
                border.width: 1
                border.color: keyInput.activeFocus ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3outline, 0.3)

                StyledTextField {
                    id: keyInput

                    objectName: "musicAuddKeyField"
                    anchors.centerIn: parent
                    width: parent.width - Appearance.padding.normal
                    echoMode: TextInput.Password
                    placeholderText: (Bridge.settings.music?.hasAuddKey ?? false) ? qsTr("Clé enregistrée") : qsTr("Coller la clé AudD")
                    onAccepted: keyBox.submit()
                }
            }

            IconTextButton {
                objectName: "musicAuddKeyClear"
                visible: Bridge.settings.music?.hasAuddKey ?? false
                text: qsTr("Effacer la clé")
                icon: "key_off"
                type: IconTextButton.Tonal
                onClicked: Bridge.action("preference", {
                    key: "music.auddKey",
                    value: ""
                })
            }
        }

        SettingsRow {
            rowId: "musicClearHistory"
            sub: true
            shown: Bridge.settings.music?.enabled ?? true

            IconTextButton {
                objectName: "musicClearHistory"
                text: qsTr("Effacer l’historique")
                icon: "delete_sweep"
                type: IconTextButton.Tonal
                onClicked: Bridge.action("musicClearHistory", {})
            }
        }
    }
}
