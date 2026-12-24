// Info-bulle aux couleurs de la palette. Fenêtre séparée pour sortir des limites de la
// fenêtre du dock.
import QtQuick
import QtQuick.Controls as C
import qs.components
import qs.config
import qs.services

C.ToolTip {
    id: root
    popupType: C.Popup.Window
    leftPadding: Appearance.padding.normal
    rightPadding: Appearance.padding.normal
    topPadding: Appearance.padding.smaller
    bottomPadding: Appearance.padding.smaller
    background: GlassSurface {
        radius: Appearance.rounding.small
        level: "tooltip"
    }
    contentItem: StyledText {
        text: root.text
        color: Colours.palette.m3onSurface
        font.pointSize: Appearance.font.size.small
    }
}
