import QtQuick
import QtQuick.Layouts
import ".."
import "../blocks"

// Conteneur `column` : gap, padding, align (alignement par défaut des enfants).
Item {
    id: box

    property var spec: null
    property var ctx: ({})
    property var host: null
    readonly property real sc: ctx && ctx.scale > 0 ? ctx.scale : 1

    readonly property real pad: spec && spec.padding >= 0 ? Number(spec.padding) : 0
    readonly property real padPx: pad * sc

    // Bouton tonal : un conteneur portant une action Winlestia Link d'envoi, de sonnerie, de dossier ou d'activation est peint en pastille.
    readonly property bool pill: !!spec && !!spec.action && ["link.send", "link.ping", "link.openInbox", "link.enable"].indexOf(spec.action.type) >= 0

    implicitWidth: lay.implicitWidth + padPx * 2
    implicitHeight: lay.implicitHeight + padPx * 2

    ColumnLayout {
        id: lay

        anchors.fill: parent
        anchors.margins: box.padPx
        spacing: box.spec && box.spec.gap >= 0 ? Number(box.spec.gap) * box.sc : 8 * box.sc

        Repeater {
            model: box.spec && box.spec.children ? box.spec.children : []

            BlockNode {
                required property var modelData

                spec: modelData
                ctx: box.ctx
                host: box.host
                parentKind: "column"
                parentAlign: box.spec && box.spec.align ? box.spec.align : ""
            }
        }
    }

    Rectangle {
        anchors.fill: parent
        z: -2
        visible: box.pill
        radius: height / 2
        color: Qt.alpha(WinjetTheme.accent, pillHover.hovered && !(box.host && box.host.editing) ? 0.26 : 0.16)
    }

    HoverHandler {
        id: pillHover

        enabled: box.pill
    }

    ActionArea {
        spec: box.spec
        host: box.host
        z: -1
    }
}
