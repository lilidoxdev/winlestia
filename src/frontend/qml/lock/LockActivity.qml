pragma Singleton

import QtQuick

// Quelqu'un est-il devant le verrou ? Commun à tous les écrans : les boucles d'animation ne tournent que si `awake`.
QtObject {
    id: root

    property int delayMs: 30000
    property bool recent: false
    readonly property bool awake: recent && (Bridge.lock.locked ?? false)

    function poke(): void {
        recent = true;
        idle.restart();
    }

    readonly property Timer idle: Timer {
        interval: root.delayMs
        onTriggered: root.recent = false
    }
    readonly property Connections input: Connections {
        target: Bridge
        function onLockActivity(): void {
            root.poke();
        }
    }
}
