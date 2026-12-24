import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import qs.modules.launcher as Launcher
import Quickshell

Column {
    id: root
    spacing: Appearance.spacing.larger
    PersistentProperties {
        id: vis
        property bool launcher: true
        property bool session: false
    }
    RowLayout {
        id: heading
        width: parent.width
        spacing: Appearance.spacing.normal
        MaterialIcon {
            text: "search"
            font.pointSize: Appearance.font.size.extraLarge
            color: Colours.palette.m3primary
        }
        StyledText {
            text: qsTr("Commande rapide")
            font.pointSize: Appearance.font.size.title
            Layout.fillWidth: true
        }
        StyledText {
            text: Bridge.settings.paletteShortcut || "Ctrl + F2"
            font.pointSize: Appearance.font.size.small
            color: Colours.palette.m3onSurfaceVariant
        }
        IconButton {
            icon: "close"
            type: IconButton.Text
            onClicked: Bridge.dismissPanel()
        }
    }
    readonly property bool wide: launcher.wallpaperMode
    Launcher.Content {
        id: launcher
        width: parent.width
        visibilities: vis
        panels: ({})
        maxHeight: Math.min(Appearance.px(610), Bridge.screenHeight - 210)
    }
    RowLayout {
        id: footer
        width: parent.width
        StyledText {
            text: qsTr("↑ ↓ naviguer · Entrée ouvrir · Échap fermer")
            font.pointSize: Appearance.font.size.small
            color: Colours.palette.m3onSurfaceVariant
            elide: Text.ElideRight
            Layout.fillWidth: true
            Layout.minimumWidth: 0
        }
        StyledText {
            text: qsTr("> commandes · 24 × 7 calculer")
            font.pointSize: Appearance.font.size.small
            color: Colours.palette.m3onSurfaceVariant
            elide: Text.ElideRight
            Layout.maximumWidth: footer.width * 0.5
        }
    }
    function reset() {
        vis.launcher = true;
        Bridge.searchPalette(Bridge.beginPalette());
        Qt.callLater(() => Bridge.focusPalette());
    }
}
