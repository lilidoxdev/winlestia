import QtQuick
import QtQuick.Layouts
import qs.config

// Titre de carte, avec sa description.
ColumnLayout {
    property string title
    property string hint

    Layout.fillWidth: true
    spacing: Appearance.px(2)

    T {
        text: parent.title
        size: 16
        bold: true
    }
    T {
        visible: parent.hint !== ""
        text: parent.hint
        size: 13.5
        secondary: true
    }
}
