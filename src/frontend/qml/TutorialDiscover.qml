// Dernière page de la visite : les vraies fonctions en tuiles, une fiche par fonction, puis Terminer.
// N'ouvre ni ne ferme la visite ; aucune animation en boucle ni minuteur.
import QtQuick
import qs.components
import qs.config
import qs.services
import "tutorial"

Item {
    id: root

    property bool compact: height < 640
    // La scène est plein écran : tout grandit avec elle, à partir de 1280 x 720.
    readonly property real k: Math.max(0.85, Math.min(1.8, width / 1280, height / 720))
    // Fiche ouverte ; -1 : la grille.
    property int current: -1
    property int shown: 0

    signal finished
    signal replay
    signal launched
    signal settingsRequested(string section)

    readonly property var settings: Bridge.settings
    readonly property var pals: typeof Compagnons === "undefined" ? null : Compagnons
    readonly property var features: {
        const s = settings;
        const activate = qsTr("Activer dans les réglages");

        const dictation = s.dictationEnabled ?? false;
        const dictationKey = qsTr(Bridge.vkName(s.dictationKey ?? 0xA5));
        const music = s.music?.enabled ?? true;
        const link = Bridge.link?.enabled ?? false;
        const device = Array.from(Bridge.link?.devices ?? []).find(d => d.reachable);
        const canSend = link && device !== undefined && (Bridge.link?.canSend ?? false);
        const friends = (pals?.enabled ?? false) && Array.from(pals?.activeKeys ?? []).length > 0;
        const lock = s.lock?.enabled ?? false;

        return [{
                id: "dictee",
                name: qsTr("Dictée"),
                words: qsTr("Parle, ça s’écrit"),
                purpose: qsTr("Écrire avec ta voix dans l’application active. La voix est traitée sur ton PC."),
                steps: [
                    {icon: "ads_click", text: qsTr("Clique là où tu veux écrire.")},
                    {icon: "mic", keys: dictationKey, text: qsTr("Maintiens la touche et parle.")},
                    {icon: "keyboard", text: qsTr("Relâche : le texte s’écrit.")}
                ],
                note: dictation ? "" : qsTr("La dictée est désactivée pour l’instant."),
                off: !dictation,
                tryIt: null,
                section: "dictationEnabled",
                sectionLabel: dictation ? qsTr("Régler") : activate
            }, {
                id: "musique",
                name: qsTr("Reconnaître une musique"),
                words: qsTr("Le titre qui joue"),
                purpose: qsTr("Trouver le titre de ce que ton PC joue. Il écoute seulement quand tu le demandes."),
                steps: [
                    {icon: "music_note", keys: combo("music", "Ctrl+Alt+M"), text: qsTr("Ces touches lancent l’écoute.")},
                    {icon: "graphic_eq", text: qsTr("Ou ce bouton sur la carte Média.")}
                ],
                note: music ? "" : qsTr("La reconnaissance est désactivée pour l’instant."),
                off: !music,
                tryIt: music ? () => {
                    Bridge.navigate("music");
                    // Une seconde demande annulerait l'écoute en cours.
                    if (!["listening", "recognizing"].includes(Bridge.music?.state))
                        Bridge.action("musicRecognize", {});
                } : null,
                section: "musicEnabled",
                sectionLabel: music ? qsTr("Régler") : activate
            }, {
                id: "capture",
                name: qsTr("Capture"),
                words: qsTr("Sélectionne, annote, copie"),
                purpose: qsTr("Prendre une partie de l’écran, l’annoter, puis la copier ou l’enregistrer."),
                steps: [
                    {icon: "screenshot_region", keys: combo("capture", "Ctrl+F3"), text: qsTr("L’écran se fige.")},
                    {icon: "crop", text: qsTr("Glisse pour choisir la zone.")},
                    {icon: "content_copy", keys: "Ctrl+C", text: qsTr("Annote si tu veux, puis copie.")}
                ],
                note: "",
                tryIt: () => Bridge.action("capture", {}),
                section: "sc:capture",
                sectionLabel: qsTr("Régler")
            }, {
                id: "telephone",
                name: qsTr("Téléphone"),
                words: qsTr("Des fichiers sans câble"),
                purpose: qsTr("Échanger des fichiers entre ton téléphone et ton PC, par le Wi-Fi."),
                steps: [
                    {icon: "smartphone", text: qsTr("Installe LocalSend sur le téléphone.")},
                    {icon: "wifi", text: qsTr("Connecte-le au même Wi-Fi.")},
                    {icon: "upload_file", text: qsTr("Envoie : les fichiers reçus arrivent sur ton PC.")}
                ],
                note: !link ? qsTr("Winlestia Link est coupé pour l’instant.")
                    : canSend ? "" : qsTr("Aucun téléphone connecté pour l’instant."),
                off: !link,
                tryIt: canSend ? () => Bridge.linkTools.pickAndSend(device.id) : null,
                section: "telephone",
                sectionLabel: !link ? activate : device === undefined ? qsTr("Ajouter un téléphone") : qsTr("Régler")
            }, {
                id: "ia",
                name: qsTr("Assistants IA"),
                words: qsTr("Tes compagnons sur le dock"),
                purpose: qsTr("Voir d’un coup d’œil ce que font tes applications IA."),
                steps: [
                    {icon: "dock_to_bottom", text: qsTr("Ouvre le dock : leurs têtes dépassent du bord.")},
                    {icon: "ads_click", text: qsTr("Un clic fait sortir le personnage.")},
                    {icon: "open_in_new", text: qsTr("Un second clic ouvre son application.")}
                ],
                note: friends ? "" : qsTr("Aucun compagnon actif pour l’instant."),
                off: !friends,
                tryIt: friends ? () => Bridge.revealDock() : null,
                section: "ia",
                sectionLabel: friends ? qsTr("Régler") : activate
            }, {
                id: "verrouillage",
                name: qsTr("Verrouillage"),
                words: qsTr("Un écran à tes couleurs"),
                purpose: qsTr("Protéger ta session quand tu t’absentes."),
                steps: [
                    {icon: "lock", keys: combo("lock", "Ctrl+Alt+L"), text: qsTr("Ces touches verrouillent ton PC.")},
                    {icon: "key", text: qsTr("Tape ton mot de passe pour revenir.")}
                ],
                note: lock ? "" : qsTr("Le verrouillage Winlestia est désactivé pour l’instant."),
                off: !lock,
                tryIt: null,
                section: "verrouillage",
                sectionLabel: lock ? qsTr("Régler") : activate
            }, {
                id: "fichiers",
                name: qsTr("Fichiers"),
                words: qsTr("L’explorateur de Winlestia"),
                purpose: qsTr("Parcourir et ranger tes fichiers, avec des onglets et tes couleurs."),
                steps: [
                    {icon: "folder", text: qsTr("Clique sur le dossier du dock.")},
                    {icon: "tab", text: qsTr("Ouvre chaque dossier dans son onglet.")}
                ],
                note: "",
                tryIt: () => Bridge.action("openFiles", {}),
                section: "filesDefaultHandler",
                sectionLabel: qsTr("Régler")
            }, {
                id: "bureau",
                name: qsTr("Bureau et Winjets"),
                words: qsTr("De petits objets utiles"),
                purpose: qsTr("Poser l’heure, la météo ou ta musique sur ton fond d’écran."),
                steps: [
                    {icon: "add", text: qsTr("Ajoute un Winjet depuis les réglages.")},
                    {icon: "edit", text: qsTr("Déplace-le et redimensionne-le sur le bureau.")}
                ],
                note: "",
                tryIt: () => Bridge.winjets.setEditMode(true),
                section: "bureau",
                sectionLabel: qsTr("Régler")
            }];
    }

    function px(v: real): int {
        return Math.round(v * k);
    }

    // Le raccourci tel qu'il est réglé ; vide s'il a été retiré.
    function combo(id: string, fallback: string): string {
        const found = Array.from(settings.shortcuts ?? []).find(s => s.id === id);
        return found ? found.combo ?? "" : fallback;
    }

    function open(index: int): void {
        shown = (index + features.length) % features.length;
        current = shown;
        sheet.forceActiveFocus();
        sheet.play();
    }

    function back(): void {
        if (current < 0)
            return;
        current = -1;
        tiles.itemAt(shown)?.forceActiveFocus();
    }

    Keys.onPressed: event => {
        if (current >= 0) {
            if (event.key === Qt.Key_Escape)
                back();
            else if (event.key === Qt.Key_Left)
                open(current - 1);
            else if (event.key === Qt.Key_Right)
                open(current + 1);
            else
                return;
        } else {
            const focused = [...Array(features.length).keys()].find(i => tiles.itemAt(i)?.activeFocus);
            const move = ({[Qt.Key_Left]: -1, [Qt.Key_Right]: 1, [Qt.Key_Up]: -grid.columns, [Qt.Key_Down]: grid.columns})[event.key];
            if (focused === undefined || move === undefined)
                return;
            tiles.itemAt(focused + move)?.forceActiveFocus();
        }
        event.accepted = true;
    }

    Item {
        id: page

        anchors.centerIn: parent
        width: Math.round(Math.min(root.width * 0.88, 1900))
        height: Math.round(root.height * 0.8)

        Item {
            id: middle

            anchors.left: parent.left
            anchors.right: parent.right
            anchors.top: parent.top
            anchors.bottom: footer.top
            anchors.bottomMargin: root.px(20)

            Item {
                id: home

                anchors.fill: parent
                enabled: root.current < 0
                opacity: root.current < 0 ? 1 : 0

                Behavior on opacity {
                    enabled: !Appearance.reducedMotion
                    Anim {}
                }

                Column {
                    id: heading

                    width: parent.width

                    DiscoverText {
                        width: parent.width
                        horizontalAlignment: Text.AlignHCenter
                        text: qsTr("C’est à toi")
                        size: root.px(54)
                        weight: Font.ExtraBold
                        font.letterSpacing: -size * 0.025
                    }
                    DiscoverText {
                        width: parent.width
                        horizontalAlignment: Text.AlignHCenter
                        text: qsTr("Choisis une fonction pour la découvrir.")
                        size: Math.max(13, root.px(18))
                    }
                }

                Grid {
                    id: grid

                    readonly property int rows: Math.ceil(root.features.length / columns)
                    readonly property real cellWidth: Math.floor((width - (columns - 1) * spacing) / columns)
                    readonly property real cellHeight: Math.floor((height - (rows - 1) * spacing) / rows)

                    anchors.left: parent.left
                    anchors.right: parent.right
                    anchors.top: heading.bottom
                    anchors.topMargin: root.px(22)
                    anchors.bottom: parent.bottom
                    columns: width >= 800 ? 4 : 2
                    spacing: root.px(16)

                    Repeater {
                        id: tiles

                        // Modèle fixe : un changement de réglage ne recrée pas les tuiles.
                        model: root.features.length

                        DiscoverTile {
                            required property int index

                            objectName: "discoverTile-" + feature.id
                            feature: root.features[index]
                            k: root.k
                            width: grid.cellWidth
                            height: grid.cellHeight
                            onOpened: root.open(index)
                        }
                    }
                }
            }

            DiscoverSheet {
                id: sheet

                objectName: "discoverSheet"
                width: parent.width
                height: parent.height
                k: root.k
                ratio: root.width > 0 ? root.height / root.width : 0.5625
                feature: root.features[root.shown]
                visible: root.current >= 0 || opacity > 0
                enabled: root.current >= 0
                opacity: root.current >= 0 ? 1 : 0
                scale: root.current >= 0 ? 1 : 0.94
                onBack: root.back()
                onStep: by => root.open(root.current + by)
                onTried: root.launched()
                onAdjust: section => root.settingsRequested(section)

                Behavior on opacity {
                    enabled: !Appearance.reducedMotion
                    Anim {}
                }
                Behavior on scale {
                    enabled: !Appearance.reducedMotion
                    Anim {}
                }
            }
        }

        Row {
            id: footer

            anchors.horizontalCenter: parent.horizontalCenter
            anchors.bottom: parent.bottom
            spacing: root.px(12)

            DiscoverButton {
                objectName: "discoverFinish"
                k: root.k
                primary: true
                icon: "check"
                text: qsTr("Terminer")
                onClicked: root.finished()
            }
            DiscoverButton {
                objectName: "discoverDiscord"
                k: root.k
                discord: true
                text: qsTr("Rejoindre le Discord")
                onClicked: Qt.openUrlExternally("https://discord.gg/5jXv7NRj3Q")
            }
            DiscoverButton {
                objectName: "discoverPersonalize"
                k: root.k
                icon: "palette"
                text: qsTr("Personnaliser")
                onClicked: root.settingsRequested("apparence")
            }
            DiscoverButton {
                objectName: "discoverShortcuts"
                k: root.k
                icon: "keyboard"
                text: qsTr("Raccourcis")
                onClicked: root.settingsRequested("raccourcis")
            }
            DiscoverButton {
                objectName: "discoverReplay"
                k: root.k
                icon: "replay"
                text: qsTr("Revoir")
                onClicked: root.replay()
            }
        }
    }
}
