import QtQuick
import qs.components.controls
import qs.config

// StyledSwitch (coche quand actif, croix quand inactif) qui continue de suivre la valeur enregistrée après un basculement de l'utilisateur.
StyledSwitch {
    id: sw

    property bool value: false

    // La ligne de réglage porte déjà le contour et le titre.
    focusRing.visible: false
    accessibleName: {
        let item = parent;
        while (item && item.rowId === undefined)
            item = item.parent;
        return item?.title ?? "";
    }

    Binding {
        target: sw
        property: "checked"
        value: sw.value
    }
}
