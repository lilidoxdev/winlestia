import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.services
import qs.config
import ".."
import "."

// Language, start-up, services, restoration, about.
ColumnLayout {
    id: page

    property var host
    readonly property string version: Bridge.settings.version ?? ""
    readonly property string dataFolder: Bridge.settings.dataFolder ?? ""

    readonly property var sensors: Bridge.settings.sensors ?? {}
    readonly property bool sensorsAvailable: sensors.available ?? false
    readonly property string sensorsState: sensors.state ?? "absent"
    readonly property string sensorsResult: sensors.result ?? ""
    readonly property bool sensorsOutdated: sensors.outdated ?? false
    readonly property var update: Bridge.settings.update ?? {}
    readonly property string updateStatus: update.status ?? "idle"
    readonly property string updateVersion: update.version ?? ""
    readonly property bool updateInstalling: update.installing ?? false
    readonly property bool updateSigned: update.signedReleases ?? false
    property bool updateConfirming: false
    readonly property string updateHint: {
        if (updateInstalling)
            return qsTr("Téléchargement de l'installateur…");
        switch (updateStatus) {
        case "checking":
            return qsTr("Recherche en cours…");
        case "upToDate":
            return qsTr("Winlestia est à jour");
        case "available":
            return updateSigned ? qsTr("Version %1 disponible").arg(updateVersion)
                : qsTr("Version %1 disponible : téléchargez l'installateur sur la page officielle").arg(updateVersion);
        case "error":
            switch (update.reason ?? "") {
            case "unsigned":
                return qsTr(
                    "Installateur non signé : Winlestia ne l'a pas lancé. La page de la version permet de le télécharger vous-même.");
            case "signature":
                return qsTr("Signature de l'installateur refusée : il n'a pas été lancé.");
            case "digest":
                return qsTr("Fichier téléchargé différent de celui publié : il n'a pas été lancé.");
            case "download":
                return qsTr("Téléchargement ou lancement de l'installateur impossible.");
            }
            return qsTr("Mise à jour impossible : vérifiez la connexion");
        }
        return SettingsIndex.desc("update");
    }
    readonly property int sensorsCode: sensors.code ?? 0
    readonly property bool sensorsBusy: sensorsResult === "busy"
    property bool sensorsConsenting: false

    readonly property string sensorsActionLabel: {
        if (!sensorsAvailable)
            return "";
        if (sensorsState === "absent" || sensorsState === "noDriver")
            return qsTr("Installer");
        if (sensorsOutdated)
            return qsTr("Mettre à jour");
        if (sensorsState === "stopped")
            return qsTr("Réparer");
        return "";
    }
    readonly property string sensorsHint: {
        switch (sensorsResult) {
        case "busy":
            return qsTr("Installation en cours…");
        case "declined":
            return qsTr("Autorisation refusée") + " (" + sensorsCode + ")";
        case "failed":
            return qsTr("Échec de l'installation") + " (" + sensorsCode + ")";
        case "reboot":
            return qsTr("Redémarrage de Windows requis pour terminer");
        }
        if (!sensorsAvailable)
            return qsTr("Capteur indisponible : l'assistant n'est pas livré avec cette installation");
        switch (sensorsState) {
        case "noDriver":
            return qsTr("Pilote PawnIO manquant");
        case "stopped":
            return qsTr("Installé, en attente de démarrage");
        case "active":
            return qsTr("Actif");
        }
        return qsTr("Non installé : Windows ne donne pas la température sans droits administrateur");
    }
    readonly property color sensorsHintColor: {
        if (sensorsResult === "failed" || sensorsResult === "declined")
            return Colours.palette.m3error;
        if (sensorsResult === "ok" || (sensorsResult === "" && sensorsState === "active"))
            return Colours.palette.m3primary;
        return Colours.palette.m3outlineText;
    }

    spacing: Appearance.spacing.larger

    SettingsSection {
        sectionId: "language"
        label: qsTr("Langue")

        SettingsRow {
            rowId: "language"
            preview: Component {
                PagePreview {
                    kind: "language"
                    value: Bridge.languageMode
                }
            }
            below: true

            SettingsOptionList {
                Layout.fillWidth: true
                namePrefix: "language-"
                model: [
                    {
                        label: qsTr("Langue de Windows"),
                        value: "auto",
                        flag: "windows"
                    },
                    {
                        label: "Français",
                        value: "fr",
                        flag: "fr"
                    },
                    {
                        label: "English",
                        value: "en",
                        flag: "en"
                    },
                    {
                        label: "Español",
                        value: "es",
                        flag: "es"
                    },
                    {
                        label: "Русский",
                        value: "ru",
                        flag: "ru"
                    }
                ].map(o => ({
                            label: o.label,
                            value: o.value,
                            flag: Bridge.localUrl(Bridge.assetRoot + "/flags/" + o.flag + ".svg")
                        }))
                current: Bridge.languageMode
                onChosen: v => Bridge.setLanguage(v)
            }
        }
    }

    SettingsSection {
        sectionId: "startup"
        label: qsTr("Démarrage")

        SettingsRow {
            rowId: "autostart"
            preview: Component {
                PagePreview {
                    kind: "autostart"
                    value: autostart.checked
                }
            }
            target: autostart

            SettingsSwitch {
                id: autostart

                value: Bridge.settings.autostart ?? false
                onToggled: Bridge.action("preference", {
                    key: "autostart",
                    enabled: checked
                })
            }
        }
    }

    SettingsSection {
        sectionId: "services"
        label: qsTr("Services")

        SettingsRow {
            rowId: "weatherCity"
            preview: Component {
                PagePreview {
                    kind: "weatherCity"
                }
            }

            IconTextButton {
                text: qsTr("Choisir")
                icon: "location_on"
                type: IconTextButton.Tonal
                onClicked: Bridge.chooseCity()
            }
        }

        SettingsRow {
            rowId: "refreshCatalogue"
            preview: Component {
                PagePreview {
                    kind: "refreshCatalogue"
                }
            }

            IconTextButton {
                text: qsTr("Actualiser")
                icon: "refresh"
                type: IconTextButton.Tonal
                onClicked: Bridge.action("refreshCatalogue", {})
            }
        }
    }

    SettingsSection {
        sectionId: "sensors"
        label: qsTr("Capteur de température")

        SettingsRow {
            rowId: "sensorsStatus"
            preview: Component {
                PagePreview {
                    kind: "sensors"
                    value: page.sensorsState
                }
            }

            hint: page.sensorsHint
            hintColor: page.sensorsHintColor

            RowLayout {
                spacing: Appearance.spacing.small

                IconTextButton {
                    objectName: "sensorsInstallButton"
                    visible: page.sensorsActionLabel !== ""
                    enabled: !page.sensorsBusy
                    text: page.sensorsActionLabel
                    icon: "download"
                    onClicked: page.sensorsConsenting = true
                }

                IconTextButton {
                    objectName: "sensorsRemoveButton"
                    visible: page.sensorsAvailable && page.sensorsState !== "absent"
                    enabled: !page.sensorsBusy
                    text: qsTr("Retirer")
                    icon: "delete"
                    type: IconTextButton.Tonal
                    onClicked: {
                        page.sensorsConsenting = false;
                        Bridge.action("sensorsRemove", {});
                    }
                }
            }
        }

        SettingsRow {
            rowId: "sensorsConsent"
            preview: Component {
                PagePreview {
                    kind: "sensorsConsent"
                }
            }
            title: qsTr("Autorisation requise")
            hint: qsTr(
                "Winlestia va installer un petit service qui s'exécute avec les droits administrateur, ainsi que le pilote PawnIO "
                + "(pilote noyau tiers, téléchargé depuis sa page officielle) s'il est absent. Windows vous demandera une autorisation. "
                + "Ce pilote peut être refusé par certains anti-triche de jeux. Vous pouvez retirer le service à tout moment ; le pilote "
                + "PawnIO se désinstalle depuis les applications Windows.")
            below: true
            shown: page.sensorsConsenting && !page.sensorsBusy

            RowLayout {
                Layout.fillWidth: true
                spacing: Appearance.spacing.small

                Item {
                    Layout.fillWidth: true
                }

                IconTextButton {
                    objectName: "sensorsCancelButton"
                    text: qsTr("Annuler")
                    icon: "close"
                    type: IconTextButton.Tonal
                    onClicked: page.sensorsConsenting = false
                }

                IconTextButton {
                    objectName: "sensorsConfirmButton"
                    text: qsTr("Installer")
                    icon: "check"
                    onClicked: {
                        page.sensorsConsenting = false;
                        Bridge.action("sensorsInstall", {
                            driver: true
                        });
                    }
                }
            }
        }
    }

    SettingsSection {
        sectionId: "restoration"
        label: qsTr("Restauration")

        SettingsRow {
            rowId: "restore"
            preview: Component {
                PagePreview {
                    kind: "restoreTaskbar"
                }
            }

            target: hideTaskbar

            SettingsSwitch {
                id: hideTaskbar

                objectName: "hideTaskbarToggle"
                value: Bridge.settings.replaceTaskbar ?? true
                onToggled: {
                    Bridge.action("preference", {
                        key: "replaceTaskbar",
                        enabled: checked
                    });
                    // L'interrupteur ne montre que l'état enregistré : si le secours de la barre n'a pas démarré, il revient à faux.
                    checked = Qt.binding(() => value);
                }
            }
        }
    }

    SettingsSection {
        sectionId: "about"
        label: qsTr("À propos")

        SettingsRow {
            rowId: "about"
            preview: Component {
                PagePreview {
                    kind: "about"
                }
            }
            hint: page.dataFolder !== "" ? page.dataFolder : SettingsIndex.desc("about")

            StyledText {
                visible: page.version !== ""
                text: page.version
                font.pointSize: Appearance.font.size.small
                font.weight: Font.Medium
                color: Colours.palette.m3primary
            }
        }

        SettingsRow {
            rowId: "update"
            preview: Component {
                PagePreview {
                    kind: "about"
                }
            }
            hint: page.updateHint
            hintColor: page.updateStatus === "error" ? Colours.palette.m3error : page.updateStatus === "available"
                ? Colours.palette.m3primary : Colours.palette.m3outlineText

            IconTextButton {
                objectName: "updateCheckButton"
                enabled: page.updateStatus !== "checking" && !page.updateInstalling
                text: page.updateStatus !== "available" ? qsTr("Rechercher des mises à jour") : page.updateSigned
                    ? qsTr("Version %1 disponible — Télécharger et installer").arg(page.updateVersion)
                    : qsTr("Version %1 disponible — Ouvrir la page officielle").arg(page.updateVersion)
                icon: page.updateStatus !== "available" ? "refresh" : page.updateSigned ? "download" : "open_in_new"
                type: IconTextButton.Tonal
                onClicked: {
                    if (page.updateStatus !== "available")
                        Bridge.action("checkUpdate", {});
                    else if (page.updateSigned)
                        page.updateConfirming = true;
                    else
                        Bridge.action("installUpdate", {});
                }
            }

            // Installation refusée ou échouée (reason renseigné) : la page des versions reste le chemin manuel.
            IconTextButton {
                objectName: "updateReleaseButton"
                visible: page.updateStatus === "error" && (page.update.reason ?? "") !== ""
                text: qsTr("Ouvrir la page")
                icon: "open_in_new"
                type: IconTextButton.Tonal
                onClicked: Qt.openUrlExternally("https://github.com/lilidoxdev/winlestia/releases/latest")
            }
        }

        SettingsRow {
            rowId: "updateConfirm"
            preview: Component {
                PagePreview {
                    kind: "about"
                }
            }
            title: qsTr("Installer la mise à jour ?")
            hint: qsTr(
                "Winlestia va télécharger l'installateur de la version %1 depuis GitHub, puis le lancer. Windows vous demandera une "
                + "autorisation.").arg(page.updateVersion)
            below: true
            shown: page.updateConfirming && page.updateStatus === "available" && !page.updateInstalling

            RowLayout {
                Layout.fillWidth: true
                spacing: Appearance.spacing.small

                Item {
                    Layout.fillWidth: true
                }

                IconTextButton {
                    objectName: "updateCancelButton"
                    text: qsTr("Annuler")
                    icon: "close"
                    type: IconTextButton.Tonal
                    onClicked: page.updateConfirming = false
                }

                IconTextButton {
                    objectName: "updateConfirmButton"
                    text: qsTr("Installer")
                    icon: "check"
                    onClicked: {
                        page.updateConfirming = false;
                        Bridge.action("installUpdate", {});
                    }
                }
            }
        }

        SettingsRow {
            rowId: "tutorial"
            preview: Component {
                PagePreview {
                    kind: "tutorial"
                }
            }

            IconTextButton {
                objectName: "tutorialReplayButton"
                text: qsTr("Revoir")
                icon: "tour"
                type: IconTextButton.Tonal
                onClicked: {
                    Bridge.closePanel();
                    Bridge.startTutorial();
                }
            }
        }

        SettingsRow {
            rowId: "discord"
            preview: Component {
                PagePreview {
                    kind: "discord"
                }
            }

            DiscordLogo {
                size: 22
                color: Colours.palette.m3primary
            }

            IconTextButton {
                objectName: "discordJoinButton"
                text: qsTr("Rejoindre")
                icon: "open_in_new"
                type: IconTextButton.Tonal
                onClicked: Qt.openUrlExternally("https://discord.gg/5jXv7NRj3Q")
            }
        }
    }
}
