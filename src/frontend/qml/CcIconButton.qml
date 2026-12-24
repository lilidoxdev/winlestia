// Bouton rond tonal 36 px avec info-bulle.
import QtQuick
import qs.components.controls
import qs.services
import qs.config

IconButton {
    id: root
    property string tip: ""
    accessibleName: tip
    type: IconButton.Tonal
    implicitHeight: Appearance.px(36)
    inactiveColour: Colours.palette.m3surfaceContainerHigh
    inactiveOnColour: Colours.palette.m3onSurfaceVariant
    HoverHandler {
        id: hover
    }
    ShellToolTip {
        visible: hover.hovered && root.tip !== ""
        delay: 400
        text: root.tip
    }
}
