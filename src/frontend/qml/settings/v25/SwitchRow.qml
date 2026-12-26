import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import ".."

// Titre et description à gauche, interrupteur à droite.
RowLayout {
    id: row

    property string title
    property string hint
    property bool value: false
    property string name: title
    // Faux : ligne grisée, l'interrupteur ne répond pas.
    property bool usable: true
    signal toggled(bool checked)

    Layout.fillWidth: true
    spacing: Appearance.px(12)
    opacity: usable ? 1 : 0.5

    ColumnLayout {
        Layout.fillWidth: true
        spacing: Appearance.px(2)

        T {
            visible: row.title !== ""
            text: row.title
            size: 16
            bold: true
        }
        T {
            visible: row.hint !== ""
            text: row.hint
            size: 13.5
            secondary: true
        }
    }

    SettingsSwitch {
        value: row.value
        enabled: row.usable
        accessibleName: row.name
        focusRing.visible: true
        onToggled: row.toggled(checked)
    }
}
