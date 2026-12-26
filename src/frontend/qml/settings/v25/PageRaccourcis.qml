import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import ".."

Page {
    id: page

    readonly property var s: Bridge.settings
    readonly property var all: Array.from(s.shortcuts ?? [])

    // Listés dans les cartes « Ouvrir » et « Agir » ; « Réglages avancés » montre tous les autres.
    readonly property var shown: ["dashboard", "palette", "settings", "wallpaper", "overview", "capture", "pin", "music", "lock", "rescue"]
    // Les touches locales au panneau sont gérées en QML : le backend ne les liste pas.
    readonly property var extras: all.filter(s => !shown.includes(s.id)).concat([
        {group: qsTr("Dans le panneau"), label: qsTr("Changer d’onglet"), combo: "Ctrl+1 … Ctrl+4"},
        {group: qsTr("Dans le panneau"), label: qsTr("Historique du presse-papiers"), combo: "Ctrl+H"},
        {group: qsTr("Dans le panneau"), label: qsTr("Rechercher"), combo: "Ctrl+F"},
        {group: qsTr("Dans le panneau"), label: qsTr("Fermer le panneau"), combo: "Échap"}
    ])

    pageId: "raccourcis"
    title: qsTr("Raccourcis")
    subtitle: qsTr("Clique sur le crayon, puis appuie sur les nouvelles touches.")

    Card {
        Heading {
            title: qsTr("La touche Windows ouvre")
        }
        Columns {
            count: 5
            min: 84
            gap: 8

            Repeater {
                model: [
                    {value: "palette", icon: "search", label: qsTr("La recherche")},
                    {value: "dashboard", icon: "dashboard", label: qsTr("Le tableau de bord")},
                    {value: "dock", icon: "dock_to_bottom", label: qsTr("Le dock")},
                    {value: "clipboard", icon: "content_paste", label: qsTr("Le presse-papiers")},
                    {value: "none", icon: "block", label: qsTr("Rien")}
                ]

                Choice {
                    id: win

                    required property var modelData

                    objectName: "winKey-" + modelData.value
                    title: modelData.label
                    previewHeight: 76
                    selected: (page.s.winKeyTarget ?? "palette") === modelData.value
                    onPicked: page.pref("winKeyTarget", modelData.value)
                    preview: Component {
                        Wall {
                            Tile {
                                anchors.centerIn: parent
                                icon: win.modelData.icon
                                accent: true
                                side: 46
                            }
                        }
                    }
                }
            }
        }
    }

    Card {
        SwitchRow {
            objectName: "altTab"
            title: qsTr("Alt+Tab de Winlestia")
            hint: qsTr("Remplace celui de Windows. Ctrl+Alt+Tab le laisse ouvert.")
            value: page.s.altTab ?? true
            onToggled: v => page.pref("altTab", v)
        }
    }

    Columns {
        count: 2
        min: 330

        Repeater {
            model: [
                {title: qsTr("Ouvrir"), rows: [
                    {id: "dashboard", icon: "dashboard", label: qsTr("Tableau de bord")},
                    {id: "palette", icon: "search", label: qsTr("Commande rapide")},
                    {id: "settings", icon: "settings", label: qsTr("Paramètres")},
                    {id: "wallpaper", icon: "wallpaper", label: qsTr("Fond d’écran")},
                    {id: "overview", icon: "select_window", label: qsTr("Toutes les fenêtres")}
                ]},
                {title: qsTr("Agir"), rows: [
                    {id: "capture", icon: "screenshot_region", label: qsTr("Capturer l’écran")},
                    {id: "pin", icon: "keep", label: qsTr("Garder au premier plan")},
                    {id: "music", icon: "music_note", label: qsTr("Reconnaître la musique")},
                    {id: "lock", icon: "lock", label: qsTr("Verrouiller")},
                    {id: "rescue", icon: "healing", label: qsTr("Restaurer le bureau")}
                ]}
            ]

            Card {
                id: group

                required property var modelData

                Heading {
                    title: group.modelData.title
                }
                Repeater {
                    model: group.modelData.rows

                    GridLayout {
                        id: line

                        required property var modelData
                        readonly property var entry: page.all.find(x => x.id === modelData.id) ?? ({})

                        objectName: "shortcutRow-" + modelData.id

                        Layout.fillWidth: true
                        columns: width > Appearance.px(360) ? 2 : 1
                        rowSpacing: Appearance.px(4)

                        RowLayout {
                            Layout.fillWidth: true
                            spacing: Appearance.px(12)

                            I {
                                text: line.modelData.icon
                            }
                            T {
                                text: line.modelData.label
                                size: 14.5
                            }
                        }
                        RowLayout {
                            Layout.alignment: Qt.AlignRight
                            spacing: Appearance.px(8)

                            KeyCaps {
                                combo: line.entry.combo ?? ""
                                muted: !(line.entry.active ?? true)
                            }
                            Btn {
                                objectName: "shortcutReset-" + line.modelData.id
                                visible: (line.entry.configurable ?? false) && line.entry.combo !== line.entry.defaultCombo
                                icon: "restart_alt"
                                color: "transparent"
                                Accessible.name: qsTr("Rétablir %1").arg(line.modelData.label)
                                onClicked: Bridge.action("shortcut-reset", {
                                    id: line.modelData.id
                                })
                            }
                            Btn {
                                objectName: "edit-" + line.modelData.id
                                readonly property bool fixed: !(line.entry.configurable ?? false)

                                icon: fixed ? "lock" : "edit"
                                color: "transparent"
                                enabled: !fixed
                                Accessible.name: qsTr("Modifier %1").arg(line.modelData.label)
                                onClicked: page.host?.openShortcutDialog(line.modelData.id, line.entry.label)
                            }
                        }
                        T {
                            Layout.columnSpan: line.columns
                            visible: text !== ""
                            readonly property bool alert: !!line.entry.warning ||
                                (line.entry.configurable === true && line.entry.active === false)
                            text: line.entry.warning ? qsTr(line.entry.warning)
                                : line.entry.configurable === false ? (line.entry.reason ? qsTr(line.entry.reason) : "")
                                : alert ? qsTr("Inactif : une autre application utilise cette combinaison.") : ""
                            size: 12.5
                            color: alert ? Colours.palette.m3error : Colours.palette.m3outlineText
                        }
                    }
                }
            }
        }
    }

    Card {
        Field {
            title: qsTr("Et ce cadenas ?")
            hint: qsTr("Il marque les raccourcis fixes, comme « Restaurer le bureau » qui sert en cas de problème.")

            I {
                text: "lock"
            }
        }
    }

    Advanced {
        summary: qsTr("Rangement des fenêtres, secours, dictée, raccourcis dans les panneaux")
        content: Component {
            Card {
                Repeater {
                    model: page.extras

                    GridLayout {
                        id: extra

                        required property var modelData
                        required property int index
                        readonly property string group: modelData.group ?? ""
                        readonly property bool local: modelData.id === undefined

                        objectName: "extra-" + (modelData.id ?? modelData.combo)
                        Layout.fillWidth: true
                        columns: width > Appearance.px(520) ? 2 : 1
                        rowSpacing: Appearance.px(6)

                        T {
                            Layout.columnSpan: extra.columns
                            visible: extra.index === 0 || page.extras[extra.index - 1].group !== extra.group
                            text: qsTr(extra.group)
                            size: 12.5
                            secondary: true
                        }
                        Heading {
                            Layout.minimumWidth: 0
                            Layout.preferredWidth: 0
                            title: qsTr(extra.modelData.label)
                            hint: extra.local ? qsTr("Actif seulement quand le panneau est ouvert.")
                                : extra.modelData.warning ? qsTr(extra.modelData.warning)
                                : extra.modelData.reason ? qsTr(extra.modelData.reason) : ""
                        }
                        RowLayout {
                            Layout.fillWidth: true
                            Layout.minimumWidth: 0
                            Layout.maximumWidth: implicitWidth
                            Layout.alignment: Qt.AlignRight
                            spacing: Appearance.px(8)

                            KeyCaps {
                                combo: extra.modelData.combo ?? ""
                                muted: true
                                Layout.fillWidth: true
                                Layout.minimumWidth: 0
                                Layout.maximumWidth: natural
                            }
                            I {
                                text: "lock"
                            }
                        }
                    }
                }
            }
        }
    }
}
