import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import "../.."

Page {
    id: page

    readonly property var s: Bridge.settings
    readonly property var music: s.music ?? ({})
    readonly property bool musicOn: music.enabled ?? true
    readonly property string service: music.service ?? "shazam"
    readonly property bool dictation: s.dictationEnabled ?? false

    function saveKey(key: string): void {
        Bridge.action("preference", {
            key: "music.auddKey",
            value: key
        });
    }

    pageId: "son"
    title: qsTr("Son et médias")
    subtitle: qsTr("Le volume, la musique et la dictée.")

    Columns {
        count: 3
        min: 160

        Repeater {
            model: [
                {key: "osd", title: qsTr("Volume à l’écran"), hint: qsTr("Quand tu le changes")},
                {key: "pill", title: qsTr("Musique en haut"), hint: qsTr("Le titre en cours")},
                {key: "lyrics", title: qsTr("Paroles"), hint: qsTr("Si elles existent")}
            ]

            Card {
                id: media

                required property var modelData
                pad: 12

                Wall {
                    Layout.fillWidth: true
                    Layout.preferredHeight: Appearance.px(172)

                    Pane {
                        visible: media.modelData.key !== "lyrics"
                        anchors.horizontalCenter: parent.horizontalCenter
                        y: media.modelData.key === "osd" ? (parent.height - height) / 2 : -radius
                        radius: Appearance.px(14)
                        width: Math.min(parent.width - Appearance.px(20), Appearance.px(130))
                        height: Appearance.px(media.modelData.key === "osd" ? 42 : 60)

                        Row {
                            anchors.centerIn: parent
                            spacing: Appearance.px(8)

                            I {
                                anchors.verticalCenter: parent.verticalCenter
                                text: media.modelData.key === "osd" ? "volume_up" : "graphic_eq"
                                size: 18
                            }
                            Rectangle {
                                visible: media.modelData.key === "osd"
                                anchors.verticalCenter: parent.verticalCenter
                                width: Appearance.px(68)
                                height: Appearance.px(6)
                                radius: height / 2
                                color: Qt.alpha(Colours.palette.m3onSurface, 0.2)

                                Rectangle {
                                    width: parent.width * 0.65
                                    height: parent.height
                                    radius: height / 2
                                    color: Colours.palette.m3primary
                                }
                            }
                            T {
                                visible: media.modelData.key === "pill"
                                anchors.verticalCenter: parent.verticalCenter
                                text: qsTr("Titre en cours")
                                size: 12.5
                                wrapMode: Text.NoWrap
                            }
                        }
                    }
                    Rectangle {
                        anchors.fill: parent
                        visible: media.modelData.key === "lyrics"
                        color: Qt.alpha(Colours.surfaceBase, 0.5)

                        Column {
                            anchors.centerIn: parent
                            width: parent.width - Appearance.px(12)
                            spacing: Appearance.px(6)

                            Repeater {
                                model: [qsTr("La ligne d’avant"), qsTr("La ligne chantée"), qsTr("La ligne d’après")]

                                T {
                                    required property string modelData
                                    required property int index

                                    width: parent.width
                                    text: modelData
                                    size: index === 1 ? 15 : 11.5
                                    bold: index === 1
                                    secondary: index !== 1
                                    horizontalAlignment: Text.AlignHCenter
                                }
                            }
                        }
                    }
                }
                SwitchRow {
                    objectName: media.modelData.key
                    title: media.modelData.title
                    hint: media.modelData.hint
                    value: page.s[media.modelData.key] ?? true
                    onToggled: v => page.pref(media.modelData.key, v)
                }
            }
        }
    }

    Columns {
        count: 2
        min: 320

        Card {
            RowLayout {
                spacing: Appearance.px(14)

                Tile {
                    icon: "music_note"
                    accent: true
                    side: 46
                }
                SwitchRow {
                    objectName: "musicEnabled"
                    title: qsTr("Reconnaître la musique")
                    hint: qsTr("Trouve le titre de ce que ton PC joue.")
                    value: page.musicOn
                    onToggled: v => page.pref("music.enabled", v)
                }
            }
            Heading {
                visible: page.musicOn
                title: qsTr("Service")
                hint: qsTr("AudD demande une clé personnelle")
            }
            Segments {
                visible: page.musicOn
                objectName: "musicService"
                name: "musicService"
                model: [{value: "shazam", label: "Shazam"}, {value: "audd", label: "AudD"}]
                current: page.service
                onChosen: v => page.pref("music.service", v)
            }
            RowLayout {
                visible: page.musicOn && page.service === "audd"
                spacing: Appearance.px(8)

                Rectangle {
                    Layout.fillWidth: true
                    implicitHeight: keyInput.implicitHeight + Appearance.px(14)
                    radius: Appearance.px(12)
                    color: Qt.alpha(Colours.palette.m3onSurface, 0.08)
                    border.width: 1
                    border.color: keyInput.activeFocus ? Colours.palette.m3primary : Colours.palette.m3outlineVariant

                    // Écriture seule : la clé n'est jamais relue ni affichée.
                    StyledTextField {
                        id: keyInput

                        objectName: "musicAuddKeyField"
                        anchors.centerIn: parent
                        width: parent.width - Appearance.px(20)
                        echoMode: TextInput.Password
                        placeholderText: (page.music.hasAuddKey ?? false) ? qsTr("Clé enregistrée") : qsTr("Coller la clé AudD")
                        onAccepted: {
                            if (text.trim() !== "")
                                page.saveKey(text);
                            text = "";
                        }
                    }
                }
                Btn {
                    objectName: "musicAuddKeyClear"
                    visible: page.music.hasAuddKey ?? false
                    icon: "key_off"
                    Accessible.name: qsTr("Effacer la clé")
                    onClicked: page.saveKey("")
                }
            }
            Line {
                visible: page.musicOn
            }
            Field {
                visible: page.musicOn
                title: qsTr("Morceaux trouvés")
                hint: qsTr("Gardés sur ton PC")

                Btn {
                    objectName: "musicClearHistory"
                    icon: "delete"
                    text: qsTr("Effacer")
                    onClicked: Bridge.action("musicClearHistory", {})
                }
            }
        }

        Card {
            RowLayout {
                spacing: Appearance.px(14)

                Tile {
                    icon: "mic"
                    accent: true
                    side: 46
                }
                SwitchRow {
                    objectName: "dictationEnabled"
                    title: qsTr("Dictée")
                    hint: qsTr("Maintiens la touche, parle, relâche.")
                    value: page.dictation
                    onToggled: v => page.pref("dictationEnabled", v)
                }
            }
            Field {
                visible: Bridge.dictationDownload >= 0
                hint: qsTr("Téléchargement : %1 % de %2 Mo").arg(Math.floor(Bridge.dictationDownload * 100)).arg(Bridge.dictationDownloadMb)

                Btn {
                    objectName: "dictationDownloadCancel"
                    text: qsTr("Annuler")
                    onClicked: Bridge.action("dictationCancelDownload", {})
                }
            }
            T {
                visible: !page.dictation
                text: qsTr("Premier usage : télécharge un modèle d’environ 550 Mo.")
                size: 12.5
                secondary: true
            }
            Field {
                title: qsTr("Touche à maintenir")
                hint: qsTr("Clique dessus pour la changer")

                KeyCaps {
                    objectName: "dictationKeyCaps"
                    Layout.preferredWidth: natural
                    combo: Bridge.vkName(Bridge.settings.dictationKey ?? 0xA5)
                }
                DictationKeyButton {
                    id: dictationKey

                    objectName: "dictationKey"
                    text: capturing ? qsTr("Appuie sur une touche…") : qsTr("Changer")
                    // Mêmes mesures et couleurs que Btn (v25).
                    implicitHeight: Math.max(Appearance.px(38), label.implicitHeight + Appearance.px(14))
                    Layout.fillWidth: true
                    Layout.maximumWidth: implicitWidth
                    label.Layout.fillWidth: true
                    label.wrapMode: Text.Wrap
                    label.elide: Text.ElideRight
                    horizontalPadding: Appearance.px(16)
                    font.pointSize: Appearance.px(14) * 0.75
                    font.weight: Font.Medium
                    iconLabel.font.pointSize: Appearance.px(19) * 0.75
                    inactiveColour: Qt.alpha(Colours.palette.m3onSurface, 0.11)
                    inactiveOnColour: Colours.palette.m3onSurface

                    Binding {
                        target: dictationKey.label.parent
                        property: "width"
                        value: Math.min(dictationKey.label.parent.implicitWidth, dictationKey.width - Appearance.px(16))
                    }
                }
            }
            Line {}
            Field {
                title: qsTr("Où ça écrit")
                hint: qsTr("Dans l’application ouverte")

                I {
                    text: "edit_note"
                }
            }
        }
    }
}
