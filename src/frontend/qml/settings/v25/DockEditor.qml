import QtQuick
import QtQuick.Layouts
import QtQuick.Shapes
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import "../../DockItems.js" as DockItems

// Réplique du dock : lanceurs, applications, flèche du tiroir et outils ; dessous le réglage du bouton choisi et les boutons à ajouter.
Item {
    id: editor

    // La page : elle lit les deux listes (layout) et les écrit (place, allowed).
    property var owner
    property string selected
    property string dragged
    property var mark: null
    property point pointer
    property string wantFocus

    // Les lanceurs s'affichent dans un ordre fixe, quel que soit l'ordre enregistré.
    readonly property var launchers: DockItems.ORDER.filter(id => DockItems.isLauncher(id) && owner.layout.bar.includes(id))
    readonly property var tools: owner.layout.bar.filter(id => !DockItems.isLauncher(id))
    readonly property var stowed: owner.layout.drawer
    readonly property var unused: DockItems.ORDER.filter(id => !owner.layout.bar.includes(id) && !owner.layout.drawer.includes(id))
    readonly property real gap: Appearance.px(6)
    readonly property real unit: Appearance.px(100) / 100
    // Les cases grandissent avec la largeur, pour que la barre tienne sur une ligne quand c'est possible.
    readonly property real side: {
        const n = Math.max(1, launchers.length + tools.length);
        const room = width - appsSlot.width - Appearance.px(24) - (n + 1) * gap - Appearance.px(22);
        return Math.max(Appearance.px(44), Math.min(Appearance.px(70), Math.floor(room / n)));
    }

    function zoneOf(id: string): string {
        return owner.layout.bar.includes(id) ? "bar" : owner.layout.drawer.includes(id) ? "drawer" : "hidden";
    }

    function about(id: string): string {
        switch (id) {
        case "start":
            return qsTr("Ouvre la liste de tes applications.");
        case "recycle":
            return qsTr("Ouvre la corbeille.");
        case "files":
            return qsTr("Ouvre tes dossiers.");
        case "search":
            return qsTr("Cherche une application ou un fichier.");
        case "autoTile":
            return qsTr("Range les fenêtres toutes seules.");
        case "volume":
            return qsTr("Règle le son et la luminosité.");
        case "network":
            return qsTr("Montre ta connexion et les réseaux.");
        case "settings":
            return qsTr("Ouvre ces réglages.");
        case "power":
            return qsTr("Éteindre, redémarrer ou mettre en veille.");
        case "tray":
            return qsTr("Montre les applications qui tournent en arrière-plan.");
        case "wifi":
            return qsTr("Allume ou coupe le Wi-Fi.");
        case "bluetooth":
            return qsTr("Allume ou coupe le Bluetooth.");
        case "airplane":
            return qsTr("Coupe les connexions sans fil.");
        case "micMute":
            return qsTr("Coupe ou rouvre ton micro.");
        case "keepAwake":
            return qsTr("Empêche le PC de se mettre en veille.");
        case "nightLight":
            return qsTr("Ouvre le réglage Windows de l’éclairage nocturne.");
        case "focus":
            return qsTr("Ouvre le réglage Windows de Ne pas déranger.");
        }
        return "";
    }

    // Nom court, sous l’icône.
    function caption(id: string): string {
        switch (id) {
        case "start":
            return qsTr("Démarrer");
        case "autoTile":
            return qsTr("Rangement");
        case "volume":
            return qsTr("Volume");
        case "power":
            return qsTr("Éteindre");
        case "tray":
            return qsTr("Arrière-plan");
        case "airplane":
            return qsTr("Avion");
        case "micMute":
            return qsTr("Micro");
        case "keepAwake":
            return qsTr("Éveil");
        case "nightLight":
            return qsTr("Nuit");
        case "focus":
            return qsTr("Silence");
        }
        return qsTr(DockItems.label(id));
    }

    function pick(id: string): void {
        selected = id;
    }

    function pickAndChoose(id: string): void {
        selected = id;
        for (let i = 0; i < choices.count; ++i) {
            const b = choices.itemAt(i);
            if (b?.enabled) {
                b.forceActiveFocus(Qt.TabFocusReason);
                return;
            }
        }
    }

    // Les boutons sont recréés après chaque écriture : le focus suit le bouton déplacé.
    function refocus(tile: Item): void {
        if (wantFocus !== tile.itemId)
            return;
        wantFocus = "";
        tile.forceActiveFocus(Qt.TabFocusReason);
    }

    function put(id: string, zone: string, before: string): void {
        if (!owner.allowed(id, zone))
            return;
        if (zone === "hidden" && selected === id)
            selected = "";
        wantFocus = zone === "hidden" ? "" : id;
        owner.place(id, zone, before);
    }

    function step(id: string, delta: int): void {
        const zone = zoneOf(id);
        if (zone === "hidden" || DockItems.isLauncher(id))
            return;
        const list = zone === "bar" ? tools : stowed;
        const at = list.indexOf(id) + delta;
        if (at < 0 || at >= list.length)
            return;
        put(id, zone, delta < 0 ? list[at] : list[at + 1] ?? "");
    }

    function inside(item: Item, x: real, y: real): bool {
        const p = item.mapFromItem(editor, x, y);
        return item.visible && p.x >= 0 && p.y >= 0 && p.x <= item.width && p.y <= item.height;
    }

    // Rang d'insertion dans une rangée qui peut passer à la ligne : { before, x, y } du trait.
    function slot(repeater: var, x: real, y: real): var {
        let last = null;
        for (let i = 0; i < repeater.count; ++i) {
            const t = repeater.itemAt(i);
            const p = t.mapToItem(editor, 0, 0);
            if (y < p.y || (y <= p.y + t.height + gap && x < p.x + t.width / 2))
                return {before: t.itemId, x: p.x - gap / 2, y: p.y};
            last = {before: "", x: p.x + t.width + gap / 2, y: p.y};
        }
        return last;
    }

    // Où tomberait le bouton id lâché en (x, y) : null si l'endroit ne l'accepte pas.
    function target(id: string, x: real, y: real): var {
        const launcher = DockItems.isLauncher(id);
        if (inside(addZone, x, y))
            return owner.allowed(id, "hidden") && zoneOf(id) !== "hidden" ? {zone: "hidden", before: ""} : null;
        if (inside(bubble, x, y)) {
            if (!owner.allowed(id, "drawer"))
                return null;
            const s = slot(drawerTiles, x, y) ?? {before: "",
                x: drawerFlow.mapToItem(editor, 0, 0).x, y: drawerFlow.mapToItem(editor, 0, 0).y};
            return {zone: "drawer", before: s.before, x: s.x, y: s.y};
        }
        if (!inside(bar, x, y))
            return null;
        const apps = appsSlot.mapToItem(editor, 0, 0);
        const left = y < apps.y || (y <= apps.y + appsSlot.height && x < apps.x + appsSlot.width / 2);
        if (launcher !== left)
            return null;
        if (launcher) {
            // Sa place est fixe : le trait montre où il apparaîtra.
            const rank = DockItems.ORDER.indexOf(id);
            for (let i = 0; i < launcherTiles.count; ++i) {
                const t = launcherTiles.itemAt(i);
                if (DockItems.ORDER.indexOf(t.itemId) >= rank) {
                    const p = t.mapToItem(editor, 0, 0);
                    return {zone: "bar", before: "", x: p.x - gap / 2, y: p.y};
                }
            }
            return {zone: "bar", before: "", x: apps.x - gap / 2, y: apps.y};
        }
        const s = slot(toolTiles, x, y) ?? {before: "", x: chevron.mapToItem(editor, 0, 0).x + chevron.width + gap / 2, y: apps.y};
        return {zone: "bar", before: s.before, x: s.x, y: s.y};
    }

    function cancelDrag(): void {
        dragged = "";
        mark = null;
    }

    function drag(id: string, x: real, y: real): void {
        dragged = id;
        pointer = Qt.point(x, y);
        mark = target(id, x, y);
    }

    function drop(id: string, x: real, y: real): void {
        const t = target(id, x, y);
        dragged = "";
        mark = null;
        // Un lanceur déjà affiché n'a pas de rang à changer.
        if (t && !(DockItems.isLauncher(id) && t.zone === zoneOf(id)))
            put(id, t.zone, t.before);
    }

    implicitHeight: column.implicitHeight

    ColumnLayout {
        id: column

        width: parent.width
        spacing: Appearance.px(12)

        Item {
            id: scene

            // Dans une case, « editor » désigne sa propre propriété.
            readonly property var root: editor
            readonly property real barWidth: {
                const n = editor.launchers.length + editor.tools.length + 2;
                const natural = (n - 2) * editor.side + appsSlot.width + chevron.width + (n - 1) * editor.gap + Appearance.px(22);
                return Math.min(width, Math.ceil(natural));
            }
            readonly property real chevronX: bar.x + barFlow.x + chevron.x + chevron.width / 2

            Layout.fillWidth: true
            Layout.preferredHeight: bar.y + bar.height

            Rectangle {
                id: bubble

                objectName: "dockDrawerZone"
                readonly property real natural: Math.max(bubbleLabel.implicitWidth, editor.stowed.length > 0
                    ? editor.stowed.length * (editor.side + editor.gap) - editor.gap : emptyText.implicitWidth + Appearance.px(28))
                    + Appearance.px(24)
                readonly property bool lit: editor.mark?.zone === "drawer"

                width: Math.min(scene.width, Math.ceil(natural))
                height: bubbleColumn.implicitHeight + Appearance.px(18)
                x: Math.max(0, Math.min(scene.width - width, scene.chevronX - width / 2))
                z: 1
                radius: Appearance.px(16)
                color: lit ? Qt.alpha(Colours.palette.m3primary, 0.16) : Colours.surfaceColor
                border.width: lit ? 2 : 1
                border.color: lit ? Colours.palette.m3primary : Colours.palette.m3outlineVariant

                Column {
                    id: bubbleColumn

                    anchors.centerIn: parent
                    width: parent.width - Appearance.px(24)
                    spacing: Appearance.px(6)

                    T {
                        id: bubbleLabel

                        width: parent.width
                        text: qsTr("Tiroir : s’ouvre avec la flèche")
                        size: 12
                        secondary: true
                        horizontalAlignment: Text.AlignHCenter
                    }
                    Flow {
                        id: drawerFlow

                        visible: editor.stowed.length > 0
                        width: Math.min(parent.width, editor.stowed.length * (editor.side + editor.gap) - editor.gap)
                        anchors.horizontalCenter: parent.horizontalCenter
                        spacing: editor.gap

                        Repeater {
                            id: drawerTiles

                            model: editor.stowed

                            DockTile {
                                required property string modelData

                                itemId: modelData
                                zoneName: "drawer"
                                editor: scene.root
                            }
                        }
                    }
                    Item {
                        objectName: "dockDrawerEmpty"
                        visible: editor.stowed.length === 0
                        width: parent.width
                        height: Math.max(editor.side, emptyText.height + Appearance.px(12))

                        Shape {
                            anchors.fill: parent

                            ShapePath {
                                fillColor: "transparent"
                                strokeColor: Colours.palette.m3outline
                                strokeWidth: 1
                                strokeStyle: ShapePath.DashLine

                                PathRectangle {
                                    width: bubbleColumn.width
                                    height: Math.max(editor.side, emptyText.height + Appearance.px(12))
                                    radius: Appearance.px(12)
                                }
                            }
                        }
                        T {
                            id: emptyText

                            anchors.centerIn: parent
                            width: Math.min(implicitWidth, parent.width - Appearance.px(12))
                            text: qsTr("Glisse un bouton ici")
                            size: 12.5
                            secondary: true
                            horizontalAlignment: Text.AlignHCenter
                        }
                    }
                }
            }

            Rectangle {
                x: scene.chevronX - 1
                y: bubble.height
                width: 2
                height: Math.max(0, bar.y + barFlow.y + chevron.y - y)
                z: 1
                color: Colours.palette.m3outlineVariant
            }

            Rectangle {
                id: bar

                objectName: "dockReplicaBar"
                readonly property bool lit: editor.mark?.zone === "bar"

                x: (scene.width - width) / 2
                y: bubble.height + Appearance.px(14)
                width: scene.barWidth
                height: barFlow.height + Appearance.px(20)
                radius: Appearance.px(22)
                color: Colours.surfaceColor
                border.width: lit ? 2 : 1
                border.color: lit ? Colours.palette.m3primary : Colours.palette.m3outlineVariant

                Flow {
                    id: barFlow

                    x: Appearance.px(10)
                    y: Appearance.px(10)
                    width: parent.width - Appearance.px(20)
                    spacing: editor.gap

                    Repeater {
                        id: launcherTiles

                        model: editor.launchers

                        DockTile {
                            required property string modelData

                            itemId: modelData
                            zoneName: "bar"
                            editor: scene.root
                        }
                    }
                    Rectangle {
                        id: appsSlot

                        width: appsText.implicitWidth + Appearance.px(24)
                        height: editor.side
                        radius: Appearance.px(12)
                        color: "transparent"
                        border.width: 1
                        border.color: Qt.alpha(Colours.palette.m3onSurface, 0.18)

                        T {
                            id: appsText

                            anchors.centerIn: parent
                            text: qsTr("Tes applications")
                            size: 12
                            secondary: true
                            wrapMode: Text.NoWrap
                        }
                    }
                    Item {
                        id: chevron

                        width: Appearance.px(24)
                        height: editor.side
                        // La vraie flèche disparaît quand le tiroir est vide.
                        opacity: editor.stowed.length > 0 ? 1 : 0.3

                        I {
                            anchors.centerIn: parent
                            text: "chevron_left"
                            size: editor.side / editor.unit * 0.4
                        }
                    }
                    Repeater {
                        id: toolTiles

                        model: editor.tools

                        DockTile {
                            required property string modelData

                            itemId: modelData
                            zoneName: "bar"
                            editor: scene.root
                        }
                    }
                }
            }
        }

        Rectangle {
            id: settingLine

            objectName: "dockSelection"
            // Seuil et hauteurs fixes : la page ne bouge pas d'un bouton à l'autre.
            readonly property bool wide: width >= Appearance.px(700)

            Layout.alignment: Qt.AlignHCenter
            Layout.preferredWidth: Math.min(column.width, Math.max(scene.barWidth, Appearance.px(760)))
            Layout.preferredHeight: Math.max(Appearance.px(wide ? 92 : 140), details.implicitHeight + Appearance.px(20))
            radius: Appearance.px(16)
            color: Qt.alpha(Colours.palette.m3onSurface, 0.04)
            border.width: 1
            border.color: Colours.palette.m3outlineVariant

            T {
                objectName: "dockSelectionNone"
                visible: editor.selected === ""
                anchors.centerIn: parent
                width: parent.width - Appearance.px(24)
                text: qsTr("Clique sur un bouton pour le régler, ou glisse-le.")
                secondary: true
                horizontalAlignment: Text.AlignHCenter
            }
            GridLayout {
                id: details

                visible: editor.selected !== ""
                x: Appearance.px(14)
                anchors.verticalCenter: parent.verticalCenter
                width: parent.width - Appearance.px(28)
                columns: settingLine.wide ? 2 : 1
                columnSpacing: Appearance.px(14)
                rowSpacing: Appearance.px(8)
                Keys.onEscapePressed: {
                    editor.wantFocus = editor.selected;
                    for (const r of [launcherTiles, toolTiles, drawerTiles])
                        for (let i = 0; i < r.count; ++i)
                            editor.refocus(r.itemAt(i));
                }

                RowLayout {
                    Layout.fillWidth: true
                    spacing: Appearance.px(12)

                    I {
                        text: editor.selected === "tray" ? "expand_less" : editor.selected ? DockItems.icon(editor.selected) : ""
                        size: 26
                    }
                    ColumnLayout {
                        Layout.fillWidth: true
                        spacing: Appearance.px(2)

                        T {
                            objectName: "dockSelectionName"
                            text: editor.selected ? qsTr(DockItems.label(editor.selected)) : ""
                            size: 15
                            bold: true
                        }
                        T {
                            text: editor.about(editor.selected)
                            size: 13
                            secondary: true
                        }
                        T {
                            objectName: "dockSelectionReason"
                            visible: text !== ""
                            text: editor.selected === "settings" ? qsTr("Paramètres reste toujours accessible.")
                                : editor.selected === "tray" ? qsTr("Les applications en arrière-plan restent dans la barre.") : ""
                            size: 12
                            secondary: true
                        }
                    }
                }
                Flow {
                    id: choiceRow

                    // Largeur des trois choix côte à côte, bornée par le cadre.
                    readonly property real natural: {
                        let w = 0;
                        for (let i = 0; i < choices.count; ++i)
                            w += (choices.itemAt(i)?.implicitWidth ?? 0) + spacing;
                        return Math.ceil(w);
                    }

                    Layout.preferredWidth: Math.min(natural, details.width)
                    Layout.alignment: settingLine.wide ? Qt.AlignRight | Qt.AlignVCenter : Qt.AlignLeft
                    spacing: Appearance.px(8)

                    Repeater {
                        id: choices

                        model: DockItems.isLauncher(editor.selected) ? ["bar", "hidden"] : ["bar", "drawer", "hidden"]

                        Btn {
                            required property string modelData

                            objectName: "dockChoice-" + modelData
                            text: modelData === "drawer" ? qsTr("Dans le tiroir") : modelData === "hidden" ? qsTr("Retirer")
                                : DockItems.isLauncher(editor.selected) ? qsTr("Afficher") : qsTr("Toujours visible")
                            enabled: editor.selected !== "" && editor.owner.allowed(editor.selected, modelData)
                            selected: editor.selected !== "" && editor.zoneOf(editor.selected) === modelData
                            Accessible.role: Accessible.RadioButton
                            Accessible.checkable: true
                            Accessible.checked: selected
                            onClicked: if (!selected)
                                editor.put(editor.selected, modelData, "")
                        }
                    }
                }
            }
        }

        Rectangle {
            id: addZone

            objectName: "dockAddZone"
            readonly property bool lit: editor.mark?.zone === "hidden"

            Layout.fillWidth: true
            Layout.preferredHeight: addColumn.implicitHeight + Appearance.px(16)
            Layout.leftMargin: -Appearance.px(8)
            Layout.rightMargin: -Appearance.px(8)
            radius: Appearance.px(16)
            color: lit ? Qt.alpha(Colours.palette.m3primary, 0.16) : "transparent"
            border.width: lit ? 2 : 0
            border.color: Colours.palette.m3primary

            ColumnLayout {
                id: addColumn

                x: Appearance.px(8)
                y: Appearance.px(8)
                width: parent.width - Appearance.px(16)
                spacing: Appearance.px(8)

                T {
                    text: qsTr("À ajouter")
                    size: 14
                    bold: true
                }
                T {
                    objectName: "dockAllUsed"
                    visible: editor.unused.length === 0
                    text: qsTr("Tous les boutons sont dans ton dock.")
                    size: 13
                    secondary: true
                }
                Flow {
                    id: addFlow

                    readonly property int columns: Math.max(1, Math.min(Math.max(3, editor.unused.length),
                        Math.floor((width + spacing) / (Appearance.px(250) + spacing))))

                    Layout.fillWidth: true
                    spacing: Appearance.px(8)

                    Repeater {
                        model: editor.unused

                        Rectangle {
                            id: extra

                            required property string modelData
                            readonly property string itemId: modelData

                            function activate(): void {
                                editor.selected = itemId;
                                editor.put(itemId, "bar", "");
                            }

                            objectName: "dockAdd-" + itemId
                            width: Math.floor((addFlow.width - (addFlow.columns - 1) * addFlow.spacing) / addFlow.columns)
                            height: Math.max(Appearance.px(44), name.implicitHeight + Appearance.px(12))
                            radius: Appearance.px(12)
                            color: Qt.alpha(Colours.palette.m3onSurface, addHover.hovered ? 0.16 : 0.08)
                            opacity: editor.dragged === itemId ? 0.35 : 1
                            activeFocusOnTab: true
                            Accessible.role: Accessible.Button
                            Accessible.name: qsTr("Ajouter : %1").arg(qsTr(DockItems.label(itemId)))
                            Accessible.onPressAction: activate()
                            Keys.onReturnPressed: activate()
                            Keys.onEnterPressed: activate()
                            Keys.onSpacePressed: activate()

                            RowLayout {
                                anchors.fill: parent
                                anchors.leftMargin: Appearance.px(12)
                                anchors.rightMargin: Appearance.px(10)
                                spacing: Appearance.px(8)

                                I {
                                    text: DockItems.icon(extra.itemId)
                                }
                                T {
                                    id: name

                                    text: qsTr(DockItems.label(extra.itemId))
                                    size: 13
                                }
                                I {
                                    text: "add"
                                    color: Colours.palette.m3primary
                                }
                            }
                            HoverHandler {
                                id: addHover
                            }
                            MouseArea {
                                property point start
                                property bool moving: false

                                anchors.fill: parent
                                preventStealing: true
                                cursorShape: Qt.PointingHandCursor
                                onPressed: mouse => {
                                    start = Qt.point(mouse.x, mouse.y);
                                    moving = false;
                                }
                                onPositionChanged: mouse => {
                                    if (!moving && Math.abs(mouse.x - start.x) + Math.abs(mouse.y - start.y) < Appearance.px(8))
                                        return;
                                    moving = true;
                                    const p = mapToItem(editor, mouse.x, mouse.y);
                                    editor.drag(extra.itemId, p.x, p.y);
                                }
                                onReleased: mouse => {
                                    if (!moving) {
                                        extra.activate();
                                        return;
                                    }
                                    const p = mapToItem(editor, mouse.x, mouse.y);
                                    editor.drop(extra.itemId, p.x, p.y);
                                }
                                onCanceled: editor.cancelDrag()
                            }
                            FocusRing {
                                target: extra
                                visible: extra.activeFocus
                            }
                        }
                    }
                }
            }
        }

        T {
            text: qsTr("Au clavier : flèches pour ranger, Suppr pour retirer, Entrée pour choisir.")
            size: 12
            secondary: true
        }
    }

    // Trait d'insertion à l'endroit exact du dépôt.
    Rectangle {
        objectName: "dockInsertMark"
        visible: editor.dragged !== "" && !!editor.mark && editor.mark.zone !== "hidden"
        x: (editor.mark?.x ?? 0) - width / 2
        y: editor.mark?.y ?? 0
        z: 2
        width: Appearance.px(3)
        height: editor.side
        radius: width / 2
        color: Colours.palette.m3primary
    }

    Rectangle {
        visible: editor.dragged !== ""
        x: editor.pointer.x - width / 2
        y: editor.pointer.y - height / 2
        z: 3
        width: editor.side
        height: width
        radius: width * 0.27
        color: Colours.surfaceColor
        border.width: 1
        border.color: Colours.palette.m3primary

        I {
            anchors.centerIn: parent
            size: editor.side / editor.unit * 0.4
            text: editor.dragged === "tray" ? "expand_less" : editor.dragged ? DockItems.icon(editor.dragged) : ""
        }
    }
}
