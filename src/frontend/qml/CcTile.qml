// Tuile à bascule : éteinte = voile neutre, pastille ronde, icône contour ; allumée = voile primaire bordé, pastille primaire, icône
// pleine.
import QtQuick
import QtQuick.Layouts
import qs.components
import qs.services
import qs.config
import "qs/components/controls/keys.js" as KeyNav

Item {
    id: root
    property string icon: ""
    property string title: ""
    property string subtitle: ""
    property bool checked: false
    property bool chevron: false
    property string tip: ""
    signal toggled
    signal opened

    implicitHeight: Math.max(Appearance.px(68), texts.implicitHeight + Appearance.px(16))
    readonly property color onColour: Colours.palette.m3onSurface
    // Pastille d'icône concentrique : rayon = rayon de la tuile − marge.
    readonly property real discSize: Appearance.px(40)
    readonly property real discMargin: Appearance.px(10)
    Rectangle {
        id: body
        anchors.fill: parent
        radius: root.checked ? Appearance.px(20) : Math.min(height / 2, root.discSize / 2 + root.discMargin + Appearance.px(4))
        color: root.checked ? Qt.alpha(Colours.palette.m3primary, 0.18) : Qt.alpha(Colours.palette.m3onSurface, 0.06)
        // Contour plein une fois allumée : l'état reste lisible même avec une palette peu colorée.
        border.width: root.checked ? 2 : 1
        border.color: root.checked ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3onSurface, 0.07)
        Behavior on color {
            ColorAnimation {
                duration: Appearance.anim.durations.expressiveSlowEffects
                easing.type: Easing.BezierSpline
                easing.bezierCurve: Appearance.anim.curves.expressiveSlowEffects
            }
        }
        // Couche d'état du corps de la tuile.
        Rectangle {
            anchors.fill: parent
            radius: parent.radius
            color: Qt.alpha(root.onColour, bodyArea.pressed ? 0.12 : bodyArea.containsMouse ? 0.08 : 0)
        }
        Behavior on radius {
            NumberAnimation {
                duration: Appearance.anim.durations.expressiveSlowEffects
                easing.type: Easing.BezierSpline
                easing.bezierCurve: Appearance.anim.curves.expressiveSlowEffects
            }
        }
    }
    RowLayout {
        anchors.fill: parent
        anchors.leftMargin: root.discMargin
        anchors.rightMargin: root.chevron ? Appearance.px(4) : Appearance.px(10)
        spacing: Appearance.px(8)
        Rectangle {
            Layout.preferredWidth: root.discSize
            Layout.preferredHeight: root.discSize
            radius: root.checked ? Math.max(0, body.radius - root.discMargin) : height / 2
            color: root.checked ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3onSurface, 0.09)
            MaterialIcon {
                anchors.centerIn: parent
                text: root.icon
                fill: root.checked ? 1 : 0
                color: root.checked ? Colours.palette.m3onPrimary : Colours.palette.m3onSurfaceVariant
                font.pointSize: Appearance.font.size.large
                Behavior on fill {
                    Anim {}
                }
            }
        }
        ColumnLayout {
            id: texts
            Layout.fillWidth: true
            spacing: 0
            StyledText {
                Layout.fillWidth: true
                text: root.title
                wrapMode: Text.Wrap
                maximumLineCount: 2
                elide: Text.ElideRight
                font.pointSize: Appearance.font.size.normal
                font.weight: Font.Medium
                color: root.onColour
            }
            StyledText {
                Layout.fillWidth: true
                id: detail
                text: root.subtitle
                maximumLineCount: 1
                elide: Text.ElideRight
                font.pointSize: Appearance.font.size.small
                color: Colours.palette.m3onSurfaceVariant
            }
        }
        Item {
            visible: root.chevron
            Layout.preferredWidth: Appearance.px(20)
            Layout.preferredHeight: Appearance.px(32)
            Rectangle {
                anchors.centerIn: parent
                width: parent.width
                height: parent.height
                radius: width / 2
                color: Qt.alpha(root.onColour, openArea.pressed ? 0.12 : openArea.containsMouse ? 0.08 : 0)
            }
            MaterialIcon {
                anchors.centerIn: parent
                text: "chevron_right"
                color: Colours.palette.m3onSurfaceVariant
            }
        }
    }
    HoverHandler {
        id: hover
    }
    ShellToolTip {
        // Sous-titre coupé (nom de réseau long…) : l'infobulle le donne en entier.
        visible: hover.hovered && (root.tip !== "" || detail.truncated)
        delay: 600
        text: detail.truncated ? root.subtitle + (root.tip !== "" ? "\n" + root.tip : "") : root.tip
    }
    MouseArea {
        id: bodyArea
        objectName: "tileBody"
        hoverEnabled: true
        activeFocusOnTab: true
        Keys.onPressed: event => KeyNav.activate(event, root.toggled)
        Accessible.role: Accessible.Button
        Accessible.name: root.title
        Accessible.description: root.subtitle
        Accessible.checkable: true
        Accessible.checked: root.checked
        Accessible.onPressAction: root.toggled()
        width: root.chevron ? root.width - 36 : root.width
        height: root.height
        cursorShape: Qt.PointingHandCursor
        onClicked: root.toggled()
    }
    MouseArea {
        id: openArea
        objectName: "tileOpen"
        hoverEnabled: true
        activeFocusOnTab: true
        Keys.onPressed: event => KeyNav.activate(event, root.opened)
        Accessible.role: Accessible.Button
        Accessible.name: root.title + " ›"
        Accessible.onPressAction: root.opened()
        visible: root.chevron
        x: root.width - 36
        width: Appearance.px(36)
        height: root.height
        cursorShape: Qt.PointingHandCursor
        onClicked: root.opened()
    }
    FocusRing {
        parent: bodyArea
        target: bodyArea
        radius: body.radius + grow
    }
    FocusRing {
        parent: openArea
        target: openArea
        radius: height / 2
    }
}
