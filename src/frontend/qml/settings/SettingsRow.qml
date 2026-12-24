import QtQuick
import QtQuick.Layouts
import qs.components
import qs.services
import qs.config
import "."

// Un réglage : libellé + description grise d'une ligne à gauche, contrôle(s) à droite.
// Les lignes conditionnelles (`shown`) animent hauteur et opacité ; la recherche fait pulser une ligne avec pulse().
FocusScope {
    id: row

    property string rowId
    property string title: SettingsIndex.label(rowId)
    property string hint: SettingsIndex.desc(rowId)
    property color hintColor: Colours.palette.m3outlineText
    // Valeur à la couleur d'accent affichée à droite du titre (curseurs) : « 1864 ms ».
    property string valueText
    property bool shown: true
    // Sous-option en retrait qui dépend de la ligne au-dessus.
    property bool sub: false
    // Contrôle sous le texte, sur toute la largeur (curseurs, listes d'options, pastilles).
    property bool below: false
    property bool dim: false
    // Le contrôle activé quand on clique la ligne elle-même (interrupteurs).
    property Item target: null
    // Aperçu décoratif optionnel (Component, ex. OptionPreview) : à gauche du texte en large, au-dessus des contrôles en étroit.
    property Component preview: null
    default property alias control: ctl.data

    readonly property bool stacked: width < 460
    readonly property bool dropped: below || stacked
    readonly property real reveal: shownAmount
    property real shownAmount: shown ? 1 : 0
    readonly property real indent: sub ? Appearance.padding.large * 2 : 0

    // Clic sur une ligne dont le contrôle est désactivé (ex. mot de passe manquant).
    signal blockedTapped

    function activate(): void {
        if (!dim && target && !target.enabled)
            blockedTapped();
        if (dim || !target || !target.enabled)
            return;
        target.forceActiveFocus();
        if (target.toggle)
            target.toggle();
    }

    // Surbrillance brève utilisée par la recherche ; ignorée avec les effets réduits.
    function pulse(): void {
        if (Appearance.reducedEffects)
            return;
        pulseAnim.restart();
    }

    Layout.fillWidth: true
    implicitHeight: bg.implicitHeight * shownAmount
    visible: shownAmount > 0.001
    clip: shownAmount < 0.999
    opacity: shownAmount * (dim ? 0.5 : 1)
    enabled: !dim

    Behavior on shownAmount {
        enabled: !Appearance.reducedEffects

        Anim {
            duration: Appearance.anim.durations.small
        }
    }

    StyledRect {
        id: bg

        anchors.left: parent.left
        anchors.right: parent.right
        anchors.top: parent.top
        implicitHeight: grid.implicitHeight + Appearance.padding.larger * 2
        radius: Appearance.rounding.small
        color: Qt.alpha(Colours.palette.m3onSurface, hover.hovered && !row.dim && row.target ? 0.06 : 0)

        HoverHandler {
            id: hover
        }

        TapHandler {
            enabled: row.target !== null && !row.dim
            onTapped: row.activate()
        }

        Rectangle {
            visible: row.sub
            x: Appearance.padding.large
            y: Appearance.padding.smaller
            width: 2
            height: parent.height - Appearance.padding.smaller * 2
            radius: 1
            color: Colours.palette.m3outlineVariant
        }

        GridLayout {
            id: grid

            anchors.left: parent.left
            anchors.right: parent.right
            anchors.top: parent.top
            anchors.leftMargin: Appearance.padding.larger + row.indent
            anchors.rightMargin: Appearance.padding.larger
            anchors.topMargin: Appearance.padding.larger
            columns: 2
            columnSpacing: Appearance.spacing.normal
            rowSpacing: Appearance.spacing.smaller

            RowLayout {
                Layout.row: 0
                Layout.column: 0
                Layout.fillWidth: true
                Layout.alignment: Qt.AlignVCenter
                spacing: Appearance.spacing.normal

                Loader {
                    active: row.preview !== null && !row.stacked
                    visible: active
                    Layout.alignment: Qt.AlignVCenter
                    sourceComponent: row.preview
                }

                ColumnLayout {
                    Layout.fillWidth: true
                    Layout.minimumWidth: 120
                    Layout.alignment: Qt.AlignVCenter
                    spacing: 1

                    StyledText {
                        Layout.fillWidth: true
                        wrapMode: Text.WordWrap
                        text: row.title
                        font.pointSize: Appearance.font.size.normal
                    }

                    StyledText {
                        Layout.fillWidth: true
                        visible: text !== ""
                        wrapMode: Text.WordWrap
                        text: row.hint
                        font.pointSize: Appearance.font.size.small
                        color: row.hintColor
                    }
                }
            }

            Loader {
                Layout.row: 1
                Layout.column: 0
                Layout.columnSpan: 2
                Layout.alignment: Qt.AlignLeft | Qt.AlignVCenter
                active: row.preview !== null && row.stacked
                visible: active
                sourceComponent: row.preview
            }

            StyledText {
                Layout.row: 0
                Layout.column: 1
                Layout.alignment: Qt.AlignVCenter
                visible: row.valueText !== ""
                text: row.valueText
                font.pointSize: Appearance.font.size.small
                font.weight: Font.Medium
                color: Colours.palette.m3primary
            }

            RowLayout {
                id: ctl

                Layout.row: row.dropped ? (row.preview !== null && row.stacked ? 2 : 1) : 0
                Layout.column: row.dropped ? 0 : 1
                Layout.columnSpan: row.dropped ? 2 : 1
                Layout.fillWidth: row.dropped
                Layout.alignment: row.dropped ? Qt.AlignLeft | Qt.AlignVCenter : Qt.AlignRight | Qt.AlignVCenter
                visible: children.length > 0
                spacing: Appearance.spacing.small
            }
        }
    }

    SettingsFocusRing {
        target: bg
        grow: 0
        visible: row.activeFocus && row.visible
    }

    Rectangle {
        id: glow

        anchors.fill: bg
        radius: bg.radius
        color: Qt.alpha(Colours.palette.m3primary, 0.18)
        border.width: 2
        border.color: Colours.palette.m3primary
        opacity: 0
        visible: opacity > 0
    }

    NumberAnimation {
        id: pulseAnim

        target: glow
        property: "opacity"
        from: 1
        to: 0
        duration: Math.round(Appearance.anim.durations.large * (Bridge.settings.motionScale ?? 1))
        easing.type: Easing.BezierSpline
        easing.bezierCurve: Appearance.anim.curves.standardDecel
    }
}
