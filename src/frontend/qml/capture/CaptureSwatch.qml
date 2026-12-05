import QtQuick
import qs.components
import qs.services
import qs.config

// Pastille d'encre : couleur issue de la palette, anneau quand elle est active.
Item {
    id: root

    required property color swatch
    required property string hint
    property bool active
    signal picked

    implicitWidth: Appearance.px(26)
    implicitHeight: Appearance.px(26)
    Accessible.role: Accessible.Button
    Accessible.name: hint

    Rectangle {
        anchors.centerIn: parent
        width: Appearance.px(root.active ? 24 : 20)
        height: width
        radius: width / 2
        color: root.swatch
        border.width: root.active ? Math.max(2, Appearance.px(2)) : 1
        border.color: root.active ? Colours.palette.m3primary : Colours.palette.m3outlineVariant
        Behavior on width {
            enabled: !Appearance.reducedEffects
            Anim {}
        }
    }
    StateLayer {
        radius: root.width / 2
        function onClicked() {
            root.picked();
        }
    }
}
