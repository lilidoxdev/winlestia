import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."

// Ligne : titre et description à gauche, boutons à droite (dessous quand la place manque).
GridLayout {
    id: field

    property string title
    property string hint
    default property alias control: box.data

    Layout.fillWidth: true
    columns: width > Appearance.px(420) ? 2 : 1
    columnSpacing: Appearance.px(12)
    rowSpacing: Appearance.px(8)

    Heading {
        title: field.title
        hint: field.hint
    }
    RowLayout {
        id: box

        Layout.alignment: field.columns === 2 ? Qt.AlignRight | Qt.AlignVCenter : Qt.AlignLeft
        spacing: Appearance.px(8)
    }
}
