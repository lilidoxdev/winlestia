import QtQuick

QtObject {
    required property string text
    property string icon
    property bool separatorAbove: false
    property string trailingIcon
    property string activeIcon: icon
    property string activeText: text

    signal clicked
}
