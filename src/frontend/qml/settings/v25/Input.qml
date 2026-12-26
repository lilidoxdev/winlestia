import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."

// Champ de saisie en pilule.
Rectangle {
    id: box

    property alias field: input
    property alias text: input.text
    property alias placeholder: input.placeholderText
    property bool secret: false
    signal accepted

    Layout.fillWidth: true
    implicitHeight: input.implicitHeight + Appearance.px(14)
    radius: Appearance.px(12)
    color: Qt.alpha(Colours.palette.m3onSurface, 0.08)
    border.width: 1
    border.color: input.activeFocus ? Colours.palette.m3primary : Colours.palette.m3outlineVariant

    StyledTextField {
        id: input

        objectName: box.objectName + "Field"
        anchors.centerIn: parent
        width: parent.width - Appearance.px(20)
        echoMode: box.secret ? TextInput.Password : TextInput.Normal
        onAccepted: box.accepted()
    }
}
