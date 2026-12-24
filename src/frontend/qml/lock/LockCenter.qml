import QtQuick
import QtQuick.Layouts
import qs.components
import qs.services
import qs.config

ColumnLayout {
    id: root

    required property real centerScale

    // Deux lignes de message toujours comptées : un mot de passe refusé ne change pas l'échelle.
    readonly property real neededHeight: implicitHeight - message.implicitHeight + message.reservedHeight

    function focusInput(): void {
        password.focusInput();
    }

    spacing: Appearance.spacing.large

    LockClock {
        Layout.alignment: Qt.AlignHCenter
        Layout.topMargin: Appearance.padding.large
    }

    StyledText {
        Layout.alignment: Qt.AlignHCenter
        text: Time.format("dddd • d MMM").toUpperCase()
        color: Colours.palette.m3onSurface
        font.pointSize: Appearance.font.size.large
        font.weight: Font.DemiBold
    }

    LockAvatar {
        Layout.alignment: Qt.AlignHCenter
        Layout.topMargin: Appearance.spacing.large * 2
        Layout.bottomMargin: Appearance.spacing.large
        side: 300 * root.centerScale
    }

    LockPassword {
        id: password

        Layout.alignment: Qt.AlignHCenter
        Layout.preferredWidth: root.width * 0.85
        centerScale: root.centerScale
        blocked: message.waiting
    }

    LockMessage {
        id: message

        Layout.fillWidth: true
    }
}
