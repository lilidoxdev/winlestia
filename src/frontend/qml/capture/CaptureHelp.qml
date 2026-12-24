import QtQuick
import QtQuick.Layouts
import qs.components
import qs.services
import qs.config

// Aide des raccourcis (touche ?). Une ligne par famille de gestes.
StyledRect {
    id: root

    readonly property var rows: [{
            keys: "V R O L A P H T N B S C",
            text: qsTr(
                "Outils : sélection, rectangle, ellipse, ligne, flèche, crayon, surligneur, texte, étape, flou, projecteur, recadrer")
        }, {
            keys: qsTr("Maj"),
            text: qsTr("Contraindre : carré, cercle, angles de 45°")
        }, {
            keys: "Ctrl C · ↵",
            text: qsTr("Copier la capture")
        }, {
            keys: "Ctrl S",
            text: qsTr("Enregistrer en PNG")
        }, {
            keys: "Ctrl Z · Ctrl Y",
            text: qsTr("Annuler · rétablir")
        }, {
            keys: "Ctrl D · Suppr",
            text: qsTr("Dupliquer · supprimer l’objet")
        }, {
            keys: "← ↑ → ↓",
            text: qsTr("Déplacer d’un pixel (Maj : dix)")
        }, {
            keys: "[ ]",
            text: qsTr("Ordre d’empilement")
        }, {
            keys: qsTr("Molette"),
            text: qsTr("Épaisseur ou taille du texte")
        }, {
            keys: "F",
            text: qsTr("Cadre sur fond dégradé")
        }, {
            keys: "C",
            text: qsTr("Sélection : copier la couleur sous le curseur")
        }, {
            keys: qsTr("Espace"),
            text: qsTr("Sélection : tout l’écran · R : dernière zone")
        }, {
            keys: qsTr("Échap"),
            text: qsTr("Un niveau en arrière, puis fermer")
        }]

    anchors.centerIn: parent
    width: Math.min(Appearance.px(720), parent.width - Appearance.px(40))
    height: Math.min(list.implicitHeight + Appearance.padding.large * 2, parent.height - Appearance.px(40))
    radius: Appearance.rounding.large
    color: Colours.palette.m3surface
    Accessible.role: Accessible.Dialog
    Accessible.name: qsTr("Raccourcis de la capture")

    MouseArea {
        anchors.fill: parent
    }
    ColumnLayout {
        id: list
        anchors.fill: parent
        anchors.margins: Appearance.padding.large
        spacing: Appearance.spacing.small
        StyledText {
            text: qsTr("Raccourcis de la capture")
            font.pointSize: Appearance.font.size.larger
        }
        Repeater {
            model: root.rows
            RowLayout {
                required property var modelData
                Layout.fillWidth: true
                spacing: Appearance.spacing.normal
                StyledText {
                    Layout.preferredWidth: Appearance.px(170)
                    text: modelData.keys
                    color: Colours.palette.m3primary
                    font.pointSize: Appearance.font.size.small
                }
                StyledText {
                    Layout.fillWidth: true
                    text: modelData.text
                    wrapMode: Text.Wrap
                    font.pointSize: Appearance.font.size.small
                }
            }
        }
    }
}
