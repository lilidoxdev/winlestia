import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.services
import qs.config

// Barre flottante près de la sélection : outils, style contextuel, actions. Placée dessous, dessus ou dedans selon la place.
StyledRect {
    id: root

    required property var canvas
    readonly property rect target: canvas.cropRect
    readonly property string kind: canvas.styleKind
    readonly property real margin: Appearance.px(12)
    readonly property real gap: Appearance.px(12)
    // Encres tirées du thème ; une teinte trop proche d'une déjà retenue est écartée (deux roses quasi identiques ne servent à rien).
    readonly property var inkChoices: {
        const all = [[Colours.palette.m3error, qsTr("Rouge")], [Colours.palette.m3primary, qsTr("Primaire")],
            [Colours.palette.m3tertiary, qsTr("Tertiaire")], [Colours.palette.m3secondary, qsTr("Secondaire")],
            [Colours.palette.m3primaryContainer, qsTr("Conteneur")], [Colours.palette.m3onSurface, qsTr("Clair")],
            [Colours.palette.m3surface, qsTr("Sombre")]];
        const kept = [];
        for (const item of all) {
            const c = item[0];
            if (kept.every(k => Math.hypot(k[0].r - c.r, k[0].g - c.g, k[0].b - c.b) > 0.22))
                kept.push(item);
        }
        return kept;
    }
    readonly property var inks: inkChoices.map(k => k[0])
    readonly property var inkNames: inkChoices.map(k => k[1])
    readonly property var tools: [{
            id: "select", icon: "arrow_selector_tool", hint: qsTr("Sélection"), key: "V"
        }, {
            id: "rectangle", icon: "crop_square", hint: qsTr("Rectangle"), key: "R"
        }, {
            id: "ellipse", icon: "circle", hint: qsTr("Ellipse"), key: "O"
        }, {
            id: "line", icon: "horizontal_rule", hint: qsTr("Ligne"), key: "L"
        }, {
            id: "arrow", icon: "north_east", hint: qsTr("Flèche"), key: "A"
        }, {
            id: "pen", icon: "edit", hint: qsTr("Crayon"), key: "P"
        }, {
            id: "highlighter", icon: "ink_highlighter", hint: qsTr("Surligneur"), key: "H"
        }, {
            id: "text", icon: "title", hint: qsTr("Texte"), key: "T"
        }, {
            id: "step", icon: "counter_1", hint: qsTr("Étape numérotée"), key: "N"
        }, {
            id: "pixelate", icon: "blur_on", hint: qsTr("Pixelliser"), key: "B"
        }, {
            id: "spotlight", icon: "highlight", hint: qsTr("Projecteur"), key: "S"
        }, {
            id: "crop", icon: "crop", hint: qsTr("Recadrer"), key: "C"
        }]
    readonly property bool inked: kind !== "select" && kind !== "crop"
    readonly property bool stroked: ["rectangle", "ellipse", "line", "arrow", "pen", "highlighter", "step", "pixelate",
        "spotlight"].indexOf(kind) >= 0
    readonly property real below: target.y + target.height + gap
    readonly property real above: target.y - height - gap - Appearance.px(30)

    width: column.implicitWidth + Appearance.padding.large * 2
    height: column.implicitHeight + Appearance.padding.normal * 2
    radius: Appearance.rounding.large
    color: Colours.palette.m3surface
    x: Math.max(margin, Math.min(parent.width - width - margin, target.x + target.width / 2 - width / 2))
    y: below + height + margin <= parent.height ? below : above >= margin ? above
        : Math.max(margin, Math.min(parent.height - height - margin, target.y + target.height - height - gap))

    // Bloque la souris : un clic dans une marge de la barre ne dessine pas sur la capture.
    MouseArea {
        anchors.fill: parent
        hoverEnabled: true
        onWheel: wheel => wheel.accepted = true
    }
    ColumnLayout {
        id: column
        anchors.centerIn: parent
        spacing: Appearance.spacing.small

        RowLayout {
            spacing: 2
            Repeater {
                model: root.tools
                CaptureButton {
                    required property var modelData
                    hint: modelData.hint
                    keys: modelData.key
                    icon: modelData.icon
                    checked: root.canvas.tool === modelData.id
                    type: checked ? IconButton.Tonal : IconButton.Text
                    onClicked: root.canvas.setTool(modelData.id)
                }
            }
        }

        RowLayout {
            spacing: Appearance.spacing.small
            Repeater {
                model: root.inked ? root.inks : []
                CaptureSwatch {
                    required property int index
                    required property color modelData
                    swatch: modelData
                    hint: root.inkNames[index]
                    active: Qt.colorEqual(modelData, root.canvas.ink)
                    onPicked: root.canvas.setInk(modelData.toString())
                }
            }
            CaptureButton {
                visible: root.inked
                hint: qsTr("Pipette : prendre une couleur de l’image")
                icon: "colorize"
                checked: root.canvas.picking
                type: checked ? IconButton.Tonal : IconButton.Text
                onClicked: root.canvas.startPick()
            }
            Repeater {
                model: root.stroked ? 3 : 0
                Item {
                    id: level
                    required property int index
                    implicitWidth: Appearance.px(30)
                    implicitHeight: Appearance.px(30)
                    Accessible.role: Accessible.Button
                    Accessible.name: qsTr("Épaisseur") + " " + (index + 1)
                    StyledRect {
                        anchors.fill: parent
                        radius: Appearance.rounding.small
                        color: root.canvas.widthLevel === level.index ? Colours.palette.m3secondaryContainer : "transparent"
                    }
                    Rectangle {
                        anchors.centerIn: parent
                        width: Appearance.px(5 + level.index * 4)
                        height: width
                        radius: width / 2
                        color: Colours.palette.m3onSurface
                    }
                    StateLayer {
                        radius: Appearance.rounding.small
                        function onClicked() {
                            root.canvas.setWidthLevel(level.index);
                        }
                    }
                }
            }
            CaptureButton {
                visible: root.kind === "rectangle" || root.kind === "ellipse"
                hint: qsTr("Remplissage")
                icon: "format_color_fill"
                checked: root.canvas.fill
                type: checked ? IconButton.Tonal : IconButton.Text
                onClicked: root.canvas.setFill(!root.canvas.fill)
            }
            CaptureButton {
                visible: root.kind === "text"
                hint: qsTr("Texte plus petit")
                icon: "text_decrease"
                onClicked: root.canvas.setTextSize(root.canvas.textSize - 2)
            }
            StyledText {
                visible: root.kind === "text"
                text: root.canvas.textSize
                font.pointSize: Appearance.font.size.small
            }
            CaptureButton {
                visible: root.kind === "text"
                hint: qsTr("Texte plus grand")
                icon: "text_increase"
                onClicked: root.canvas.setTextSize(root.canvas.textSize + 2)
            }
            CaptureButton {
                visible: root.kind === "text"
                hint: qsTr("Fond du texte")
                icon: "label"
                checked: root.canvas.textBg
                type: checked ? IconButton.Tonal : IconButton.Text
                onClicked: root.canvas.setTextBg(!root.canvas.textBg)
            }
            CaptureButton {
                hint: qsTr("Cadre sur fond dégradé")
                keys: "F"
                icon: "filter_frames"
                checked: root.canvas.frameOn
                type: checked ? IconButton.Tonal : IconButton.Text
                onClicked: root.canvas.toggleFrame()
            }
        }

        RowLayout {
            spacing: Appearance.spacing.small
            CaptureButton {
                hint: qsTr("Annuler")
                keys: "Ctrl Z"
                icon: "undo"
                disabled: !root.canvas.canUndo
                onClicked: root.canvas.undo()
            }
            CaptureButton {
                hint: qsTr("Rétablir")
                keys: "Ctrl Y"
                icon: "redo"
                disabled: !root.canvas.canRedo
                onClicked: root.canvas.redo()
            }
            Item {
                Layout.fillWidth: true
                implicitWidth: Appearance.px(8)
            }
            CaptureButton {
                hint: qsTr("Extraire le texte")
                icon: "document_scanner"
                onClicked: root.canvas.act("ocr")
            }
            CaptureButton {
                hint: qsTr("Épingler sur le bureau")
                icon: "keep"
                onClicked: root.canvas.act("pin")
            }
            CaptureButton {
                hint: qsTr("Enregistrer en PNG")
                keys: "Ctrl S"
                icon: "save"
                onClicked: root.canvas.act("save")
            }
            CaptureButton {
                hint: qsTr("Fermer")
                keys: qsTr("Échap")
                icon: "close"
                onClicked: root.canvas.act("close")
            }
            IconTextButton {
                icon: "content_copy"
                type: IconTextButton.Filled
                checked: true
                text: qsTr("Copier")
                Accessible.role: Accessible.Button
                Accessible.name: qsTr("Copier") + " · Ctrl C"
                onClicked: root.canvas.act("copy")
            }
        }
    }
}
