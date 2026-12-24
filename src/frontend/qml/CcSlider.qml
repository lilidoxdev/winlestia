// Curseur du Centre de contrôle : rangée voilée, icône à gauche, piste fine primaire avec poignée, valeur à droite.
import QtQuick
import QtQuick.Templates as T
import qs.components
import qs.services
import qs.config
import "qs/components/controls/keys.js" as KeyNav

T.Slider {
    id: root
    property string icon: ""
    property real source: 0
    property bool showValue: true
    property bool iconActive: true
    property string accessibleName
    readonly property color dim: Qt.alpha(Colours.palette.m3onSurface, 0.38)
    signal iconClicked

    hoverEnabled: true
    activeFocusOnTab: true
    Keys.onPressed: event => KeyNav.slide(root, event)
    Keys.onReleased: event => KeyNav.release(root, event)
    onActiveFocusChanged: if (!activeFocus && pressed)
        pressed = false
    Accessible.name: accessibleName

    implicitHeight: Appearance.px(44)
    implicitWidth: Appearance.px(200)
    from: 0
    to: 100
    stepSize: 1
    Binding {
        target: root
        property: "value"
        value: root.source
        when: !root.pressed
    }
    leftPadding: icon !== "" ? Appearance.px(44) : Appearance.px(14)
    rightPadding: showValue ? Appearance.px(58) : Appearance.px(14)
    background: Rectangle {
        radius: Appearance.px(14)
        color: Qt.alpha(Colours.palette.m3onSurface, !root.enabled ? 0.04 : root.pressed ? 0.11 : root.hovered ? 0.09 : 0.06)
        Rectangle {
            x: root.leftPadding
            anchors.verticalCenter: parent.verticalCenter
            width: root.availableWidth
            height: Appearance.px(8)
            radius: height / 2
            color: Qt.alpha(Colours.palette.m3onSurface, 0.18)
            Rectangle {
                width: root.visualPosition * (parent.width - root.handle.width) + (root.value > 0 ? root.handle.width : 0)
                height: parent.height
                radius: parent.radius
                color: root.enabled ? Colours.palette.m3primary : root.dim
            }
        }
    }
    handle: Rectangle {
        x: root.leftPadding + root.visualPosition * (root.availableWidth - width)
        y: (root.height - height) / 2
        implicitWidth: Appearance.px(6)
        implicitHeight: root.pressed ? Appearance.px(26) : Appearance.px(22)
        radius: width / 2
        color: root.enabled ? Colours.palette.m3primary : root.dim
    }
    MaterialIcon {
        id: glyph
        x: (Appearance.px(44) - width) / 2
        anchors.verticalCenter: parent.verticalCenter
        text: root.icon
        fill: root.iconActive ? 1 : 0
        color: !root.enabled ? root.dim : Colours.palette.m3onSurface
    }
    StyledText {
        visible: root.showValue
        anchors.right: parent.right
        anchors.rightMargin: Appearance.px(12)
        anchors.verticalCenter: parent.verticalCenter
        text: Math.round(root.value) + " %"
        font.pointSize: Appearance.font.size.small
        color: !root.enabled ? root.dim : Colours.palette.m3onSurfaceVariant
    }
    MouseArea {
        id: muteArea
        visible: root.icon !== ""
        activeFocusOnTab: !Accessible.ignored
        Accessible.role: Accessible.Button
        // L’icône dit l’état : « _off » = coupé. La luminosité n’a pas de coupure.
        Accessible.ignored: !/volume|mic/.test(root.icon)
        Accessible.name: (root.icon.endsWith("_off") ? qsTr("Rétablir le son") : qsTr("Couper le son")) + " · " + root.accessibleName
        Accessible.onPressAction: root.iconClicked()
        Keys.onSpacePressed: root.iconClicked()
        Keys.onReturnPressed: root.iconClicked()
        Keys.onEnterPressed: root.iconClicked()
        FocusRing {
            target: muteArea
            radius: Appearance.px(14) + grow
        }
        x: 0
        width: Appearance.px(44)
        height: parent.height
        cursorShape: Qt.PointingHandCursor
        onClicked: root.iconClicked()
    }
    FocusRing {
        target: root
        radius: Appearance.px(14) + grow
    }
}
