pragma Singleton
import QtQuick

QtObject {
    // Une application empaquetée (shell:) ne s'élève pas : pas d'action proposée.
    function canElevate(entry) {
        return entry?.kind === "app" && !String(entry.target ?? "").startsWith("shell:");
    }
    function runAsAdmin(entry) {
        if (!canElevate(entry))
            return false;
        Bridge.closePanel();
        Bridge.action("dockApp", {
            id: entry.id,
            action: "admin"
        });
        return true;
    }
    function openMenu(entry, x, y) {
        const pinned = Array.from(Bridge.taskbarApps ?? []).find(a => a.id === entry.id || a.name === entry.name)?.pinned;
        Bridge.appMenuRequested(Object.assign({}, entry, {
            launcher: true,
            pinned: !!pinned,
            canElevate: canElevate(entry)
        }), x, y);
    }
    function launch(entry) {
        Bridge.executeResult(entry);
    }
}
