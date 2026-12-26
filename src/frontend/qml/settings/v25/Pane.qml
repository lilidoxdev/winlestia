import QtQuick
import qs.config
import qs.services

// Petite surface « verre » dans un aperçu.
Rectangle {
    property bool lit: false
    property string tone
    property real strength: 0.82

    radius: Appearance.px(8)
    color: tone === "light" ? Qt.alpha("white", 0.92) : tone === "dark" ? Qt.alpha("black", 0.84)
        : tone === "custom" ? Qt.alpha(Bridge.settings.customPalette?.background ?? Colours.surfaceBase, 0.94)
        : Qt.alpha(Colours.surfaceBase, strength)
    border.width: lit ? Appearance.px(2) : 1
    border.color: lit ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3onSurface, 0.3)
}
