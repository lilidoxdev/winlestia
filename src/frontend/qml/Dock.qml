// Adaptateur Windows de la fenêtre du bas, réutilisant StateLayer, la typographie, les contrôles et les courbes de Caelestia.
import QtQuick
import QtQuick.Window
import QtQuick.Shapes
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "DockItems.js" as DockItems

Window {
    id: dock
    // Une Window transitoire est différée tant que son tableau de bord propriétaire est masqué sous Windows.
    transientParent: null
    title: "Panneaux · Dock Caelestia"
    color: "transparent"
    flags: (Bridge.preview ? Qt.Window
        : Qt.Tool) | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint | (Bridge.dockPeek ? 0 : Qt.WindowDoesNotAcceptFocus)
    property var dockItems: Bridge.taskbarApps
    property string dragId: ""
    property int dragIndex: -1
    property int dropIndex: -1
    property real dragDelta: 0
    property int pinnedCount: dockItems.filter(a => a.pinned).length
    // Listes barre/tiroir : la clé texte évite de reconstruire les Repeater quand Bridge.settings change sans toucher au dock.
    readonly property string layoutKey: JSON.stringify(DockItems.normalize(Bridge.settings.dockBar, Bridge.settings.dockDrawer))
    readonly property var layoutLists: JSON.parse(layoutKey)
    readonly property var barTools: layoutLists.bar.filter(id => !DockItems.isLauncher(id))
    function launcherShown(id) {
        return layoutLists.bar.indexOf(id) >= 0;
    }
    function visualIndex(i) {
        if (dragIndex < 0)
            return i;
        if (i === dragIndex)
            return dropIndex;
        if (dragIndex < dropIndex && i > dragIndex && i <= dropIndex)
            return i - 1;
        if (dragIndex > dropIndex && i >= dropIndex && i < dragIndex)
            return i + 1;
        return i;
    }
    function commitMove() {
        let id = dragId, to = dropIndex, list = dockItems.slice();
        let item = list.splice(dragIndex, 1)[0];
        list.splice(to, 0, item);
        Bridge.action("dockApp", {
            id: id,
            action: "reorder",
            index: to
        });
        dragId = "";
        dragIndex = -1;
        dropIndex = -1;
        dragDelta = 0;
        dockItems = list;
    }
    property bool menuOpen: dockMenu.visible
    // Aperçus de fenêtres (bulle native dans le backend) : demandés après un délai de survol, jamais pendant masqué / glissement / menu /
    // déplacement.
    property string previewId: ""
    readonly property bool previewAllowed: shown && offset === 0 && !menuOpen && dragId === "" && (Bridge.settings.dockVisible
        ?? Bridge.taskbarEnabled)
    function previewRequest(item, cursor) {
        if (!previewAllowed || item.modelData.count < 1 || item.modelData.hwnd <= 0)
            return;
        previewEndTimer.stop();
        const c = item.mapToGlobal(item.width / 2, 0), p = item.mapToGlobal(cursor.x, cursor.y);
        previewId = item.modelData.id;
        Bridge.action("dockPreview", {
            id: previewId,
            x: c.x,
            y: dock.y,
            cx: p.x,
            cy: p.y,
            dpr: dock.screen ? dock.screen.devicePixelRatio : 1
        });
    }
    function previewLeave() {
        if (previewId !== "")
            previewEndTimer.restart();
    }
    function previewClose() {
        previewEndTimer.stop();
        if (previewId !== "") {
            previewId = "";
            Bridge.action("dockPreviewEnd", {
                now: true
            });
        }
    }
    Timer {
        id: previewEndTimer
        interval: 200
        repeat: false
        onTriggered: {
            if (dock.previewId !== "") {
                dock.previewId = "";
                Bridge.action("dockPreviewEnd", {});
            }
        }
    }
    onShownChanged: {
        if (!shown) {
            hiding = reduced ? fade > 0.01 : offset < height - 1;
            previewClose();
        }
        syncShown();
    }
    onMenuOpenChanged: if (menuOpen)
        previewClose()
    DockMenu {
        id: dockMenu
    }
    function showMenu(kind, data, item) {
        const point = item.mapToGlobal(item.width / 2, 0);
        dockMenu.openAt(kind, data, point.x, dock.y + dock.offset);
    }
    property bool shown: Bridge.preview
    // Barre fixe (dockAutoHide désactivé) : pleine largeur, jamais masquée, réserve le bord bas (appbar côté backend).
    // En plein écran elle redevient le dock flottant révélé à la demande.
    readonly property bool pinned: Bridge.dockStatic && !Bridge.screenFullscreen && !Bridge.dockQuiet
    onPinnedChanged: {
        if (pinned)
            shown = true;
        syncShown();
        reportBar();
    }
    function reportBar() {
        // Barre fixe posée au ras du bord d'écran (recouvre la bande du cadre) : réservation = hauteur visible exacte.
        Bridge.reportDockBar(pinned ? height : 0);
    }
    // Effets allégés : pas de glissement, juste un court fondu d'opacité (le décalage reste 0, donc le contour ne bouge pas non plus).
    property bool reduced: Appearance.reducedEffects
    property real fade: shown || pinned ? 1 : 0
    Behavior on fade {
        enabled: dock.reduced
        Anim {
            duration: Appearance.anim.durations.expressiveFastEffects
            easing.bezierCurve: Appearance.anim.curves.expressiveFastEffects
        }
    }
    property real offset: reduced || shown || pinned ? 0 : height
    // Les icônes disparaissent dès qu'elles passent sous la ligne de contour au lieu de se dessiner sur la bande du bord d'écran.
    readonly property real contentOpacity: reduced ? fade : Math.max(0, Math.min(1, 1 - offset / (height * 0.6)))
    // Vrai seulement pendant une transition de masquage lancée depuis un dock visible : basculer reducedEffects
    // dock masqué anime décalage/fondu mais ne doit jamais afficher la fenêtre.
    property bool hiding: false
    // shownCore n'est écrit que par syncShown(), donc le résultat ne dépend pas de l'ordre de réévaluation des liaisons par QML.
    property bool shownCore: false
    function syncShown() {
        shownCore = shown || pinned || (hiding && (reduced ? fade > 0.01 : offset < height - 1));
    }
    onOffsetChanged: {
        Bridge.updateSurfaces();
        if (offset >= height - 1)
            hiding = false;
        syncShown();
    }
    onFadeChanged: {
        if (reduced && fade <= 0.01)
            hiding = false;
        syncShown();
    }
    onReducedChanged: {
        hiding = false;
        syncShown();
    }
    Component.onCompleted: {
        syncShown();
        reportBar();
    }
    property real customWidth: Bridge.settings.dockWidth ?? 0
    // Largeur voulue = contenu réel (icônes épinglées + en cours incluses) ; plafonnée à l'écran, la liste d'applis défile alors.
    readonly property real sideMargins: 2 * (Bridge.frameEnabled && !Bridge.screenFullscreen ? 34 : Appearance.spacing.large)
    readonly property real wantedWidth: Math.max(customWidth > 0 ? Math.max(Appearance.px(560), customWidth) : Appearance.px(560), dockRow.implicitWidth + sideMargins)
    width: pinned ? Bridge.screenWidth : Math.min(Bridge.screenWidth - 24, wantedWidth)
    Behavior on width {
        enabled: dock.visible && !Appearance.reducedEffects && !dock.pinned
        Anim {
            duration: Appearance.anim.durations.expressiveFastSpatial
            easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
        }
    }
    // Échelle utilisateur (75..150 %, 100 = taille d'origine) : hauteur, tuiles, icônes et repères suivent ; la géométrie qui en dépend
    // (masque du contour, zone de survol, obstacles de la Pilule, menus) lit la hauteur vivante de la fenêtre.
    readonly property real dockScale: Math.max(75, Math.min(150, Bridge.settings.dockScale ?? 100)) / 100
    function sz(value) {
        return Math.max(1, Math.round(Appearance.px(value) * dockScale));
    }
    height: pinned ? sz(48) : sz(68)
    onHeightChanged: {
        Bridge.updateSurfaces();
        reportBar();
    }
    x: Bridge.screenX + (Bridge.screenWidth - width) / 2
    y: Bridge.screenY + Bridge.screenHeight - height - (pinned ? 0 : Bridge.screenFullscreen ? 12 : Math.max(0, Config.border.thickness))
    visible: (Bridge.settings.dockVisible ?? Bridge.taskbarEnabled) && shownCore && ((!Bridge.screenFullscreen && !Bridge.dockQuiet) || Bridge.dockPeek)
    // Révélation en plein écran (Win seul) : le dock prend l'activation ; la perdre (retour au jeu) referme la révélation.
    // Activation différée : les flags (WindowDoesNotAcceptFocus) sont appliqués avant ; un activeChanged(false) avant la première activation est ignoré.
    property bool peekWasActive: false
    function peekActivate() {
        Qt.callLater(() => {
            if (dock.visible && Bridge.dockPeek) {
                dock.requestActivate();
                // requestActivate seul est refusé par Windows face au jeu (focus interne seulement, souris gardée par le jeu) :
                // premier plan forcé, comme la palette.
                Bridge.focusLockWindow(dock);
                peekRetry.restart();
            }
        });
    }
    onVisibleChanged: if (visible && Bridge.dockPeek) peekActivate()
    onActiveChanged: if (active) {
        peekWasActive = true;
        peekGrace.stop();
    }
    // La révélation se termine quand le shell entier perd l'activation (retour au jeu) : passer du dock à son menu ou à un
    // panneau du haut (tableau de bord, médias, palette) la garde.
    Connections {
        target: Qt.application
        function onStateChanged() {
            if (Qt.application.state !== Qt.ApplicationActive && Bridge.dockPeek && dock.peekWasActive)
                Bridge.dockPeekEnd();
        }
    }
    // Bridge.dockPeek notifie via frameChanged : on suit sa valeur côté QML.
    readonly property bool peekOn: Bridge.dockPeek
    onPeekOnChanged: {
        dock.peekWasActive = dock.active && peekOn;
        if (peekOn && dock.visible)
            dock.peekActivate();
        else if (!peekOn) {
            peekRetry.stop();
            peekGrace.stop();
        }
    }
    // Windows refuse souvent la première activation face à un jeu : un seul nouvel essai 150 ms plus tard.
    Timer {
        id: peekRetry
        interval: 150
        repeat: false
        onTriggered: {
            if (!Bridge.dockPeek || dock.peekWasActive || !dock.visible)
                return;
            dock.requestActivate();
            Bridge.focusLockWindow(dock);
            peekGrace.restart();
        }
    }
    // Filet, armé après le nouvel essai : si l'activation reste refusée, la révélation ne reste pas bloquée, mais le dock
    // demeure assez longtemps visible pour être utilisé.
    Timer {
        id: peekGrace
        interval: 3000
        repeat: false
        onTriggered: if (Bridge.dockPeek && !dock.peekWasActive) Bridge.dockPeekEnd()
    }
    Behavior on offset {
        Anim {
            duration: Appearance.anim.durations.expressiveFastSpatial
            easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
        }
    }
    // Boîte de rognage fixe (jamais translatée) = bornes du contour du dock ; seul le contenu à l'intérieur glisse.
    Item {
        objectName: "dockClip"
        anchors.fill: parent
        clip: true
        Item {
            objectName: "dockContent"
            anchors.fill: parent
            opacity: dock.contentOpacity
            transform: Translate {
                y: dock.offset
            }
            RowLayout {
                id: dockRow
                anchors.fill: parent
                anchors.topMargin: dock.pinned ? 0 : Appearance.padding.smaller
                anchors.bottomMargin: dock.pinned ? 0 : Appearance.padding.smaller
                anchors.leftMargin: Bridge.frameEnabled && !Bridge.screenFullscreen ? 34 : Appearance.spacing.large
                anchors.rightMargin: Bridge.frameEnabled && !Bridge.screenFullscreen ? 34 : Appearance.spacing.large
                spacing: Appearance.padding.small
                Item {
                    objectName: "dockStart"
                    visible: dock.launcherShown("start")
                    implicitWidth: dock.sz(40)
                    implicitHeight: dock.sz(40)
                    StateLayer {
                        radius: Appearance.rounding.large
                        function onClicked() {
                            Bridge.openTab(3);
                        }
                    }
                    MouseArea {
                        anchors.fill: parent
                        acceptedButtons: Qt.RightButton
                        onClicked: dock.showMenu("system", {}, parent)
                    }
                    Grid {
                        anchors.centerIn: parent
                        columns: 2
                        spacing: dock.sz(2)
                        Repeater {
                            model: 4
                            Rectangle {
                                width: dock.sz(8)
                                height: dock.sz(8)
                                color: Colours.palette.m3primary
                                radius: Appearance.rounding.tiny / 8
                            }
                        }
                    }
                }
                IconButton {
                    objectName: "dockRecycle"
                    visible: dock.launcherShown("recycle")
                    icon: "delete"
                    type: IconButton.Text
                    onClicked: Bridge.action("emptyRecycleBin", {})
                }
                IconButton {
                    objectName: "dockFiles"
                    visible: dock.launcherShown("files")
                    icon: "folder"
                    type: IconButton.Text
                    Accessible.name: qsTr("Files")
                    onClicked: Bridge.action("openFiles", {})
                }
                IconButton {
                    objectName: "dockSearch"
                    visible: dock.launcherShown("search")
                    icon: "search"
                    type: IconButton.Text
                    onClicked: Bridge.action("palette", {})
                }
                Rectangle {
                    visible: dock.launcherShown("start")
                        || dock.launcherShown("recycle")
                        || dock.launcherShown("files")
                        || dock.launcherShown("search")
                    implicitWidth: 1
                    implicitHeight: dock.sz(23)
                    color: Colours.palette.m3outlineVariant
                    Layout.leftMargin: Appearance.padding.smaller
                    Layout.rightMargin: Appearance.padding.smaller
                }
                Flickable {
                    Layout.fillWidth: true
                    implicitWidth: appsRow.width
                    // Barre pleine largeur : les applications sont centrées dans l'espace libre (le tiroir/zone système reste à droite).
                    leftMargin: dock.pinned ? Math.max(0, (width - appsRow.width) / 2) : 0
                    implicitHeight: dock.sz(44)
                    contentWidth: appsRow.width
                    clip: true
                    boundsBehavior: Flickable.StopAtBounds
                    // Molette : défilement horizontal quand la liste dépasse l'écran.
                    WheelHandler {
                        enabled: parent.contentWidth > parent.width
                        acceptedDevices: PointerDevice.Mouse | PointerDevice.TouchPad
                        onWheel: event => {
                            const f = parent;
                            const d = event.angleDelta.y !== 0 ? event.angleDelta.y : event.angleDelta.x;
                            f.contentX = Math.max(0, Math.min(f.contentWidth - f.width, f.contentX - d));
                        }
                    }
                    Item {
                        id: appsRow
                        width: dock.dockItems.length * dock.sz(46) + (dock.pinnedCount > 0 ? dock.sz(14) : 0)
                        height: dock.sz(44)
                        Repeater {
                            model: dock.dockItems
                            StyledRect {
                                id: app
                                required property var modelData
                                required property int index
                                objectName: "dock-app-" + modelData.id
                                width: dock.sz(42)
                                height: dock.sz(42)
                                radius: Appearance.rounding.normal
                                x: dock.visualIndex(index) * dock.sz(46) + (index >= dock.pinnedCount && dock.pinnedCount > 0 ? dock.sz(14) : 0)
                                z: dock.dragId === modelData.id ? 10 : 0
                                Behavior on x {
                                    Anim {
                                        duration: Appearance.anim.durations.expressiveFastEffects
                                        easing.bezierCurve: Appearance.anim.curves.standardDecel
                                    }
                                }
                                transform: Translate {
                                    x: dock.dragId === app.modelData.id ? dock.dragDelta + (dock.dragIndex - dock.dropIndex) * dock.sz(46) : 0
                                }
                                color: modelData.active ? Colours.palette.m3secondaryContainer : "transparent"
                                StateLayer {
                                    function onClicked() {
                                        dock.previewClose();
                                        Bridge.closePanel();
                                        Bridge.action("activate", {
                                            id: app.modelData.id,
                                            hwnd: app.modelData.hwnd
                                        });
                                    }
                                }
                                HoverHandler {
                                    id: previewHover
                                    onHoveredChanged: {
                                        if (hovered) {
                                            previewArm.interval = dock.previewId !== "" ? 120 : 450;
                                            previewArm.restart();
                                        } else {
                                            previewArm.stop();
                                            dock.previewLeave();
                                        }
                                    }
                                }
                                Timer {
                                    id: previewArm
                                    repeat: false
                                    onTriggered: dock.previewRequest(app, previewHover.point.position)
                                }
                                MouseArea {
                                    anchors.fill: parent
                                    acceptedButtons: Qt.RightButton
                                    onClicked: dock.showMenu("app", app.modelData, app)
                                }
                                Rectangle {
                                    visible: app.modelData.pinned && app.index === Bridge.taskbarApps.filter(a => a.pinned).length - 1
                                    width: 1
                                    height: dock.sz(23)
                                    anchors.right: parent.right
                                    anchors.verticalCenter: parent.verticalCenter
                                    color: Colours.palette.m3outlineVariant
                                }
                                MouseArea {
                                    anchors.fill: parent
                                    acceptedButtons: Qt.LeftButton
                                    preventStealing: true
                                    property real startGlobal
                                    property bool moving: false
                                    onPressed: mouse => {
                                        startGlobal = mapToGlobal(mouse.x, mouse.y).x;
                                        moving = false;
                                    }
                                    onPressAndHold: {
                                        if (app.modelData.pinned)
                                            beginMove();
                                    }
                                    function beginMove() {
                                        dock.previewClose();
                                        moving = true;
                                        dock.dragId = app.modelData.id;
                                        dock.dragIndex = app.index;
                                        dock.dropIndex = app.index;
                                    }
                                    onPositionChanged: mouse => {
                                        if (!pressed || !app.modelData.pinned)
                                            return;
                                        let delta = mapToGlobal(mouse.x, mouse.y).x - startGlobal;
                                        if (!moving && Math.abs(delta) > 8)
                                            beginMove();
                                        if (moving) {
                                            dock.dragDelta = delta;
                                            dock.dropIndex = Math.max(0, Math.min(dock.pinnedCount - 1,
                                                dock.dragIndex + Math.round(delta / dock.sz(46))));
                                        }
                                    }
                                    function finish() {
                                        dock.dragId = "";
                                        dock.dragIndex = -1;
                                        dock.dropIndex = -1;
                                        dock.dragDelta = 0;
                                    }
                                    onCanceled: finish()
                                    onReleased: {
                                        if (moving) {
                                            dock.commitMove();
                                        } else {
                                            dock.previewClose();
                                            Bridge.closePanel();
                                            Bridge.action("activate", {
                                                id: app.modelData.id,
                                                hwnd: app.modelData.hwnd
                                            });
                                        }
                                    }
                                }
                                SequentialAnimation on rotation {
                                    // Pas de tremblement en effets réduits : l'échelle des durées (0.1) en ferait une vibration à ~27 Hz.
                                    running: dock.dragId === app.modelData.id && !(Bridge.reducedEffects || Bridge.quiet)
                                    loops: Animation.Infinite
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
                                Image {
                                    anchors.centerIn: parent
                                    width: dock.sz(28)
                                    height: dock.sz(28)
                                    sourceSize.width: Math.ceil(28 * dock.dockScale * Screen.devicePixelRatio)
                                    sourceSize.height: Math.ceil(28 * dock.dockScale * Screen.devicePixelRatio)
                                    fillMode: Image.PreserveAspectFit
                                    asynchronous: true
                                    source: Bridge.iconUrl(app.modelData.id, Bridge.iconRevision)
                                }
                                Rectangle {
                                    anchors.bottom: parent.bottom
                                    anchors.horizontalCenter: parent.horizontalCenter
                                    anchors.bottomMargin: 1
                                    width: Math.round((app.modelData.active ? 15 : 4) * dock.dockScale)
                                    height: dock.sz(3)
                                    radius: Appearance.rounding.tiny / 2
                                    color: Colours.palette.m3primary
                                    visible: app.modelData.hwnd > 0
                                }
                            }
                        }
                    }
                }
                DesktopIndicator {
                    id: desktops
                    menuOpen: dock.menuOpen
                    onMenuRequested: (anchor, data) => dock.showMenu("desktop", data, anchor)
                }
                // Groupe repliable (replié par défaut, état conservé dans dockDrawerOpen) : seule la largeur rognée
                // s'anime, donc les boutons cachés ne prennent pas de place et ne sont pas cliquables.
                Item {
                    id: drawer
                    objectName: "dockDrawerGroup"
                    property bool open: Bridge.settings.dockDrawerOpen ?? false
                    readonly property real full: drawerRow.implicitWidth
                    property real w: open ? full : 0
                    Behavior on w {
                        enabled: !Appearance.reducedEffects
                        Anim {
                            duration: Appearance.anim.durations.normal
                        }
                    }
                    Layout.preferredWidth: w
                    implicitHeight: dock.sz(40)
                    clip: true
                    Row {
                        id: drawerRow
                        anchors.right: parent.right
                        anchors.verticalCenter: parent.verticalCenter
                        spacing: Appearance.padding.small
                        visible: drawer.w > 0.5
                        enabled: drawer.open
                        opacity: drawer.full > 0 ? Math.min(1, drawer.w / drawer.full) : 0
                        Repeater {
                            model: dock.layoutLists.drawer
                            DockSlot {
                                id: drawerSlot
                                required property var modelData
                                itemId: modelData
                                onMenuRequested: name => dock.showMenu(name, {}, drawerSlot)
                            }
                        }
                    }
                }
                IconButton {
                    id: drawerToggle
                    objectName: "dockDrawer"
                    visible: dock.layoutLists.drawer.length > 0
                    implicitWidth: dock.sz(24)
                    icon: drawer.open ? "chevron_right" : "chevron_left"
                    type: IconButton.Text
                    Accessible.name: drawer.open ? qsTr("Ranger") : qsTr("Afficher plus")
                    Accessible.checked: drawer.open
                    onClicked: {
                        drawer.open = !drawer.open;
                        Bridge.action("preference", {
                            key: "dockDrawerOpen",
                            enabled: drawer.open
                        });
                    }
                    HoverHandler {
                        id: drawerHover
                    }
                    ShellToolTip {
                        visible: drawerHover.hovered
                        delay: 400
                        text: drawer.open ? qsTr("Ranger") : qsTr("Afficher plus")
                    }
                }
                Repeater {
                    model: dock.barTools
                    DockSlot {
                        id: barSlot
                        required property var modelData
                        itemId: modelData
                        onMenuRequested: name => dock.showMenu(name, {}, barSlot)
                    }
                }
                PeripheralBatteryPill {}
                DockTray {}
                Column {
                    Layout.leftMargin: Appearance.padding.smaller
                    Layout.rightMargin: Appearance.padding.smaller
                    StyledText {
                        anchors.horizontalCenter: parent.horizontalCenter
                        text: Time.format("hh:mm")
                        font.pointSize: Appearance.font.size.small
                    }
                    StyledText {
                        anchors.horizontalCenter: parent.horizontalCenter
                        text: Time.format("dd MMM")
                        font.pointSize: Appearance.font.size.small
                        color: Colours.palette.m3onSurfaceVariant
                    }
                }
            }
        }
    }
    MouseArea {
        width: Appearance.px(12)
        anchors.right: parent.right
        anchors.top: parent.top
        anchors.bottom: parent.bottom
        cursorShape: Qt.SizeHorCursor
        property real originX
        property real originWidth
        onPressed: mouse => {
            originX = mapToGlobal(mouse.x, mouse.y).x;
            originWidth = dock.width;
        }
        onPositionChanged: mouse => {
            if (pressed)
                dock.customWidth = Math.max(Appearance.px(560), Math.min(Bridge.screenWidth - 24, originWidth + 2 * (mapToGlobal(mouse.x,
                    mouse.y).x - originX)));
        }
        onReleased: Bridge.action("preference", {
            key: "dockWidth",
            value: dock.width
        })
    }
    Connections {
        target: Bridge
        function onDockChanged() {
            if (!dock.dragId)
                dock.dockItems = Bridge.taskbarApps;
        }
        function onShellEvent(event) {
            if (event === "dock")
                dock.shown = true;
            else if (event === "dockHide" && !dock.pinned)
                dock.shown = false;
        }
        function onGeometryChanged() {
            dock.reportBar();
        }
    }
}
