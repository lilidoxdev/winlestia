import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."

// Petit choix exclusif en pilules. model : [{label, value}].
Buttons {
    id: seg

    property var model: []
    property var current
    property string name
    signal chosen(var value)

    Repeater {
        model: seg.model

        Btn {
            required property var modelData

            objectName: seg.name + "-" + modelData.value
            width: Math.min(implicitWidth, seg.width)
            text: modelData.label
            selected: modelData.value === seg.current
            Accessible.role: Accessible.RadioButton
            Accessible.checkable: true
            Accessible.checked: selected
            onClicked: seg.chosen(modelData.value)
        }
    }
}
