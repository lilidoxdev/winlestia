import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import "../../qs/components/controls/keys.js" as KeyNav

// Carte à choix avec image. La sélection se voit (contour, coche, gras) et se lit (Accessible).
Rectangle {
    id: choice

    property string title
    property string hint
    property bool selected: false
    property real previewHeight: 112
    property Component preview
    signal picked

    function activate(): void {
        if (enabled)
            picked();
    }

    Layout.fillWidth: true
    Layout.fillHeight: true
    implicitHeight: body.implicitHeight + Appearance.px(18)
    radius: Appearance.px(18)
    color: Qt.alpha(Colours.palette.m3onSurface, selected ? 0.11 : 0.06)
    border.width: selected ? Appearance.px(2.5) : 0
    border.color: Colours.palette.m3primary
    activeFocusOnTab: true
    Keys.onPressed: event => KeyNav.activate(event, activate)
    Accessible.role: Accessible.RadioButton
    Accessible.name: title
    Accessible.description: hint
    Accessible.checkable: true
    Accessible.checked: selected
    Accessible.onPressAction: activate()

    StateLayer {
        function onClicked(): void {
            choice.activate();
        }
    }

    ColumnLayout {
        id: body

        anchors.left: parent.left
        anchors.right: parent.right
        anchors.top: parent.top
        anchors.margins: Appearance.px(8)
        spacing: Appearance.px(2)

        Loader {
            Layout.fillWidth: true
            Layout.preferredHeight: Appearance.px(choice.previewHeight)
            Layout.bottomMargin: Appearance.px(7)
            sourceComponent: choice.preview
        }
        T {
            text: choice.title
            size: 14.5
            bold: choice.selected
            horizontalAlignment: Text.AlignHCenter
        }
        T {
            visible: choice.hint !== ""
            text: choice.hint
            size: 12.5
            secondary: true
            horizontalAlignment: Text.AlignHCenter
        }
    }

    Rectangle {
        visible: choice.selected
        anchors.top: parent.top
        anchors.right: parent.right
        anchors.margins: Appearance.px(14)
        width: Appearance.px(24)
        height: width
        radius: width / 2
        color: Colours.palette.m3primary

        I {
            anchors.centerIn: parent
            text: "check"
            size: 17
            color: Colours.palette.m3onPrimary
        }
    }

    FocusRing {
        target: choice
        visible: choice.activeFocus
    }
}
