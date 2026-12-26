import QtQuick
import QtQuick.Effects
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."

Page {
    id: page

    readonly property var s: Bridge.settings
    readonly property var update: s.update ?? ({})
    readonly property string status: update.status ?? "idle"
    readonly property bool signedOk: update.signedReleases ?? false
    readonly property var sensors: s.sensors ?? ({})
    readonly property bool clipboard: s.clipboardHistory ?? true
    property bool confirmUpdate: false
    property bool consenting: false
    readonly property string releases: "https://github.com/lilidoxdev/winlestia/releases/latest"

    function updateText(): string {
        if (update.installing)
            return qsTr("Téléchargement de l'installateur…");
        if (status === "checking")
            return qsTr("Recherche en cours…");
        if (status === "upToDate")
            return qsTr("Winlestia est à jour");
        if (status === "available")
            return qsTr("Version %1 disponible").arg(update.version ?? "");
        if (status === "error") {
            const why = {
                unsigned: qsTr("Installateur non signé : il n’a pas été lancé."),
                signature: qsTr("Signature de l'installateur refusée : il n'a pas été lancé."),
                digest: qsTr("Fichier téléchargé différent de celui publié : il n'a pas été lancé."),
                download: qsTr("Téléchargement ou lancement de l'installateur impossible.")
            };
            return why[update.reason] ?? qsTr("Mise à jour impossible : vérifie la connexion");
        }
        return qsTr("Recherche les nouvelles versions");
    }

    function sensorsAction(): string {
        if (!(sensors.available ?? false))
            return "";
        const st = sensors.state ?? "absent";
        if (st === "absent" || st === "noDriver")
            return qsTr("Installer");
        if (sensors.outdated)
            return qsTr("Mettre à jour");
        return st === "stopped" ? qsTr("Réparer") : "";
    }

    function sensorsText(): string {
        if (sensors.result === "busy")
            return qsTr("Installation en cours…");
        if (sensors.result === "declined")
            return qsTr("Autorisation refusée.");
        if (sensors.result === "failed")
            return qsTr("L’installation a échoué.");
        if (!(sensors.available ?? false))
            return qsTr("Indisponible sur ce PC");
        return (sensors.state ?? "absent") === "absent" ? qsTr("Non installé") : sensorsAction() !== "" ? qsTr("Une action est nécessaire")
            : qsTr("Installé");
    }

    pageId: "systeme"
    resettable: false
    title: qsTr("Système")
    subtitle: qsTr("Démarrage, langue, fichiers et mises à jour.")

    Card {
        RowLayout {
            spacing: Appearance.px(14)

            Image {
                Layout.preferredWidth: Appearance.px(40)
                Layout.preferredHeight: Appearance.px(40)
                source: Bridge.localUrl(Bridge.assetRoot + "/winlestia-mark.png")
                fillMode: Image.PreserveAspectFit
                // Le logo est blanc : sur fond clair il prend la couleur du texte.
                layer.enabled: Colours.light
                layer.effect: MultiEffect {
                    colorization: 1
                    colorizationColor: Colours.palette.m3onSurface
                }
            }
            Heading {
                title: qsTr("Winlestia %1").arg(page.s.version ?? "")
                hint: page.updateText()
            }
        }
        Buttons {
            Btn {
                objectName: "discord"
                icon: "forum"
                text: "Discord"
                onClicked: Qt.openUrlExternally("https://discord.gg/5jXv7NRj3Q")
            }
            Btn {
                objectName: "tutorial"
                icon: "explore"
                text: qsTr("Visite guidée")
                onClicked: {
                    Bridge.closePanel();
                    Bridge.startTutorial();
                }
            }
            Btn {
                objectName: "updateCheck"
                primary: true
                icon: page.status !== "available" ? "refresh" : page.signedOk ? "download" : "open_in_new"
                text: page.status !== "available" ? qsTr("Vérifier") : page.signedOk ? qsTr("Installer") : qsTr("Ouvrir la page")
                enabled: page.status !== "checking" && !(page.update.installing ?? false)
                onClicked: {
                    if (page.status !== "available")
                        Bridge.action("checkUpdate", {});
                    else if (page.signedOk)
                        page.confirmUpdate = true;
                    else
                        Bridge.action("installUpdate", {});
                }
            }
            Btn {
                objectName: "releasePage"
                visible: page.status === "error" && (page.update.reason ?? "") !== ""
                icon: "open_in_new"
                text: qsTr("Ouvrir la page")
                onClicked: Qt.openUrlExternally(page.releases)
            }
        }
        Field {
            visible: page.confirmUpdate && page.status === "available" && !(page.update.installing ?? false)
            title: qsTr("Installer la mise à jour ?")
            hint: qsTr("Winlestia la télécharge depuis GitHub puis la lance. Windows demandera une autorisation.")

            Btn {
                objectName: "updateCancel"
                text: qsTr("Annuler")
                onClicked: page.confirmUpdate = false
            }
            Btn {
                objectName: "updateConfirm"
                primary: true
                text: qsTr("Installer")
                onClicked: {
                    page.confirmUpdate = false;
                    Bridge.action("installUpdate", {});
                }
            }
        }
    }

    Columns {
        count: 2
        min: 300

        Card {
            Layout.fillHeight: true

            Heading {
                title: qsTr("Général")
            }
            Heading {
                title: qsTr("Langue")
            }
            Segments {
                objectName: "language"
                name: "language"
                model: [{value: "auto", label: qsTr("Automatique")}, {value: "fr", label: "Français"}, {value: "en", label: "English"},
                    {value: "es", label: "Español"}, {value: "ru", label: "Русский"}]
                current: Bridge.languageMode
                onChosen: v => Bridge.setLanguage(v)
            }
            Line {}
            SwitchRow {
                objectName: "autostart"
                title: qsTr("Lancer avec Windows")
                hint: qsTr("Prêt dès l’ouverture de session")
                value: page.s.autostart ?? false
                onToggled: v => page.pref("autostart", v)
            }
            Line {}
            Field {
                title: qsTr("Ville pour la météo")
                hint: qsTr("Trouvée automatiquement, ou à ton choix")

                Btn {
                    objectName: "weatherCity"
                    icon: "edit"
                    text: qsTr("Modifier")
                    onClicked: Bridge.chooseCity()
                }
            }
        }

        Card {
            Layout.fillHeight: true

            Heading {
                title: qsTr("Barre des tâches de Windows")
            }
            Columns {
                count: 2
                min: 130
                gap: 10

                Repeater {
                    model: [
                        {hide: true, label: qsTr("Cachée"), hint: qsTr("Le dock la remplace")},
                        {hide: false, label: qsTr("Visible"), hint: qsTr("En plus du dock")}
                    ]

                    Choice {
                        id: bar

                        required property var modelData

                        objectName: modelData.hide ? "taskbar-hidden" : "taskbar-visible"
                        title: modelData.label
                        hint: modelData.hint
                        previewHeight: 90
                        selected: (page.s.replaceTaskbar ?? true) === modelData.hide
                        onPicked: page.pref("replaceTaskbar", modelData.hide)
                        preview: Component {
                            Desk {
                                app: false
                                icons: 4
                                dockZoom: 1.4

                                Rectangle {
                                    visible: !bar.modelData.hide
                                    anchors.bottom: parent.bottom
                                    width: parent.width
                                    height: Appearance.px(14)
                                    color: Colours.surfaceBase
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    Columns {
        count: 2
        min: 300

        Card {
            Layout.fillHeight: true

            Heading {
                title: qsTr("Fichiers")
            }
            SwitchRow {
                objectName: "filesDefaultHandler"
                title: qsTr("Ouvrir mes dossiers avec Winlestia")
                hint: qsTr("À la place de l’Explorateur")
                value: page.s.filesDefaultHandler ?? true
                onToggled: v => page.pref("filesDefaultHandler", v)
            }
            Line {}
            SwitchRow {
                objectName: "filesPreload"
                title: qsTr("Ouverture rapide")
                hint: qsTr("Garde Fichiers prêt en mémoire")
                value: page.s.filesPreload ?? true
                onToggled: v => page.pref("filesPreload", v)
            }
            Line {}
            SwitchRow {
                objectName: "explorerTheme"
                title: qsTr("Colorer l’Explorateur Windows")
                hint: qsTr("Aux couleurs de ton thème")
                value: page.s.explorerTheme ?? false
                onToggled: v => page.pref("explorerTheme", v)
            }
            T {
                visible: page.s.explorerTheme ?? false
                text: page.s.explorerStatus ?? qsTr("Prêt à personnaliser")
                size: 12.5
                secondary: true
            }
            Buttons {
                visible: page.s.explorerTheme ?? false

                Repeater {
                    model: [
                        {action: "explorerFolder", icon: "create_new_folder", label: qsTr("Ajouter un dossier")},
                        {action: "explorerOpen", icon: "open_in_new", label: qsTr("Ouvrir l’Explorateur")},
                        {action: "explorerRestore", icon: "settings_backup_restore", label: qsTr("Restaurer")}
                    ]

                    Btn {
                        required property var modelData

                        objectName: modelData.action
                        icon: modelData.icon
                        text: modelData.label
                        onClicked: Bridge.action(modelData.action, {})
                    }
                }
            }
        }

        Card {
            Layout.fillHeight: true

            Heading {
                title: qsTr("Presse-papiers")
            }
            SwitchRow {
                objectName: "clipboardHistory"
                title: qsTr("Garder ce que je copie")
                hint: qsTr("Pour le recoller plus tard")
                value: page.clipboard
                onToggled: v => page.pref("clipboardHistory", v)
            }
            Line {}
            SwitchRow {
                objectName: "clipboardImages"
                title: qsTr("Garder aussi les images")
                value: page.s.clipboardImages ?? true
                usable: page.clipboard
                onToggled: v => page.pref("clipboardImages", v)
            }
            Line {}
            EndSlider {
                objectName: "clipboardLimit"
                enabled: page.clipboard
                title: qsTr("Nombre d’éléments")
                valueText: String(Math.round(live))
                low: "8"
                high: "80"
                from: 8
                to: 80
                commitOnRelease: true
                value: page.s.clipboardLimit ?? 30
                onMoved: v => page.pref("clipboardLimit", Math.round(v))
            }
        }
    }

    Advanced {
        summary: qsTr("Température du processeur, liste des applications")
        content: Component {
            Card {
                Field {
                    objectName: "sensorsStatus"
                    title: qsTr("Capteur de température")
                    hint: page.sensorsText()

                    Btn {
                        objectName: "sensorsInstall"
                        visible: page.sensorsAction() !== ""
                        enabled: page.sensors.result !== "busy"
                        icon: "download"
                        text: page.sensorsAction()
                        onClicked: page.consenting = true
                    }
                    Btn {
                        objectName: "sensorsRemove"
                        visible: (page.sensors.available ?? false) && (page.sensors.state ?? "absent") !== "absent"
                        enabled: page.sensors.result !== "busy"
                        icon: "delete"
                        text: qsTr("Retirer")
                        onClicked: {
                            page.consenting = false;
                            Bridge.action("sensorsRemove", {});
                        }
                    }
                }
                T {
                    visible: page.consenting && page.sensors.result !== "busy"
                    text: qsTr(
                        "Winlestia va installer un petit service qui s'exécute avec les droits administrateur, ainsi que le pilote PawnIO "
                        + "(pilote noyau tiers, téléchargé depuis sa page officielle) s'il est absent. Windows "
                        + "te demandera une autorisation. "
                        + "Ce pilote peut être refusé par certains anti-triche de jeux. Tu peux retirer le service "
                        + "à tout moment ; le pilote "
                        + "PawnIO se désinstalle depuis les applications Windows.")
                    size: 13
                    secondary: true
                }
                Buttons {
                    visible: page.consenting && page.sensors.result !== "busy"

                    Btn {
                        objectName: "sensorsCancel"
                        text: qsTr("Annuler")
                        onClicked: page.consenting = false
                    }
                    Btn {
                        objectName: "sensorsConfirm"
                        primary: true
                        text: qsTr("Installer")
                        onClicked: {
                            page.consenting = false;
                            Bridge.action("sensorsInstall", {
                                driver: true
                            });
                        }
                    }
                }
                Line {}
                Field {
                    title: qsTr("Liste des applications")
                    hint: qsTr("Si une application récente n’apparaît pas")

                    Btn {
                        objectName: "refreshCatalogue"
                        icon: "refresh"
                        text: qsTr("Actualiser")
                        onClicked: Bridge.action("refreshCatalogue", {})
                    }
                }
            }
        }
    }
}
