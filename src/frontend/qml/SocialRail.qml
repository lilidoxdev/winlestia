// Rail caché au bord droit pour les réseaux sociaux : une instance d'EdgeRail avec un tiroir d'historique.
import QtQuick
import QtQuick.Window
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services

EdgeRail {
    id: rail
    side: "right"
    allowed: Bridge.settings.socialRailVisible ?? true
    title: "Winlestia · " + qsTr("Réseaux sociaux")
    objectName: "socialRail"
    contentW: 54
    chevronW: 28
    panelW: 340
    contentHeight: column.implicitHeight
    readonly property var serverNets: (Bridge.social.networks ?? []).filter(n => n.enabled)
    // Ordre posé au lâcher, en attendant l'écho du backend (évite un retour en arrière visuel) ; vidé dès que le backend le confirme.
    property var pendingOrder: []
    readonly property var networks: pendingOrder.length === 0 ? serverNets : serverNets.slice().sort((a, b) => {
        const ia = pendingOrder.indexOf(a.id), ib = pendingOrder.indexOf(b.id);
        return (ia < 0 ? 1e9 : ia) - (ib < 0 ? 1e9 : ib);
    })
    onServerNetsChanged: {
        if (pendingOrder.length > 0 && serverNets.map(n => n.id).join() === pendingOrder.join())
            pendingOrder = [];
    }
    readonly property bool globalMuted: Bridge.social.muted ?? false
    // Réorganisation par appui long (comme les applications épinglées du dock) : index dans `networks`, décalage visuel animé.
    property string dragId: ""
    property int dragIndex: -1
    property int dropIndex: -1
    property real dragDelta: 0
    readonly property real dragStep: Appearance.px(54) + Appearance.spacing.normal
    // Le pointeur (bridge_pointer) ne masque pas le rail pendant un glissement ni tant que le menu contextuel est ouvert.
    readonly property bool holdOpen: dragId !== "" || menu.visible
    function shift(i) {
        if (dragIndex < 0)
            return 0;
        if (i === dragIndex)
            return dragDelta;
        if (dragIndex < dropIndex && i > dragIndex && i <= dropIndex)
            return -dragStep;
        if (dragIndex > dropIndex && i >= dropIndex && i < dragIndex)
            return dragStep;
        return 0;
    }
    // Modèle figé pendant un glissement : un état poussé par le backend (compteurs) recréerait les délégués et
    // détruirait la zone de pointeur qui tient le glissement (logo bloqué, décalé de la souris).
    // Le Repeater suit une liste d'identifiants mise à jour sur place : un compteur qui change ne recrée aucun logo.
    property var shownNets: []
    property var netById: ({})
    ListModel {
        id: netModel
    }
    function syncNets() {
        if (dragId !== "")
            return;
        const next = networks, map = {};
        for (const n of next)
            map[n.id] = n;
        // Anciennes et nouvelles entrées le temps de retirer les lignes, pour qu'aucun délégué ne lise un réseau absent.
        netById = Object.assign({}, netById, map);
        for (let i = netModel.count - 1; i >= 0; i--)
            if (!map[netModel.get(i).nid])
                netModel.remove(i);
        for (let i = 0; i < next.length; i++) {
            let at = i;
            while (at < netModel.count && netModel.get(at).nid !== next[i].id)
                at++;
            if (at === netModel.count)
                netModel.insert(i, {
                    nid: next[i].id
                });
            else if (at !== i)
                netModel.move(at, i, 1);
        }
        // Lignes en trop (identifiant répété auparavant) : retirées.
        while (netModel.count > next.length)
            netModel.remove(netModel.count - 1);
        netById = map;
        shownNets = next;
    }
    onNetworksChanged: syncNets()
    Component.onCompleted: syncNets()
    function clearDrag() {
        dragId = "";
        dragIndex = -1;
        dropIndex = -1;
        dragDelta = 0;
    }
    function endDrag() {
        clearDrag();
        syncNets();
    }
    function commitMove() {
        const id = dragId, from = dragIndex, to = dropIndex;
        const ids = shownNets.map(n => n.id);
        clearDrag();
        if (to !== from && from >= 0 && to >= 0) {
            ids.splice(from, 1);
            ids.splice(to, 0, id);
            pendingOrder = ids;
            Bridge.action("socialReorder", {
                ids: ids
            });
        }
        syncNets();
    }
    Connections {
        target: rail
        function onShownChanged() {
            if (!rail.shown)
                rail.pendingOrder = [];
        }
    }
    // De gauche à droite : logos | tiroir d'historique | chevron | bande du cadre.
    Item {
        anchors.fill: parent
        transform: Translate {
            x: rail.offset
        }
        ColumnLayout {
            id: column
            x: rail.width - rail.contentBump + Appearance.padding.large
            y: (parent.height - height) / 2
            spacing: Appearance.spacing.normal
            Repeater {
                model: netModel
                Item {
                    id: logo
                    required property string nid
                    required property int index
                    readonly property var modelData: rail.netById[nid] ?? ({
                            id: nid
                        })
                    objectName: "social-" + modelData.id
                    z: rail.dragId === modelData.id ? 10 : 0
                    transform: Translate {
                        y: rail.shift(logo.index)
                        Behavior on y {
                            enabled: !Appearance.reducedEffects && rail.dragId !== logo.modelData.id
                            Anim {
                                duration: Appearance.anim.durations.expressiveFastSpatial
                                easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
                            }
                        }
                    }
                    // Tremblement du logo saisi, seulement pendant le glissement et jamais en effets réduits.
                    SequentialAnimation on rotation {
                        running: !Appearance.reducedMotion && rail.dragId === logo.modelData.id && !Appearance.reducedEffects
                        loops: Animation.Infinite
                        onRunningChanged: if (!running)
                            logo.rotation = 0
                        NumberAnimation {
                            to: -3
                            duration: Appearance.anim.durations.expressiveFastEffects / 2
                        }
                        NumberAnimation {
                            to: 3
                            duration: Appearance.anim.durations.expressiveFastEffects
                        }
                        NumberAnimation {
                            to: 0
                            duration: Appearance.anim.durations.expressiveFastEffects / 2
                        }
                    }
                    readonly property bool muted: rail.globalMuted || (modelData.muted ?? false)
                    readonly property int count: modelData.count ?? 0
                    readonly property bool connected: modelData.connected ?? false
                    Layout.preferredWidth: Appearance.px(54)
                    Layout.preferredHeight: Appearance.px(54)
                    Layout.alignment: Qt.AlignHCenter
                    Image {
                        anchors.fill: parent
                        fillMode: Image.PreserveAspectFit
                        smooth: true
                        asynchronous: true
                        sourceSize.width: 108
                        sourceSize.height: 108
                        opacity: logo.connected && !logo.muted ? 1 : .55
                        scale: press.pressed ? .92 : hover.hovered ? 1.08 : 1
                        Behavior on scale {
                            enabled: !Appearance.reducedEffects
                            Anim {
                                duration: Appearance.anim.durations.expressiveFastEffects
                            }
                        }
                        source: Bridge.localUrl(Bridge.assetRoot + "/social/" + logo.modelData.id + ".svg")
                    }
                    // Clic droit : menu rapide du logo (MouseArea séparée, la couche d'état n'accepte que le clic gauche).
                    MouseArea {
                        objectName: "socialMenuArea-" + logo.modelData.id
                        anchors.fill: parent
                        acceptedButtons: Qt.RightButton
                        onClicked: {
                            const p = logo.mapToGlobal(0, logo.height / 2);
                            menu.openFor(logo.modelData.id, logo.modelData.name, p.x, p.y);
                        }
                    }
                    StateLayer {
                        id: press
                        radius: width / 2
                        preventStealing: true
                        property real startY
                        property bool held: false
                        property real pressY
                        onPressedChanged: if (pressed) {
                            held = false;
                            pressY = mapToGlobal(mouseX, mouseY).y;
                        }
                        function grab(fromY) {
                            held = true;
                            startY = fromY;
                            rail.dragId = logo.modelData.id;
                            rail.dragIndex = logo.index;
                            rail.dropIndex = logo.index;
                            rail.dragDelta = 0;
                        }
                        // Appui long (délai MouseArea par défaut, comme le dock) ou glisser vertical : saisit le logo ; un clic court garde
                        // son action.
                        // Qt annule pressAndHold dès que le pointeur bouge pendant l'attente : le glisser démarre donc aussi au-delà du
                        // seuil.
                        // Le logo suit le pointeur, donc Qt ne voit aucun déplacement local et l'appui long tombe quand même
                        // en plein glisser : ne pas ressaisir (sinon le logo revient à sa place, décalé du pointeur).
                        onPressAndHold: if (rail.dragId === "")
                            grab(mapToGlobal(mouseX, mouseY).y)
                        onPositionChanged: mouse => {
                            if (!pressed)
                                return;
                            if (rail.dragId === "" && Math.abs(mapToGlobal(mouse.x, mouse.y).y - pressY) > Appearance.px(8))
                                grab(pressY);
                            if (rail.dragId !== logo.modelData.id)
                                return;
                            const delta = mapToGlobal(mouse.x, mouse.y).y - startY;
                            rail.dragDelta = delta;
                            rail.dropIndex = Math.max(0, Math.min(rail.shownNets.length - 1,
                                rail.dragIndex + Math.round(delta / rail.dragStep)));
                        }
                        onReleased: if (rail.dragId === logo.modelData.id)
                            rail.commitMove()
                        onCanceled: rail.endDrag()
                        function onClicked() {
                            if (held)
                                return;
                            Bridge.action(logo.connected ? "socialOpen" : "socialLogin", {
                                id: logo.modelData.id
                            });
                            rail.shown = false;
                        }
                    }
                    HoverHandler {
                        id: hover
                    }
                    ShellToolTip {
                        visible: hover.hovered && rail.dragId === "" && !menu.visible
                        text: logo.modelData.name
                        delay: 500
                    }
                    // Compteur de non lus : en haut à gauche, masqué à 0, apparition en zoom.
                    Rectangle {
                        objectName: "badge-" + logo.modelData.id
                        property string label: logo.count > 99 ? "99+" : String(logo.count)
                        x: -4
                        y: -8
                        height: Appearance.px(22)
                        width: Math.max(22, badgeText.implicitWidth + 10)
                        radius: Appearance.rounding.full
                        color: Colours.palette.m3error
                        scale: logo.connected && logo.count > 0 ? 1 : 0
                        visible: scale > .01
                        transformOrigin: Item.Center
                        Behavior on scale {
                            enabled: !Appearance.reducedEffects
                            Anim {
                                duration: Appearance.anim.durations.small
                                easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
                            }
                        }
                        StyledText {
                            id: badgeText
                            objectName: "badgeText-" + logo.modelData.id
                            anchors.centerIn: parent
                            text: parent.label
                            color: Colours.palette.m3onError
                            font.pointSize: Appearance.font.size.small
                            font.bold: true
                        }
                    }
                    // Indicateur de sourdine : petite cloche barrée, en bas à droite.
                    Rectangle {
                        objectName: "muted-" + logo.modelData.id
                        visible: logo.muted || !logo.connected
                        width: Appearance.px(20)
                        height: Appearance.px(20)
                        radius: Appearance.rounding.full
                        x: logo.width - width + 4
                        y: logo.height - height + 4
                        color: Colours.palette.m3surfaceContainerHighest
                        border.width: 1
                        border.color: Colours.palette.m3outlineVariant
                        MaterialIcon {
                            anchors.centerIn: parent
                            text: logo.muted ? "notifications_off" : "link_off"
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3onSurfaceVariant
                        }
                    }
                }
            }
            Rectangle {
                visible: rail.networks.length > 0
                Layout.alignment: Qt.AlignHCenter
                implicitWidth: Appearance.px(34)
                implicitHeight: 1
                color: Colours.palette.m3outlineVariant
            }
            IconButton {
                objectName: "socialGear"
                Layout.alignment: Qt.AlignHCenter
                icon: "settings"
                type: IconButton.Text
                inactiveOnColour: Colours.palette.m3onSurfaceVariant
                onClicked: {
                    Bridge.action("settings", {
                        section: "social"
                    });
                    rail.shown = false;
                }
            }
        }
    }
    // Chevron : à droite de la colonne de logos (côté cadre), ouvre/ferme le tiroir d'historique.
    Item {
        id: chevron
        objectName: "socialChevron"
        width: rail.chevronW
        height: Appearance.px(56)
        y: (parent.height - height) / 2
        x: rail.width - width + rail.offset
        StateLayer {
            radius: Appearance.rounding.small
            function onClicked() {
                rail.expanded = !rail.expanded;
            }
        }
        MaterialIcon {
            anchors.centerIn: parent
            text: rail.expanded ? "chevron_right" : "chevron_left"
            font.pointSize: Appearance.font.size.title
            color: Colours.palette.m3onSurfaceVariant
        }
    }
    // Tiroir d'historique entre logos et chevron : conteneur rogné, contenu de taille fixe, en fondu une fois la bosse presque ouverte.
    Item {
        id: drawerClip
        objectName: "socialDrawer"
        clip: true
        readonly property real leftEdge: column.x + 54 + Appearance.padding.large
        x: leftEdge + rail.offset
        width: Math.max(0, chevron.x - rail.offset - Appearance.padding.small - leftEdge)
        y: (parent.height - rail.bumpHeight) / 2 + rail.fillet + Appearance.padding.large
        height: Math.max(0, rail.bumpHeight - 2 * (rail.fillet + Appearance.padding.large))
        opacity: Appearance.reducedEffects ? (rail.expanded ? 1 : 0) : Math.max(0, Math.min(1, (rail.reveal - .55) / .45))
        Loader {
            id: drawer
            active: rail.expanded || rail.reveal > .01
            anchors.right: parent.right
            anchors.top: parent.top
            width: rail.panelW - 2 * Appearance.padding.large
            height: rail.fullHeight - 2 * (rail.fillet + Appearance.padding.large)
            sourceComponent: historyPanel
        }
    }
    Component {
        id: historyPanel
        ColumnLayout {
            id: panel
            objectName: "socialHistory"
            spacing: Appearance.spacing.small
            property real nowMs: Date.now()
            ListModel {
                id: hist
            }
            function sync(list) {
                list = list ?? [];
                if (list.length === 0) {
                    hist.clear();
                    return;
                }
                const seqs = {};
                for (const e of list)
                    seqs[e.seq] = true;
                for (let i = hist.count - 1; i >= 0; i--)
                    if (!seqs[hist.get(i).seq])
                        hist.remove(i);
                // Un même seq peut revenir modifié (count -> notif) : mise à jour sur place.
                const index = {};
                for (let i = 0; i < hist.count; i++)
                    index[hist.get(i).seq] = i;
                for (const e of list) {
                    const i = index[e.seq];
                    if (i === undefined)
                        continue;
                    const cur = hist.get(i);
                    if (cur.title !== (e.title ?? "") || cur.body !== (e.body ?? "") || cur.kind !== (e.kind ?? "") || cur.net !== (e.net
                        ?? "") || cur.at !== (e.at ?? 0))
                        hist.set(i, {
                            net: e.net ?? "",
                            title: e.title ?? "",
                            body: e.body ?? "",
                            kind: e.kind ?? "",
                            at: e.at ?? 0,
                            day: panel.dayKey(e.at ?? 0)
                        });
                }
                const have = hist.count > 0 ? hist.get(0).seq : -1;
                let n = 0;
                for (const e of list)
                    if (e.seq > have)
                        hist.insert(n++, {
                            seq: e.seq,
                            net: e.net ?? "",
                            title: e.title ?? "",
                            body: e.body ?? "",
                            kind: e.kind ?? "",
                            at: e.at ?? 0,
                            day: panel.dayKey(e.at ?? 0)
                        });
                if (hist.count === 0)
                    for (const e of list)
                        hist.append({
                            seq: e.seq,
                            net: e.net ?? "",
                            title: e.title ?? "",
                            body: e.body ?? "",
                            kind: e.kind ?? "",
                            at: e.at ?? 0,
                            day: panel.dayKey(e.at ?? 0)
                        });
            }
            // Clé de jour local (tri des sections) et libellé : Aujourd’hui, Hier, sinon date courte.
            function dayKey(at) {
                return Qt.formatDate(new Date(at), "yyyy-MM-dd");
            }
            function dayLabel(key) {
                const today = new Date(panel.nowMs);
                if (key === panel.dayKey(today.getTime()))
                    return qsTr("Aujourd’hui");
                if (key === panel.dayKey(new Date(today.getFullYear(), today.getMonth(), today.getDate() - 1).getTime()))
                    return qsTr("Hier");
                const d = new Date(key + "T00:00:00");
                return Time.formatDate(d, d.getFullYear() === today.getFullYear() ? "d MMM" : "d MMM yyyy");
            }
            function rel(at) {
                const d = panel.nowMs - at;
                if (d < 60000)
                    return qsTr("à l’instant");
                if (d < 3600000)
                    return qsTr("il y a %1 min").arg(Math.floor(d / 60000));
                return Qt.formatDateTime(new Date(at), "HH:mm");
            }
            Component.onCompleted: sync(Bridge.social.history)
            Connections {
                target: Bridge
                function onSocialChanged() {
                    panel.sync(Bridge.social.history);
                }
            }
            // Rafraîchissement du temps relatif : seulement si le tiroir existe et que le rail est à l'écran.
            Timer {
                interval: 60000
                repeat: true
                running: rail.visible && rail.expanded
                onTriggered: panel.nowMs = Date.now()
            }
            onVisibleChanged: nowMs = Date.now()
            RowLayout {
                Layout.fillWidth: true
                StyledText {
                    Layout.fillWidth: true
                    text: qsTr("Historique")
                    font.pointSize: Appearance.font.size.larger
                    font.bold: true
                }
                IconButton {
                    objectName: "socialHistoryClear"
                    icon: "delete_sweep"
                    type: IconButton.Text
                    onClicked: Bridge.action("socialHistoryClear", {})
                }
            }
            StyledText {
                objectName: "socialHistoryEmpty"
                visible: hist.count === 0
                Layout.fillWidth: true
                Layout.topMargin: Appearance.padding.large
                wrapMode: Text.WordWrap
                horizontalAlignment: Text.AlignHCenter
                text: qsTr("Aucune notification depuis l’ouverture de session")
                color: Colours.palette.m3outlineText
                font.pointSize: Appearance.font.size.small
            }
            ListView {
                id: list
                objectName: "socialHistoryList"
                Layout.fillWidth: true
                Layout.fillHeight: true
                clip: true
                spacing: Appearance.spacing.small
                boundsBehavior: Flickable.StopAtBounds
                model: hist
                section.property: "day"
                section.criteria: ViewSection.FullString
                section.delegate: Item {
                    required property string section
                    width: list.width
                    implicitHeight: dayText.implicitHeight + Appearance.padding.smaller
                    height: implicitHeight
                    StyledText {
                        id: dayText
                        anchors.left: parent.left
                        anchors.leftMargin: Appearance.padding.smaller
                        anchors.bottom: parent.bottom
                        text: panel.dayLabel(parent.section)
                        color: Colours.palette.m3onSurfaceVariant
                        font.pointSize: Appearance.font.size.small
                    }
                }
                delegate: Item {
                    id: entry
                    required property int index
                    required property int seq
                    required property string net
                    required property string title
                    required property string body
                    required property real at
                    objectName: "history-" + index
                    width: ListView.view.width
                    implicitHeight: row.implicitHeight + 2 * Appearance.padding.smaller
                    height: implicitHeight
                    HoverHandler {
                        id: rowHover
                    }
                    StateLayer {
                        radius: Appearance.rounding.normal
                        acceptedButtons: Qt.LeftButton | Qt.MiddleButton
                        function onClicked(mouse) {
                            // Clic milieu : retire la ligne ; clic gauche : ouvre le réseau.
                            if (mouse && mouse.button === Qt.MiddleButton) {
                                Bridge.action("socialHistoryRemove", {
                                    seq: entry.seq
                                });
                                return;
                            }
                            Bridge.action("socialOpen", {
                                id: entry.net
                            });
                            rail.expanded = false;
                            rail.shown = false;
                        }
                    }
                    RowLayout {
                        id: row
                        anchors.fill: parent
                        anchors.margins: Appearance.padding.smaller
                        spacing: Appearance.spacing.small
                        Image {
                            Layout.preferredWidth: Appearance.px(24)
                            Layout.preferredHeight: Appearance.px(24)
                            Layout.alignment: Qt.AlignTop
                            sourceSize.width: 48
                            sourceSize.height: 48
                            fillMode: Image.PreserveAspectFit
                            asynchronous: true
                            source: Bridge.localUrl(Bridge.assetRoot + "/social/" + entry.net + ".svg")
                        }
                        ColumnLayout {
                            Layout.fillWidth: true
                            spacing: 0
                            StyledText {
                                Layout.fillWidth: true
                                text: entry.title
                                font.bold: true
                                elide: Text.ElideRight
                                font.pointSize: Appearance.font.size.small
                            }
                            StyledText {
                                Layout.fillWidth: true
                                visible: entry.body !== ""
                                text: entry.body
                                wrapMode: Text.WordWrap
                                maximumLineCount: 2
                                elide: Text.ElideRight
                                color: Colours.palette.m3onSurfaceVariant
                                font.pointSize: Appearance.font.size.small
                            }
                        }
                        // Heure à droite ; au survol, elle laisse la place à la croix de retrait (largeur fixe : rien ne bouge).
                        Item {
                            Layout.alignment: Qt.AlignTop
                            implicitWidth: Math.max(timeText.implicitWidth, dismiss.implicitWidth)
                            implicitHeight: timeText.implicitHeight
                            StyledText {
                                id: timeText
                                anchors.right: parent.right
                                visible: !rowHover.hovered
                                text: panel.rel(entry.at)
                                color: Colours.palette.m3outlineText
                                font.pointSize: Appearance.font.size.small
                            }
                            IconButton {
                                id: dismiss
                                objectName: "socialHistoryRemove-" + entry.index
                                anchors.right: parent.right
                                anchors.verticalCenter: parent.verticalCenter
                                visible: rowHover.hovered
                                icon: "close"
                                type: IconButton.Text
                                padding: Appearance.padding.small / 4
                                onClicked: Bridge.action("socialHistoryRemove", {
                                    seq: entry.seq
                                })
                            }
                        }
                    }
                }
            }
        }
    }
    // Menu rapide d'un logo (clic droit) : même fenêtre et mêmes lignes que le menu des favoris.
    Window {
        id: menu
        objectName: "socialMenu"
        title: "Winlestia · Menu des réseaux"
        transientParent: null
        flags: Qt.Tool | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint
        color: "transparent"
        width: Appearance.px(310)
        height: body.implicitHeight + 2 * Appearance.px(8)
        property string entryId: ""
        property string entryTitle: ""
        property real anchorX: 0
        property real anchorY: 0
        readonly property var entries: [
            {
                key: "new",
                icon: "open_in_new",
                label: qsTr("Nouvelle fenêtre")
            },
            {
                key: "closeAll",
                icon: "close",
                label: qsTr("Fermer toutes les fenêtres")
            },
            {
                key: "hide",
                icon: "visibility_off",
                label: qsTr("Masquer l’icône")
            }
        ]
        function openFor(id, title, px, py) {
            entryId = id;
            entryTitle = title;
            anchorX = px;
            anchorY = py;
            place();
            visible = true;
            Qt.callLater(menu.requestActivate);
        }
        // À gauche du logo (le rail est au bord droit), gardé dans l'écran.
        function place() {
            x = Math.max(Bridge.screenX + 8, Math.min(anchorX - width - 8, Bridge.screenX + Bridge.screenWidth - width - 8));
            y = Math.max(Bridge.screenY + 8, Math.min(anchorY - height / 2, Bridge.screenY + Bridge.screenHeight - height - 8));
        }
        function run(key) {
            if (key === "new")
                Bridge.action("socialNewWindow", {
                    id: entryId
                });
            else if (key === "closeAll")
                Bridge.action("socialCloseWindows", {
                    id: entryId
                });
            else if (key === "hide")
                Bridge.action("socialEnable", {
                    id: entryId,
                    enabled: false
                });
            visible = false;
        }
        onHeightChanged: if (visible)
            place()
        property bool wasActive: false
        onActiveChanged: {
            if (active)
                wasActive = true;
            else if (visible) {
                // Perte de focus (clic ailleurs, Alt-Tab) : le menu se ferme, donc holdOpen retombe.
                wasActive = false;
                visible = false;
            }
        }
        onVisibleChanged: if (!visible)
            wasActive = false
        Timer {
            objectName: "socialMenuOutside"
            interval: 100
            repeat: true
            running: menu.visible && !Bridge.preview
            onTriggered: if (Bridge.menuOutsideClick(menu.x, menu.y, menu.width, menu.height))
                menu.visible = false
        }
        Shortcut {
            sequence: "Escape"
            enabled: menu.visible
            onActivated: menu.visible = false
        }
        GlassSurface {
            anchors.fill: parent
            radius: Appearance.rounding.large
            level: "menu"   // teinte la plus dense, sans ombre (coupée net au bord de la fenêtre)
            Column {
                id: body
                x: Appearance.px(8)
                y: x
                width: menu.width - 2 * x
                spacing: Appearance.px(2)
                StyledText {
                    width: parent.width - 2 * x
                    x: Appearance.padding.normal
                    text: menu.entryTitle
                    font.pointSize: Appearance.font.size.normal
                    font.weight: Font.Medium
                    elide: Text.ElideRight
                    topPadding: Appearance.padding.smaller
                    bottomPadding: Appearance.padding.smaller
                }
                Item {
                    width: parent.width
                    height: Appearance.px(9)
                    Rectangle {
                        anchors.verticalCenter: parent.verticalCenter
                        x: Appearance.padding.smaller
                        width: parent.width - 2 * x
                        height: 1
                        color: Qt.alpha(Colours.palette.m3onSurface, .12)
                    }
                }
                Repeater {
                    model: menu.visible ? menu.entries : []
                    StyledRect {
                        id: entry
                        required property var modelData
                        objectName: "socialMenu-" + modelData.key
                        width: body.width
                        height: Appearance.px(34)
                        radius: Appearance.rounding.large - Appearance.px(8)
                        color: "transparent"
                        StateLayer {
                            function onClicked() {
                                menu.run(entry.modelData.key);
                            }
                        }
                        RowLayout {
                            anchors.fill: parent
                            anchors.leftMargin: Appearance.padding.normal
                            anchors.rightMargin: Appearance.padding.smaller
                            spacing: Appearance.spacing.smaller
                            MaterialIcon {
                                text: entry.modelData.icon
                                font.pointSize: Appearance.font.size.large
                                color: entry.modelData.key === "closeAll"
                                    ? Qt.tint(Colours.palette.m3error, Qt.alpha(Colours.palette.m3onSurface, .4))
                                    : Colours.palette.m3onSurfaceVariant
                            }
                            StyledText {
                                Layout.fillWidth: true
                                text: entry.modelData.label
                                font.pointSize: Appearance.font.size.small
                                color: entry.modelData.key === "closeAll"
                                    ? Qt.tint(Colours.palette.m3error, Qt.alpha(Colours.palette.m3onSurface, .4))
                                    : Colours.palette.m3onSurface
                                elide: Text.ElideRight
                            }
                        }
                    }
                }
            }
        }
    }
    Connections {
        target: Bridge
        function onShellEvent(event) {
            if (event === "socialPeek")
                rail.shown = true;
            else if (event === "socialHide" && !rail.holdOpen)
                rail.shown = false;
        }
    }
}
