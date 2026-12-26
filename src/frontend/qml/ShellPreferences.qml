import QtQuick
import qs.config
import qs.services
import "settings/v25"

// « Personnaliser » : la fenêtre des réglages (settings/v25/SettingsRoot.qml) posée sur le panneau.
// Point d'entrée chargé par Main.qml ; go(id) / openSection(name) forment l'API de navigation.
Item {
    id: page

    objectName: "shellPreferences"

    readonly property alias current: root.current

    // Bornée par l'écran : le contenu défile au-delà.
    implicitHeight: Math.min(Appearance.px(880), Bridge.screenHeight - Appearance.px(100))

    function go(id: string): void {
        root.go(id);
    }

    function openSection(name: string): void {
        root.openSection(name);
    }

    function openCustomEditor(): void {
        root.openCustomEditor();
    }

    function openDetectionGuide(): void {
        root.openDetectionGuide();
    }

    function openShortcutDialog(id: string, label: string): void {
        root.openShortcutDialog(id, label);
    }

    Connections {
        target: Bridge

        function onShellEvent(event: string): void {
            if (!Bridge.preview)
                return;
            if (event === "verifyRecorder")
                root.openShortcutDialog("panel", qsTr("Ouvrir le panneau"));
            else if (event === "verifyRecorderClose")
                root.finishShortcutDialog();
        }
    }

    Shortcut {
        sequence: "Ctrl+F"
        enabled: page.visible
        onActivated: root.focusSearch()
    }

    SettingsRoot {
        id: root

        anchors.fill: parent
        embedded: true
        onCloseRequested: Bridge.dismissPanel()
    }
}
