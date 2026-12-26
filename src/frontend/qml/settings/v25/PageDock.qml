import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import "../../DockItems.js" as DockItems

Page {
    id: page

    readonly property var s: Bridge.settings
    readonly property string behaviour: (s.dockAutoHide ?? true) ? "hide" : (s.dockFloating ?? false) ? "float" : "set"
    readonly property var layout: DockItems.normalize(s.dockBar, s.dockDrawer)
    function send(next: var): void {
        const n = DockItems.normalize(next.bar, next.drawer);
        Bridge.action("dockLayout", {
            bar: n.bar,
            drawer: n.drawer
        });
    }

    // place : « bar », « drawer » ou « hidden ».
    function place(id: string, place: string, before: string): void {
        const bar = layout.bar.filter(x => x !== id), drawer = layout.drawer.filter(x => x !== id);
        const list = place === "bar" ? bar : place === "drawer" ? drawer : null;
        // Lâché sur lui-même : rien ne bouge.
        if (before === id && where(id) === place)
            return;
        if (list) {
            const at = list.indexOf(before);
            list.splice(at < 0 ? list.length : at, 0, id);
        }
        if (bar.join() === layout.bar.join() && drawer.join() === layout.drawer.join())
            return;
        send({
            bar: bar,
            drawer: drawer
        });
    }

    function where(id: string): string {
        return layout.bar.includes(id) ? "bar" : layout.drawer.includes(id) ? "drawer" : "hidden";
    }

    function allowed(id: string, place: string): bool {
        if (id === "tray")
            return place === "bar";
        if (id === "settings")
            return place !== "hidden";
        return !DockItems.isLauncher(id) || place !== "drawer";
    }

    pageId: "dock"
    title: qsTr("Dock")
    subtitle: qsTr("La barre du bas : tes applications et les boutons rapides.")

    Desk {
        id: preview

        Layout.fillWidth: true
        Layout.preferredHeight: Appearance.px(262)
        radius: Appearance.px(24)
        app: false
        dockZoom: 1.5 * (page.s.dockScale ?? 100) / 100
        floating: page.behaviour !== "set"

        Rectangle {
            objectName: "livePreviewLabel"
            x: Appearance.px(12)
            y: Appearance.px(12)
            width: liveText.implicitWidth + Appearance.px(16)
            height: liveText.implicitHeight + Appearance.px(6)
            radius: Appearance.px(6)
            color: Qt.alpha(Colours.surfaceBase, 0.7)

            T {
                id: liveText

                anchors.centerIn: parent
                text: qsTr("Aperçu en direct")
                size: 12.5
                secondary: true
                wrapMode: Text.NoWrap
            }
        }
    }

    Card {
        Heading {
            title: qsTr("Comment il se comporte")
        }
        Columns {
            count: 3
            min: 118
            gap: 12

            Repeater {
                model: [
                    {value: "hide", label: qsTr("Il se cache"), hint: qsTr("Il revient quand la souris touche le bas")},
                    {value: "float", label: qsTr("Toujours visible, flottant"), hint: qsTr("Arrondi, détaché du bord")},
                    {value: "set", label: qsTr("Toujours visible, posé"), hint: qsTr("Collé au bord de l’écran")}
                ]

                Choice {
                    id: how

                    required property var modelData

                    objectName: "dock-" + modelData.value
                    title: modelData.label
                    hint: modelData.hint
                    previewHeight: 104
                    selected: page.behaviour === modelData.value
                    onPicked: {
                        page.pref("dockAutoHide", modelData.value === "hide");
                        if (modelData.value !== "hide")
                            page.pref("dockFloating", modelData.value === "float");
                    }
                    preview: Component {
                        Desk {
                            icons: 4
                            hidden: how.modelData.value === "hide"
                            floating: how.modelData.value === "float"
                        }
                    }
                }
            }
        }
    }

    Card {
        EndSlider {
            objectName: "dockScale"
            title: qsTr("Taille")
            valueText: qsTr("%1 %").arg(Math.round(live))
            low: qsTr("Petit")
            high: qsTr("Grand")
            from: 75
            to: 150
            stepSize: 5
            previewSurface: "dock"
            value: page.s.dockScale ?? 100
            onMoved: v => page.pref("dockScale", Math.round(v))
        }
    }

    Card {
        objectName: "dockLayoutCard"

        Heading {
            title: qsTr("Boutons rapides")
            hint: qsTr("Voici ton dock. Choisis les boutons et leur place.")
        }
        DockEditor {
            objectName: "dockEditor"
            Layout.fillWidth: true
            owner: page
        }
    }

    Card {
        objectName: "compagnonsRenvoi"

        RowLayout {
            Layout.fillWidth: true
            spacing: Appearance.px(12)

            Heading {
                title: qsTr("Compagnons IA")
                hint: qsTr("Ils se règlent dans l’onglet IA.")
            }
            Btn {
                objectName: "compagnonsOuvrir"
                text: qsTr("Ouvrir")
                onClicked: page.host?.go("ia")
            }
        }
    }

    Advanced {
        summary: qsTr("Afficher le dock, barre de Windows, batterie des accessoires")
        content: Component {
            Card {
                // Relit les appareils appairés à l'ouverture de la section.
                Component.onCompleted: Bridge.action("peripheralsRefresh", {})

                SwitchRow {
                    objectName: "dockVisible"
                    title: qsTr("Afficher le dock")
                    value: page.s.dockVisible ?? true
                    onToggled: v => page.pref("dockVisible", v)
                }
                SwitchRow {
                    objectName: "replaceTaskbar"
                    title: qsTr("Remplacer la barre de Windows")
                    hint: qsTr("La barre des tâches est cachée")
                    value: page.s.replaceTaskbar ?? true
                    onToggled: v => page.pref("replaceTaskbar", v)
                }
                SwitchRow {
                    objectName: "peripheralBattery"
                    title: qsTr("Batterie des accessoires")
                    hint: qsTr("Casque, manette, souris et clavier sans fil")
                    value: page.s.peripheralBattery ?? true
                    onToggled: v => page.pref("peripheralBattery", v)
                }
                Btn {
                    objectName: "dockLayoutReset"
                    icon: "undo"
                    text: qsTr("Rangement d’origine")
                    onClicked: page.send(DockItems.defaults())
                }
                Btn {
                    objectName: "peripheralsRefresh"
                    icon: "refresh"
                    text: qsTr("Actualiser les accessoires")
                    onClicked: Bridge.action("peripheralsRefresh", {})
                }
                T {
                    objectName: "peripheralEmpty"
                    visible: (Bridge.peripherals?.paired?.length ?? 0) === 0
                    text: qsTr("Aucun appareil appairé détecté")
                    secondary: true
                }
                Repeater {
                    model: Bridge.peripherals?.paired ?? []

                    ColumnLayout {
                        id: device

                        required property var modelData
                        readonly property var live: Array.from(Bridge.peripherals?.devices ?? []).find(d => d.id === modelData.id)

                        Layout.fillWidth: true
                        spacing: Appearance.px(6)

                        Line {}
                        SwitchRow {
                            title: device.modelData.kind === "laptop" ? qsTr("Batterie de l'ordinateur") : (device.modelData.name ?? "")
                            hint: (device.modelData.connected ?? false) && typeof device.modelData.percent === "number"
                                ? qsTr("Affiché dans le dock, %1 %").arg(Math.round(device.modelData.percent))
                                : qsTr("Affiché dans le dock")
                            value: !(device.live?.hidden ?? false)
                            onToggled: v => Bridge.action("peripheralVisibility", {
                                id: device.modelData.id,
                                visible: v
                            })
                        }
                        Segments {
                            visible: device.modelData.kind !== "laptop"
                            name: "peripheralKind-" + device.modelData.id
                            model: [
                                {value: "auto", label: qsTr("Automatique")},
                                {value: "headset", label: qsTr("Casque")},
                                {value: "gamepad", label: qsTr("Manette")},
                                {value: "mouse", label: qsTr("Souris")},
                                {value: "keyboard", label: qsTr("Clavier")},
                                {value: "other", label: qsTr("Autre")}
                            ]
                            current: device.modelData.overridden ? device.modelData.kind : "auto"
                            onChosen: v => Bridge.action("peripheralKind", {
                                id: device.modelData.id,
                                kind: v
                            })
                        }
                    }
                }
            }
        }
    }
}
