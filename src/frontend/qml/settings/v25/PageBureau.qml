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
    // Les Winjets les plus courants d’abord, dans l’ordre de la maquette ; les autres suivent.
    readonly property var drawn: ["horloge", "meteo", "lecteur", "calendrier", "systeme", "notes"].map(k => "winlestia." + k)
    readonly property var packages: {
        const rank = p => {
            const i = drawn.indexOf(p.id);
            return i < 0 ? drawn.length : i;
        };
        return Array.from(Bridge.winjets.packages ?? []).sort((a, b) => rank(a) - rank(b));
    }
    readonly property var instances: Array.from(Bridge.winjets.instances ?? [])
    property bool all: false
    // Paquet dont la désinstallation attend confirmation.
    property var removing: null

    function about(pkg): string {
        const hosts = pkg.network ?? [];
        // Seul un accès réseau est signalé ici ; son absence est confirmée au moment d’importer.
        const lines = pkg.author ? [qsTr("par %1").arg(pkg.author)] : [];
        if (hosts.length > 0)
            lines.push(qsTr("Accès réseau : %1").arg(hosts.join(", ")));
        return lines.join("\n");
    }

    pageId: "bureau"
    title: qsTr("Bureau et Winjets")
    subtitle: qsTr("Ton fond d’écran, et les petits objets posés dessus.")

    Columns {
        count: 2
        min: 250
        weights: [1.35, 1]

        Desk {
            Layout.preferredHeight: Appearance.px(262)
            radius: Appearance.px(22)
            app: false
            dock: false

            Repeater {
                model: [
                    {icon: "", label: "12:34", px: 0.08, py: 0.14, w: 0.26, h: 0.37},
                    {icon: "partly_cloudy_day", label: "14°", px: 0.37, py: 0.14, w: 0.21, h: 0.37},
                    {icon: "skip_previous  play_arrow  skip_next", label: "", px: 0.08, py: 0.57, w: 0.50, h: 0.27}
                ]

                Pane {
                    id: jet

                    required property var modelData

                    x: parent.width * modelData.px
                    y: parent.height * modelData.py
                    width: Math.max(parent.width * modelData.w, content.implicitWidth + Appearance.px(16))
                    height: parent.height * modelData.h

                    Row {
                        id: content

                        anchors.centerIn: parent
                        spacing: Appearance.px(8)

                        Repeater {
                            model: jet.modelData.icon.split("  ").filter(n => n !== "")

                            I {
                                required property string modelData

                                anchors.verticalCenter: parent.verticalCenter
                                text: modelData
                                color: Colours.palette.m3primary
                            }
                        }
                        T {
                            anchors.verticalCenter: parent.verticalCenter
                            visible: text !== ""
                            text: jet.modelData.label
                            size: jet.modelData.icon === "" ? 30 : 20
                            bold: true
                            wrapMode: Text.NoWrap
                        }
                    }
                }
            }
        }

        Card {
            Layout.fillHeight: true

            Heading {
                title: qsTr("Fond d’écran")
                hint: qsTr("Les couleurs de Winlestia le suivent.")
            }
            Btn {
                objectName: "wallpaper"
                primary: true
                icon: "wallpaper"
                text: qsTr("Changer le fond")
                onClicked: {
                    Bridge.closePanel();
                    Bridge.shellEvent("wallpaper-switcher");
                }
            }
            Line {}
            Heading {
                title: qsTr("Winjets")
            }
            Btn {
                objectName: "editWinjets"
                icon: "edit"
                text: qsTr("Déplacer et modifier")
                selected: Bridge.winjets.editMode
                onClicked: Bridge.winjets.setEditMode(!Bridge.winjets.editMode)
            }
            Btn {
                objectName: "recoverWinjets"
                icon: "grid_view"
                text: qsTr("Tout rassembler")
                onClicked: Bridge.winjets.recoverAll()
            }
        }
    }

    Card {
        objectName: "winjetsGallery"

        Heading {
            title: qsTr("Ajouter un Winjet")
            hint: qsTr("Clique pour le poser sur ton bureau.")
        }
        Columns {
            count: page.all ? Math.max(1, page.packages.length) : Math.min(6, Math.max(1, page.packages.length))
            min: page.all ? 160 : 96
            gap: 10

            Repeater {
                model: page.all ? page.packages : page.packages.slice(0, 6)

                ColumnLayout {
                    id: jetCell

                    required property var modelData

                    Layout.fillWidth: true
                    Layout.alignment: Qt.AlignTop

                    Choice {
                        id: jetChoice

                        readonly property var modelData: jetCell.modelData
                        readonly property bool placed: page.instances.some(i => i.packageId === modelData.id)

                        objectName: "winjet-" + modelData.id
                        title: qsTr(modelData.name ?? modelData.id)
                        hint: page.about(modelData)
                        previewHeight: 66
                        Accessible.role: Accessible.Button
                        onPicked: Bridge.winjets.add(modelData.id)
                        preview: Component {
                            Wall {
                                Image {
                                    id: shot

                                    anchors.fill: parent
                                    anchors.margins: Appearance.px(6)
                                    visible: !vignette.visible
                                    source: !vignette.visible && jetChoice.modelData.preview
                                        ? Bridge.winjets.fileUrl(jetChoice.modelData.preview) : ""
                                    fillMode: Image.PreserveAspectFit
                                    asynchronous: true
                                }
                                Tile {
                                    anchors.centerIn: parent
                                    visible: !vignette.visible && shot.status !== Image.Ready
                                    icon: "widgets"
                                }
                                Vignette {
                                    id: vignette

                                    anchors.fill: parent
                                    anchors.margins: Appearance.px(9)
                                    kind: page.drawn.includes(jetChoice.modelData.id) ? jetChoice.modelData.id.split(".")[1] : ""
                                }
                                I {
                                    anchors.right: parent.right
                                    anchors.bottom: parent.bottom
                                    anchors.margins: Appearance.px(6)
                                    text: jetChoice.placed ? "check_circle" : "add_circle"
                                    color: Colours.palette.m3primary
                                }
                            }
                        }
                    }
                    Btn {
                        objectName: "winjetUninstall-" + jetCell.modelData.id
                        Layout.alignment: Qt.AlignHCenter
                        visible: page.all && jetCell.modelData.builtin !== true
                        icon: "delete"
                        Accessible.name: qsTr("Désinstaller")
                        onClicked: page.removing = jetCell.modelData
                    }
                }
            }
        }
        Field {
            objectName: "winjetUninstallAsk"
            visible: page.removing !== null
            title: qsTr("Désinstaller « %1 » ?").arg(qsTr(page.removing?.name ?? page.removing?.id ?? ""))
            hint: qsTr("Le paquet est supprimé de ton PC. Il faudra réimporter son ZIP pour le retrouver.")

            Btn {
                objectName: "winjetUninstallCancel"
                text: qsTr("Annuler")
                onClicked: page.removing = null
            }
            Btn {
                objectName: "winjetUninstallConfirm"
                primary: true
                text: qsTr("Désinstaller")
                onClicked: {
                    Bridge.winjets.uninstall(page.removing.id);
                    page.removing = null;
                }
            }
        }
        Field {
            visible: page.packages.length > 0
            hint: page.packages.length > 6 && !page.all
                ? qsTr("Aussi : %1").arg(page.packages.slice(6).map(p => qsTr(p.name ?? p.id)).join(", ")) : ""

            Btn {
                objectName: "allWinjets"
                text: page.all ? qsTr("Réduire") : qsTr("Tout voir")
                onClicked: page.all = !page.all
            }
        }
    }

    Columns {
        count: 2
        min: 270

        Card {
            SwitchRow {
                objectName: "desktopLogo"
                title: qsTr("Logo Winlestia")
                hint: qsTr("Au centre du bureau")
                value: page.s.desktopLogo ?? false
                onToggled: v => page.pref("desktopLogo", v)
            }
        }
        Card {
            SwitchRow {
                objectName: "desktopIndicator"
                title: qsTr("Repère du bureau")
                hint: qsTr("Petit signe quand aucune fenêtre n’est ouverte")
                value: page.s.desktopIndicator ?? true
                onToggled: v => page.pref("desktopIndicator", v)
            }
        }
    }

    Advanced {
        id: advanced

        summary: qsTr("Installer un Winjet depuis un fichier ZIP, réglages de chaque Winjet")
        open: Bridge.winjets.pendingSettings !== ""
        content: Component {
            WinjetAdvanced {}
        }
    }

    Connections {
        target: Bridge.winjets

        function onSettingsRequested(id: string): void {
            advanced.open = true;
        }
    }
}
