import QtQuick
import qs.components.controls
import ".."

// Bouton d'icône de la capture : nom accessible et infobulle (avec la lettre de raccourci).
IconButton {
    id: root

    required property string hint
    property string keys: ""
    property bool hovered: stateLayer.containsMouse

    type: IconButton.Text
    Accessible.role: Accessible.Button
    Accessible.name: keys ? hint + " · " + keys : hint

    ShellToolTip {
        visible: root.hovered && root.enabled
        delay: 500
        text: root.keys ? root.hint + "  ·  " + root.keys : root.hint
    }
}
