import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import "../../qs/components/controls/keys.js" as KeyNav

// Bouton en pilule : icône + texte.
Rectangle {
    id: btn

    property string text
    property string icon
    property bool primary: false
    property bool selected: false
    readonly property color ink: primary || selected ? Colours.palette.m3onPrimary : Colours.palette.m3onSurface
    signal clicked

    function activate(): void {
        if (enabled)
            clicked();
    }

    implicitHeight: Math.max(Appearance.px(38), label.implicitHeight + Appearance.px(14))
    implicitWidth: row.implicitWidth + Appearance.px(text === "" ? 20 : 32)
    Layout.maximumWidth: implicitWidth
    Layout.fillWidth: true
    radius: height / 2
    color: primary || selected ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3onSurface, 0.11)
    opacity: enabled ? 1 : 0.45
    activeFocusOnTab: true
    Keys.onPressed: event => KeyNav.activate(event, activate)
    Accessible.role: Accessible.Button
    Accessible.name: text !== "" ? text : icon
    Accessible.onPressAction: activate()

    StateLayer {
        color: btn.ink
        function onClicked(): void {
            btn.activate();
        }
    }

    RowLayout {
        id: row

        anchors.centerIn: parent
        width: Math.min(implicitWidth, btn.width - Appearance.px(16))
        spacing: Appearance.px(8)

        I {
            visible: btn.icon !== ""
            text: btn.icon
            color: btn.ink
        }
        T {
            id: label

            visible: btn.text !== ""
            text: btn.text
            size: 14
            font.weight: Font.Medium
            color: btn.ink
            wrapMode: Text.Wrap
            elide: Text.ElideRight
        }
    }

    FocusRing {
        target: btn
        visible: btn.activeFocus
    }
}
