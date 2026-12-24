// Avis court du moteur quand le panneau est fermé. Laisse passer les clics, ne prend jamais le focus, masqué au repos.
import QtQuick
import QtQuick.Layouts
import QtQuick.Window
import qs.components
import qs.services
import qs.config
import "NoticeText.js" as NoticeText

Window {
    id: root
    objectName: "noticeOsd"
    title: "Winlestia · " + qsTr("Avis")
    transientParent: null
    color: "transparent"
    flags: Qt.Tool | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint | Qt.WindowDoesNotAcceptFocus
        | Qt.WindowTransparentForInput
    property string message: ""
    property string lastText: ""
    property real lastAt: 0
    width: Appearance.px(440)
    height: row.implicitHeight + Appearance.padding.large * 2
    x: Bridge.screenX + (Bridge.screenWidth - width) / 2
    y: Bridge.screenY + Bridge.screenHeight - height - Appearance.px(120)
    visible: hideTimer.running
    // Le même avis répété en rafale n'est montré qu'une fois.
    function show(text) {
        const now = Date.now();
        if (!text || (text === lastText && now - lastAt < 10000))
            return;
        lastText = text;
        lastAt = now;
        message = NoticeText.localized(text);
        hideTimer.restart();
    }
    function hide() {
        hideTimer.stop();
        lastText = "";
    }
    Timer {
        id: hideTimer
        interval: 4500
    }
    // Même matière et même grammaire que les menus du dock.
    GlassSurface {
        anchors.fill: parent
        radius: Appearance.rounding.large
        level: "menu"
    }
    Item {
        anchors.fill: parent
        Accessible.role: Accessible.AlertMessage
        Accessible.name: root.message
        RowLayout {
            id: row
            anchors.left: parent.left
            anchors.right: parent.right
            anchors.margins: Appearance.padding.large
            anchors.verticalCenter: parent.verticalCenter
            spacing: Appearance.spacing.normal
            MaterialIcon {
                text: "info"
                font.pointSize: Appearance.font.size.large
                color: Colours.palette.m3onSurfaceVariant
            }
            StyledText {
                id: label
                objectName: "noticeOsdText"
                Layout.fillWidth: true
                text: root.message
                wrapMode: Text.Wrap
                font.pointSize: Appearance.font.size.small
            }
        }
    }
}
