import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."

Page {
    id: page

    readonly property var s: Bridge.settings
    readonly property bool tiling: s.autoTile ?? false
    readonly property string outline: !(s.accentBorders ?? true) ? "none" : (s.activeBorderOnly ?? false) ? "active" : "all"

    // Deux petites fenêtres sur le fond : libres ou rangées, avec ou sans contour.
    component Windows: Wall {
        id: wall

        property bool tiled: false
        property int lit: 0

        Repeater {
            model: wall.tiled ? [[0.04, 0.08, 0.45, 0.84], [0.51, 0.08, 0.45, 0.4], [0.51, 0.52, 0.45, 0.4]]
                : [[0.1, 0.12, 0.48, 0.62], [0.42, 0.3, 0.48, 0.6]]

            Pane {
                required property var modelData
                required property int index

                x: wall.width * modelData[0]
                y: wall.height * modelData[1]
                width: wall.width * modelData[2]
                height: wall.height * modelData[3]
                border.width: index < wall.lit ? Appearance.px(2.5) : 1
                border.color: index < wall.lit ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3onSurface, 0.2)
            }
        }
    }

    pageId: "fenetres"
    title: qsTr("Fenêtres")
    subtitle: qsTr("Comment tes applications se placent et se présentent.")

    Card {
        Heading {
            title: qsTr("Placement")
        }
        Columns {
            count: 2
            min: 230

            Repeater {
                model: [
                    {tiled: false, label: qsTr("Libre"), hint: qsTr("Tu les places toi-même")},
                    {tiled: true, label: qsTr("Rangement automatique"), hint: qsTr("Elles se partagent l’écran sans se recouvrir")}
                ]

                Choice {
                    id: place

                    required property var modelData

                    objectName: modelData.tiled ? "place-tiled" : "place-free"
                    title: modelData.label
                    hint: modelData.hint
                    previewHeight: 140
                    selected: page.tiling === modelData.tiled
                    onPicked: page.pref("autoTile", modelData.tiled)
                    preview: Component {
                        Windows {
                            tiled: place.modelData.tiled
                        }
                    }
                }
            }
        }
    }

    Card {
        Heading {
            title: qsTr("Contour coloré")
        }
        Columns {
            count: 3
            min: 150

            Repeater {
                model: [
                    {value: "none", label: qsTr("Aucun"), lit: 0},
                    {value: "active", label: qsTr("Fenêtre active seulement"), lit: 1},
                    {value: "all", label: qsTr("Toutes les fenêtres"), lit: 3}
                ]

                Choice {
                    id: edge

                    required property var modelData

                    objectName: "outline-" + modelData.value
                    title: modelData.label
                    selected: page.outline === modelData.value
                    onPicked: {
                        page.pref("accentBorders", modelData.value !== "none");
                        if (modelData.value !== "none")
                            page.pref("activeBorderOnly", modelData.value === "active");
                    }
                    preview: Component {
                        Windows {
                            tiled: true
                            lit: edge.modelData.lit
                        }
                    }
                }
            }
        }
    }

    Columns {
        count: 2
        min: 280

        Card {
            SwitchRow {
                objectName: "quietFullscreen"
                title: qsTr("Rester discret en plein écran")
                hint: qsTr("Rien ne s’affiche pendant un jeu ou un film")
                value: page.s.quietFullscreen ?? true
                onToggled: v => page.pref("quietFullscreen", v)
            }
        }
        Card {
            EndSlider {
                objectName: "iconSize"
                title: qsTr("Taille des aperçus")
                valueText: qsTr("%1 px").arg(Math.round(live))
                low: qsTr("Petits")
                high: qsTr("Grands")
                from: 40
                to: 80
                stepSize: 2
                value: page.s.iconSize ?? 56
                onMoved: v => page.pref("iconSize", Math.round(v))
            }
        }
    }

    Advanced {
        summary: qsTr("Applications jamais rangées, raccourcis de rangement")
        content: Component {
            Card {
                Heading {
                    objectName: "tileExclusions"
                    title: qsTr("Applications jamais rangées")
                }
                T {
                    visible: (page.s.tileExclusions ?? []).length === 0
                    text: qsTr("Aucune application exclue.")
                    secondary: true
                }
                Repeater {
                    model: page.s.tileExclusions ?? []

                    Field {
                        id: excluded

                        required property string modelData

                        title: modelData

                        Btn {
                            objectName: "tileExclusionRemove-" + excluded.modelData
                            icon: "close"
                            Accessible.name: qsTr("Retirer")
                            onClicked: Bridge.action("preference", {
                                key: "tileExclusionRemove",
                                value: excluded.modelData
                            })
                        }
                    }
                }
                Line {
                    objectName: "tileShortcuts"
                }
                Repeater {
                    model: [
                        [qsTr("Passer à la tuile voisine"), "Ctrl+Alt+←↑→↓"],
                        [qsTr("Échanger deux tuiles"), qsTr("Ctrl+Alt+Maj+←↑→↓")],
                        [qsTr("Détacher ou rattacher la fenêtre"), qsTr("Ctrl+Alt+Maj+F")],
                        [qsTr("Agrandir la zone"), qsTr("Ctrl+Alt+Maj++")],
                        [qsTr("Exclure l’application"), qsTr("Ctrl+Alt+Maj+X")]
                    ]

                    GridLayout {
                        id: keys

                        required property var modelData

                        Layout.fillWidth: true
                        Layout.minimumWidth: 0
                        columns: width > Appearance.px(420) ? 2 : 1

                        T {
                            Layout.fillWidth: true
                            Layout.minimumWidth: 0
                            Layout.preferredWidth: 0
                            text: keys.modelData[0]
                        }
                        KeyCaps {
                            Layout.alignment: Qt.AlignRight
                            Layout.fillWidth: true
                            Layout.minimumWidth: 0
                            Layout.maximumWidth: natural
                            combo: keys.modelData[1]
                            muted: true
                        }
                    }
                }
                T {
                    text: qsTr("À la souris : fais glisser une fenêtre sur une autre pour les échanger.")
                    size: 13
                    secondary: true
                }
            }
        }
    }
}
