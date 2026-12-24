import QtQuick
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "DockItems.js" as DockItems

// Bouton personnalisable du dock (barre ou tiroir), identifié par son id du catalogue DockItems.js.
IconButton {
    id: slot

    required property string itemId

    // Un menu du dock (power) doit s'ouvrir ancré sur ce bouton.
    signal menuRequested(string name)

    readonly property string kind: DockItems.kind(itemId)
    readonly property var quick: (Bridge.quick ?? {})[itemId]
    readonly property bool available: kind !== "toggle" || (quick?.available ?? false)
    readonly property bool on: {
        if (itemId === "autoTile")
            return Bridge.settings.autoTile ?? false;
        return kind === "toggle" ? (quick?.on ?? false) : false;
    }
    readonly property string title: qsTr(DockItems.label(itemId))
    readonly property string hint: {
        if (itemId === "autoTile") {
            if (!on)
                return qsTr("Organisation automatique : désactivée");
            return qsTr("Organisation automatique : activée") + "
" + qsTr("Ctrl+Alt+flèches : changer de fenêtre");
        }
        if (kind === "toggle") {
            if (!available)
                return title + " : " + qsTr("indisponible");
            return title + " : " + (on ? qsTr("activé") : qsTr("désactivé"));
        }
        return kind === "shortcut" ? qsTr("%1 : ouvrir les paramètres").arg(title) : "";
    }

    objectName: {
        if (itemId === "autoTile")
            return "dockAutoTile";
        return itemId === "network" ? "dockNetwork" : "dock-" + itemId;
    }
    icon: {
        if (itemId !== "network")
            return DockItems.icon(itemId);
        if (Bridge.networkKind === "ethernet")
            return "lan";
        return Bridge.networkKind === "none" ? "wifi_off" : "wifi";
    }
    type: IconButton.Text
    checked: on
    // Neutre au repos : l'accent est réservé à ce qui est activé.
    inactiveOnColour: Colours.palette.m3onSurface
    color: on ? Colours.palette.m3secondaryContainer : "transparent"
    disabled: !available
    opacity: available ? 1 : 0.38
    // Un raccourci vers les Paramètres n'est pas un interrupteur : ni état coché ni nom qui le laisse croire.
    Accessible.name: itemId === "autoTile" ? qsTr("Organisation automatique") : kind === "shortcut" ? hint : title
    Accessible.checkable: kind === "toggle" || itemId === "autoTile"
    Accessible.checked: on

    Keys.onMenuPressed: if (itemId === "power")
        menuRequested(itemId)

    onClicked: {
        if (itemId === "autoTile")
            Bridge.action("preference", {
                key: "autoTile",
                enabled: !on
            });
        else if (kind === "toggle" || kind === "shortcut")
            Bridge.action("quickToggle", {
                id: itemId
            });
        else if (itemId === "power")
            menuRequested(itemId);
        else if (itemId === "volume" || itemId === "network")
            Bridge.navigate("controls");
        else if (itemId === "settings")
            Bridge.action("settings", {});
    }

    // Repère « ouvre Windows » des boutons qui mènent aux Paramètres.
    MaterialIcon {
        objectName: "dockShortcutMark"
        visible: slot.kind === "shortcut"
        anchors.top: parent.top
        anchors.right: parent.right
        text: "open_in_new"
        font.pointSize: Appearance.font.size.small * 0.8
        color: Colours.palette.m3outline
    }

    HoverHandler {
        id: hover
    }

    ShellToolTip {
        visible: hover.hovered && slot.hint !== ""
        delay: 400
        text: slot.hint
    }
}
