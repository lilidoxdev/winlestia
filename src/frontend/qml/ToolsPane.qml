import QtQuick
import QtQuick.Layouts
import QtQuick.Controls as C
import qs.components
import qs.components.controls
import qs.components.containers
import qs.services
import qs.config

Item {
    id: root
    implicitHeight: Math.min(Appearance.px(680), Bridge.screenHeight - Appearance.px(90))
    property string filter: "Tout"
    readonly property var cards: [
        {
            category: "Écran",
            icon: "screenshot_monitor",
            name: "Capturer et annoter",
            description: "Sélection, annotation et export",
            target: "capture",
            nav: true
        },
        {
            category: "Écran",
            icon: "document_scanner",
            name: "Texte d’une image",
            description: "Reconnaissance de texte Windows",
            target: "ocr"
        },
        {
            category: "Écran",
            icon: "colorize",
            name: "Pipette",
            description: "Copier une couleur de l’écran",
            target: "pipette"
        },
        {
            category: "Écran",
            icon: "straighten",
            name: "Règle pixel",
            description: "Mesurer une distance à l’écran",
            target: "ruler"
        },
        {
            category: "Audio",
            icon: "speaker",
            name: "Sortie audio",
            description: "Casque, enceintes et périphériques",
            target: "audio",
            nav: true
        },
        {
            category: "Audio",
            icon: "mic",
            name: "Microphones",
            description: "Entrée, niveau et bouton muet",
            target: "microphone",
            nav: true
        },
        {
            category: "Audio",
            icon: "instant_mix",
            name: "Mixeur d’applications",
            description: "Un volume pour chaque application",
            target: "mixer",
            nav: true
        },
        {
            category: "Confort",
            icon: "content_paste",
            name: "Historique",
            description: "Retrouver les éléments copiés",
            target: "clipboard",
            nav: true
        },
        {
            category: "Confort",
            icon: "keep",
            name: "Toujours au premier plan",
            description: "Garder la fenêtre active devant",
            target: "pin"
        },
        {
            category: "Confort",
            icon: "sticky_note_2",
            name: "Papier pense-bête",
            description: "Écrire et épingler sur le bureau",
            target: "memo"
        },
        {
            category: "Confort",
            icon: "notifications",
            name: "Notifications",
            description: "Activer ou couper les notifications",
            target: "notifications"
        },
        {
            category: "Fichiers",
            icon: "hard_drive",
            name: "Gros fichiers",
            description: "Comprendre ce qui remplit le disque",
            target: "largefiles"
        },
        {
            category: "Fichiers",
            icon: "workspaces",
            name: "Profils d’espace",
            description: "Retrouver une disposition de travail",
            target: "profiles"
        },
        {
            category: "Confort",
            icon: "keyboard",
            name: "Aide et raccourcis",
            description: "Les gestes et touches de Panneaux",
            target: "help"
        }
    ]
    ColumnLayout {
        anchors.fill: parent
        spacing: Appearance.spacing.large
        RowLayout {
            Layout.fillWidth: true
            spacing: Appearance.spacing.normal
            MaterialIcon {
                text: "construction"
                font.pointSize: Appearance.font.size.extraLarge
                color: Colours.palette.m3primary
            }
            ColumnLayout {
                spacing: Appearance.px(3)
                StyledText {
                    text: qsTr("L’atelier")
                    font.pointSize: Appearance.font.size.title
                }
                StyledText {
                    text: qsTr("Des outils à portée de main")
                    font.pointSize: Appearance.font.size.small
                    color: Colours.palette.m3onSurfaceVariant
                }
            }
            Item {
                Layout.fillWidth: true
            }
            IconButton {
                icon: "close"
                type: IconButton.Text
                onClicked: Bridge.dismissPanel()
            }
        }
        RowLayout {
            spacing: Appearance.px(6)
            Repeater {
                model: ["Tout", "Écran", "Audio", "Fichiers", "Confort"]
                IconTextButton {
                    required property string modelData
                    text: qsTr(modelData)
                    toggle: true
                    checked: root.filter === modelData
                    type: IconTextButton.Tonal
                    onClicked: root.filter = modelData
                }
            }
            Item {
                Layout.fillWidth: true
            }
        }
        StyledFlickable {
            id: scroll
            Layout.fillWidth: true
            Layout.fillHeight: true
            // Fondu discret tant qu'il reste du contenu en bas (même motif que le menu du dock).
            Rectangle {
                objectName: "moreFade"
                parent: scroll
                anchors.left: parent.left
                anchors.right: parent.right
                anchors.bottom: parent.bottom
                height: Appearance.px(32)
                z: 1
                visible: !scroll.atYEnd
                gradient: Gradient {
                    GradientStop {
                        position: 0
                        color: Qt.alpha(Colours.surfaceBase, 0)
                    }
                    GradientStop {
                        position: 1
                        color: Qt.alpha(Colours.surfaceBase, .96)
                    }
                }
            }
            clip: true
            contentWidth: width
            contentHeight: cardsGrid.implicitHeight
            flickableDirection: Flickable.VerticalFlick
            C.ScrollBar.vertical: StyledScrollBar {
                flickable: scroll
            }
            GridLayout {
                id: cardsGrid
                width: scroll.width - 10
                columns: 2
                columnSpacing: Appearance.spacing.normal
                rowSpacing: Appearance.spacing.normal
                Repeater {
                    model: root.cards.filter(c => root.filter === "Tout" || c.category === root.filter)
                    StyledRect {
                        id: card
                        required property var modelData
                        Layout.fillWidth: true
                        implicitHeight: Appearance.px(112)
                        radius: Appearance.rounding.large
                        color: Qt.alpha(Colours.palette.m3onSurface, 0.06)
                        StateLayer {
                            function onClicked() {
                                if (card.modelData.nav)
                                    Bridge.navigate(card.modelData.target);
                                else
                                    Bridge.action("toolRun", {
                                        id: card.modelData.target
                                    });
                            }
                        }
                        RowLayout {
                            anchors.fill: parent
                            anchors.margins: Appearance.padding.large
                            spacing: Appearance.spacing.larger
                            MaterialIcon {
                                text: card.modelData.icon
                                font.pointSize: Appearance.font.size.extraLarge
                                color: Colours.palette.m3primary
                            }
                            ColumnLayout {
                                Layout.fillWidth: true
                                spacing: Appearance.px(6)
                                StyledText {
                                    Layout.fillWidth: true
                                    text: qsTr(card.modelData.name)
                                    font.pointSize: Appearance.font.size.normal
                                    elide: Text.ElideRight
                                }
                                StyledText {
                                    Layout.fillWidth: true
                                    text: qsTr(card.modelData.description)
                                    font.pointSize: Appearance.font.size.small
                                    color: Colours.palette.m3onSurfaceVariant
                                    wrapMode: Text.Wrap
                                }
                            }
                            MaterialIcon {
                                text: "chevron_right"
                                font.pointSize: Appearance.font.size.larger
                                color: Colours.palette.m3outline
                            }
                        }
                    }
                }
            }
        }
    }
}
