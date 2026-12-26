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
    readonly property string mode: Bridge.themeMode
    readonly property real motionNow: (s.motionScale ?? 1) <= 0.01 ? 0 : (s.motionScale ?? 1) <= 0.75 ? 0.5 : 1
    readonly property real transparency: Math.round((1 - Bridge.glassOpacity) * 100)

    pageId: "apparence"
    title: qsTr("Apparence")
    subtitle: qsTr("Couleurs, verre et mouvement de tout Winlestia.")

    Card {
        T {
            text: qsTr("Thème")
            size: 16
            bold: true
        }
        Columns {
            count: 4
            min: 150
            gap: 12

            Repeater {
                model: [
                    {value: "auto", label: qsTr("Suivre mon fond d’écran")},
                    {value: "light", label: qsTr("Clair")},
                    {value: "dark", label: qsTr("Sombre")},
                    {value: "custom", label: qsTr("Mes couleurs")}
                ]

                Choice {
                    id: theme

                    required property var modelData

                    objectName: "theme-" + modelData.value
                    title: modelData.label
                    selected: page.mode === modelData.value
                    onPicked: {
                        Bridge.action("theme", {
                            mode: modelData.value,
                            dark: modelData.value === "dark"
                        });
                        if (modelData.value === "custom")
                            page.host?.openCustomEditor();
                    }
                    preview: Component {
                        Desk {
                            id: mini

                            icons: 5
                            panel: true

                            tone: theme.modelData.value === "auto" ? "" : theme.modelData.value
                            I {
                                anchors.right: parent.right
                                anchors.top: parent.top
                                anchors.margins: Appearance.px(8)
                                visible: theme.modelData.value === "custom" && !theme.selected
                                text: "palette"
                            }
                        }
                    }
                }
            }
        }
    }

    Card {
        T {
            text: qsTr("Matière des panneaux")
            size: 16
            bold: true
        }
        Columns {
            count: 4
            min: 150
            gap: 12

            Repeater {
                model: [
                    {value: "clair", label: qsTr("Clair"), hint: qsTr("Très transparent"), alpha: 0.3},
                    {value: "givre", label: qsTr("Givré"), hint: qsTr("Flou et doux"), alpha: 0.55},
                    {value: "profond", label: qsTr("Profond"), hint: qsTr("Dense, lisible partout"), alpha: 0.85},
                    {value: "actuel", label: qsTr("Classique"), hint: qsTr("Le verre d’origine"), alpha: 0.7}
                ]

                Choice {
                    id: glass

                    required property var modelData

                    objectName: "glass-" + modelData.value
                    title: modelData.label
                    hint: modelData.hint
                    previewHeight: 92
                    selected: Bridge.glassStyle === modelData.value
                    onPicked: page.pref("glassStyle", modelData.value)
                    preview: Component {
                        Wall {
                            Pane {
                                anchors.fill: parent
                                anchors.margins: Appearance.px(14)
                                strength: glass.modelData.alpha

                                Column {
                                    anchors.centerIn: parent

                                    T {
                                        text: "Aa"
                                        size: 20
                                        bold: true
                                        horizontalAlignment: Text.AlignHCenter
                                    }
                                    T {
                                        text: "12:34"
                                        size: 12
                                        secondary: true
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
        EndSlider {
            readonly property bool custom: page.mode === "custom"

            objectName: "transparencySlider"
            Layout.topMargin: Appearance.px(6)
            enabled: page.mode === "auto" || (custom && !!page.s.customGlass)
            title: qsTr("Transparence")
            valueText: qsTr("%1 %").arg(Math.round(live))
            low: qsTr("Opaque")
            high: qsTr("Transparent")
            from: 5
            to: 98
            value: page.transparency
            onMoved: v => page.pref(custom ? "customGlassOpacity" : "glassOpacity", 1 - Math.round(v) / 100)
        }
    }

    Columns {
        count: 2
        min: 320

        Card {
            EndSlider {
                objectName: "uiScalePercentSlider"
                title: qsTr("Taille de l’interface")
                valueText: qsTr("%1 %").arg(Math.round(live))
                low: qsTr("Petite")
                high: qsTr("Grande")
                from: 80
                to: 150
                stepSize: 5
                commitOnRelease: true
                value: page.s.uiScalePercent ?? 100
                onMoved: v => {
                    scaleLater.value = Math.round(v);
                    scaleLater.restart();
                }
            }
        }
        Card {
            T {
                text: qsTr("Animations")
                size: 16
                bold: true
            }
            Segments {
                objectName: "motion"
                name: "motion"
                model: [
                    {value: 0, label: qsTr("Aucune")},
                    {value: 0.5, label: qsTr("Rapides")},
                    {value: 1, label: qsTr("Fluides")}
                ]
                current: page.motionNow
                onChosen: v => page.pref("motion", v)
            }
        }
    }

    // Comme la page actuelle : l'interface n'est redimensionnée qu'une fois la poignée posée.
    Timer {
        id: scaleLater

        property int value
        interval: 400
        onTriggered: page.pref("uiScalePercent", value)
        // Page quittée avant la fin du délai : la taille en attente est quand même envoyée.
        Component.onDestruction: if (running)
            page.pref("uiScalePercent", value)
    }

    Advanced {
        summary: qsTr("Cadre de l’écran, mode économe")
        content: Component {
            Card {
                SwitchRow {
                    objectName: "screenFrame"
                    title: qsTr("Cadre autour de l’écran")
                    hint: qsTr("Une bordure aux couleurs du thème")
                    value: Bridge.frameEnabled
                    onToggled: v => page.pref("screenFrame", v)
                }
                EndSlider {
                    objectName: "frameThickness"
                    title: qsTr("Épaisseur du cadre")
                    valueText: Math.round(live)
                    low: qsTr("Fin")
                    high: qsTr("Épais")
                    from: 4
                    to: 40
                    value: Bridge.frameThickness
                    onMoved: v => page.pref("frameThickness", Math.round(v))
                }
                Line {}
                SwitchRow {
                    objectName: "reducedEffects"
                    title: qsTr("Mode économe")
                    hint: qsTr("Moins d’effets pour les petits ordinateurs")
                    value: Bridge.reducedEffects
                    onToggled: v => page.pref("reducedEffects", v)
                }
            }
        }
    }
}
