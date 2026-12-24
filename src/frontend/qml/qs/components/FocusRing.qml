import QtQuick
import qs.services
import qs.config

// Contour du focus clavier, commun à tous les contrôles ; effacé quand le focus ou le geste vient de la souris.
Rectangle {
    id: root

    property Item target
    property real grow: 2
    property bool clicked
    readonly property bool fromKeyboard: !clicked && (Window.activeFocusItem?.visualFocus ?? true)

    anchors.fill: target
    anchors.margins: -grow
    z: 100
    radius: (target?.radius ?? Appearance.rounding.small) + grow
    color: "transparent"
    border.width: 2
    border.color: Colours.palette.m3primary
    opacity: fromKeyboard ? 1 : 0
    visible: target?.activeFocus ?? false
    onVisibleChanged: if (!visible)
        clicked = false

    PointHandler {
        onActiveChanged: if (active)
            root.clicked = true
    }
}
