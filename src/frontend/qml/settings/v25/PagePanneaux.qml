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
    readonly property var bm: Bridge.bookmarks
    readonly property var networks: Bridge.social?.networks ?? []
    // La liste est toujours visible ; les liens profonds écrivent encore cette propriété.
    property bool accounts: false
    readonly property string netKeys: networks.map(n => n.id).join(",")
    readonly property int margin: s.topActivationMargin ?? 2

    // Même initiale que le rail des favoris quand le site n'a pas d'icône.
    function initial(item: var): string {
        const s = String(item.title || item.url || "?").replace(/^https?:\/\/(www\.)?/, "").trim();
        return s.length > 0 ? s[0].toUpperCase() : "?";
    }

    pageId: "panneaux"
    title: qsTr("Panneaux")
    subtitle: qsTr("Ce qui sort des bords de l’écran quand la souris les touche.")

    Columns {
        count: 3
        min: 110

        Repeater {
            model: [
                {side: "top", title: qsTr("En haut"), hint: qsTr("Tableau de bord"), key: ""},
                {side: "left", title: qsTr("À gauche"), hint: qsTr("Tes favoris"), key: "bookmarksRailVisible"},
                {side: "right", title: qsTr("À droite"), hint: qsTr("Tes réseaux"), key: "socialRailVisible"}
            ]

            Card {
                id: edge

                required property var modelData
                pad: 12

                Desk {
                    Layout.fillWidth: true
                    Layout.preferredHeight: Appearance.px(150)
                    app: false
                    dock: false
                    panel: edge.modelData.side === "top"
                    leftRail: edge.modelData.side === "left"
                    rightRail: edge.modelData.side === "right"
                    lit: edge.modelData.side
                }
                SwitchRow {
                    objectName: edge.modelData.key
                    visible: edge.modelData.key !== ""
                    title: edge.modelData.title
                    hint: edge.modelData.hint
                    value: page.s[edge.modelData.key] ?? true
                    onToggled: v => page.pref(edge.modelData.key, v)
                }
                Heading {
                    visible: edge.modelData.key === ""
                    title: edge.modelData.title
                    hint: qsTr("%1, toujours actif").arg(edge.modelData.hint)
                }
            }
        }
    }

    Columns {
        count: 2
        min: 300

        Card {
            Heading {
                title: qsTr("Tableau de bord")
            }
            SwitchRow {
                objectName: "hoverTabs"
                title: qsTr("S’ouvrir au passage de la souris")
                hint: qsTr("Sinon, il faut cliquer")
                value: page.s.hoverTabs ?? true
                onToggled: v => page.pref("hoverTabs", v)
            }
            SwitchRow {
                objectName: "autoCloseOnLeave"
                title: qsTr("Se refermer tout seul")
                hint: qsTr("Dès que la souris le quitte")
                value: page.s.autoCloseOnLeave ?? true
                onToggled: v => page.pref("autoCloseOnLeave", v)
            }
            EndSlider {
                objectName: "topActivationMargin"
                title: qsTr("Sensibilité du bord")
                valueText: page.margin <= 2 ? qsTr("Précise") : page.margin <= 7 ? qsTr("Normale") : qsTr("Large")
                low: qsTr("Précise")
                high: qsTr("Large")
                to: Math.max(16, page.margin)
                value: page.margin
                onMoved: v => page.pref("topActivationMargin", Math.round(v))
            }
            Btn {
                objectName: "calibrate"
                icon: "center_focus_strong"
                text: qsTr("Calibrer")
                onClicked: page.host?.openDetectionGuide()
            }
        }

        Card {
            objectName: "bookmarksCard"

            Heading {
                title: qsTr("Favoris")
                hint: qsTr("Ceux de ton navigateur. Un clic droit sur le panneau les retire.")
            }
            Buttons {
                Repeater {
                    model: Array.from(page.bm?.items ?? []).slice(0, 5)

                    Tile {
                        required property var modelData

                        icon: modelData.folder ? "folder" : "star"
                        image: modelData.folder ? "" : modelData.icon ?? ""
                        letter: modelData.folder ? "" : page.initial(modelData)
                        side: 46
                    }
                }
            }
            EndSlider {
                objectName: "bookmarksIconSize"
                title: qsTr("Taille des icônes")
                valueText: qsTr("%1 px").arg(Math.round(live))
                low: qsTr("Petites")
                high: qsTr("Grandes")
                from: 32
                to: 72
                stepSize: 2
                previewSurface: "bookmarks"
                value: page.s.bookmarksIconSize ?? 48
                onMoved: v => page.pref("bookmarksIconSize", Math.round(v))
            }
            Heading {
                title: qsTr("Ouvrir avec")
                hint: qsTr("Le navigateur de tes favoris")
            }
            Segments {
                objectName: "bookmarksBrowser"
                name: "bookmarksBrowser"
                model: [{value: "", label: qsTr("Par défaut")}].concat(Array.from(page.bm?.browsers ?? [])
                    .filter(b => b.installed ?? true).map(b => ({value: b.id, label: b.name})))
                current: page.bm?.browser ?? ""
                onChosen: v => Bridge.action("bookmarksBrowser", {
                    id: v
                })
            }
        }
    }

    Card {
        Field {
            objectName: "accounts"
            title: qsTr("Réseaux connectés")
            hint: qsTr("Reçois tes messages sans ouvrir les applications.")

            T {
                objectName: "socialSummary"
                readonly property int linked: page.networks.filter(n => n.connected).length

                Layout.fillWidth: false
                visible: page.networks.length > 0
                text: (linked > 1 ? qsTr("%1 connectés sur %2") : qsTr("%1 connecté sur %2")).arg(linked).arg(page.networks.length)
                secondary: true
            }
        }
        T {
            Layout.fillWidth: true
            visible: page.networks.length === 0
            text: qsTr("Chargement…")
            secondary: true
        }
        GridLayout {
            Layout.fillWidth: true
            columns: width >= Appearance.px(612) ? 2 : 1
            columnSpacing: Appearance.px(12)
            rowSpacing: Appearance.px(12)
            uniformCellWidths: true

            // Les tuiles ne sont recréées que si la liste des réseaux change : focus et confirmation restent en place.
            Repeater {
                model: page.netKeys === "" ? [] : page.netKeys.split(",")

                ReseauTile {
                    required property string modelData

                    net: page.networks.find(n => n.id === modelData) ?? ({})
                }
            }
        }
    }

    Advanced {
        summary: qsTr("Réseaux en arrière-plan, favoris supprimés")
        content: Component {
            Card {
                SwitchRow {
                    objectName: "socialBackground"
                    title: qsTr("Garder les réseaux actifs en arrière-plan")
                    value: page.s.socialBackground ?? true
                    onToggled: v => page.pref("socialBackground", v)
                }
                Field {
                    title: qsTr("Favoris retirés du panneau")
                    hint: qsTr("%1 masqué(s)").arg(page.bm?.hiddenCount ?? 0)

                    Btn {
                        objectName: "bookmarksUnhideAll"
                        text: qsTr("Tout réafficher")
                        enabled: (page.bm?.hiddenCount ?? 0) > 0
                        onClicked: Bridge.action("bookmarksUnhideAll", {})
                    }
                }
            }
        }
    }
}
