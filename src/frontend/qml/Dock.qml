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
        const c = item.mapToGlobal(item.width / 2, item.height / 2), p = item.mapToGlobal(cursor.x, cursor.y);
        previewId = item.modelData.id;
        Bridge.action("dockPreview", {
            id: previewId,
            x: vertical ? dock.x : c.x,
            y: vertical ? c.y : dock.y,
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
            hiding = reduced ? fade > 0.01 : Math.abs(offset) < hideDistance - 1;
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
        const point = item.mapToGlobal(item.width / 2, item.height / 2);
        dockMenu.openAt(
            kind, data, vertical ? dock.x + dock.offset : point.x,
            vertical ? point.y : dock.y + dock.offset);
    }
    property bool shown: Bridge.preview
    // Dock fixe (dockAutoHide désactivé) : occupe le bord configuré et réserve le même côté via l'AppBar Windows.
    // En plein écran elle redevient le dock flottant révélé à la demande.
    readonly property string edge: Bridge.settings.dockEdge ?? "left"
    readonly property bool vertical: edge === "left" || edge === "right"
    onEdgeChanged: {
        reportBar();
        Bridge.updateSurfaces();
    }
    readonly property real hideDistance: vertical ? width : height
    function hiddenOffset() {
        return (edge === "left" || edge === "top" ? -1 : 1) * hideDistance;
    }
    readonly property bool pinned: Bridge.dockStatic && !Bridge.screenFullscreen && !Bridge.dockQuiet
    onPinnedChanged: {
        if (pinned)
            shown = true;
        syncShown();
        reportBar();
    }
    function reportBar() {
        // Width for left/right, height for top/bottom; the backend reserves the same physical edge.
        Bridge.reportDockBar(edge, pinned ? (vertical ? width : height) : 0);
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
    property real offset: reduced || shown || pinned ? 0 : hiddenOffset()
    readonly property real contentOpacity: reduced ? fade
        : Math.max(0, Math.min(1, 1 - Math.abs(offset) / (hideDistance * 0.6)))
    // Vrai seulement pendant une transition de masquage lancée depuis un dock visible : basculer reducedEffects
    // dock masqué anime décalage/fondu mais ne doit jamais afficher la fenêtre.
    property bool hiding: false
    // shownCore n'est écrit que par syncShown(), donc le résultat ne dépend pas de l'ordre de réévaluation des liaisons par QML.
    property bool shownCore: false
    function syncShown() {
        shownCore = shown || pinned || (hiding && (reduced ? fade > 0.01 : Math.abs(offset) < hideDistance - 1));
    }
    onOffsetChanged: {
        Bridge.updateSurfaces();
        if (Math.abs(offset) >= hideDistance - 1)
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
    readonly property real wantedLength: Math.max(
        customWidth > 0 ? Math.max(Appearance.px(560), customWidth) : Appearance.px(560),
        (vertical ? dockRow.implicitHeight : dockRow.implicitWidth) + sideMargins)
    width: vertical ? sz(pinned ? 48 : 68)
        : pinned ? Bridge.screenWidth : Math.min(Bridge.screenWidth - 24, wantedLength)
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
    height: vertical ? (pinned ? Bridge.screenHeight : Math.min(Bridge.screenHeight - 24, wantedLength)) : sz(pinned ? 48 : 68)
    onHeightChanged: {
        Bridge.updateSurfaces();
        reportBar();
    }
    onWidthChanged: {
        Bridge.updateSurfaces();
        reportBar();
    }
    onXChanged: Bridge.updateSurfaces()
    onYChanged: Bridge.updateSurfaces()
    x: vertical ? Bridge.screenX + (edge === "right" ? Bridge.screenWidth - width - (pinned ? 0 : Math.max(0, Config.border.thickness)) : (pinned ? 0 : Math.max(0, Config.border.thickness)))
        : Bridge.screenX + (Bridge.screenWidth - width) / 2
    y: vertical ? Bridge.screenY + (Bridge.screenHeight - height) / 2
        : edge === "top" ? Bridge.screenY + (pinned ? 0 : Bridge.screenFullscreen ? 12 : Math.max(0, Config.border.thickness))
        : Bridge.screenY + Bridge.screenHeight - height - (pinned ? 0 : Bridge.screenFullscreen ? 12 : Math.max(0, Config.border.thickness))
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
                x: dock.vertical ? dock.offset : 0
                y: dock.vertical ? 0 : dock.offset
            }
            GridLayout {
                id: dockRow
                columns: dock.vertical ? 1 : 0
                rows: dock.vertical ? 0 : 1
                anchors.fill: parent
                anchors.topMargin: dock.vertical && !dock.pinned ? dock.sideMargins / 2 : dock.pinned ? 0 : Appearance.padding.smaller
                anchors.bottomMargin: dock.vertical && !dock.pinned ? dock.sideMargins / 2 : dock.pinned ? 0 : Appearance.padding.smaller
                anchors.leftMargin: dock.vertical ? Appearance.padding.smaller : Bridge.frameEnabled && !Bridge.screenFullscreen ? 34 : Appearance.spacing.large
                anchors.rightMargin: dock.vertical ? Appearance.padding.smaller : Bridge.frameEnabled && !Bridge.screenFullscreen ? 34 : Appearance.spacing.large
                rowSpacing: Appearance.padding.small
                columnSpacing: Appearance.padding.small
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
                    implicitWidth: dock.vertical ? dock.sz(23) : 1
                    implicitHeight: dock.vertical ? 1 : dock.sz(23)
                    color: Colours.palette.m3outlineVariant
                    Layout.leftMargin: dock.vertical ? 0 : Appearance.padding.smaller
                    Layout.rightMargin: dock.vertical ? 0 : Appearance.padding.smaller
                    Layout.topMargin: dock.vertical ? Appearance.padding.smaller : 0
                    Layout.bottomMargin: dock.vertical ? Appearance.padding.smaller : 0
                }
                Flickable {
                    Layout.fillWidth: !dock.vertical
                    Layout.fillHeight: dock.vertical
                    implicitWidth: dock.vertical ? dock.sz(44) : appsRow.width
                    implicitHeight: dock.vertical ? appsRow.height : dock.sz(44)
                    Layout.alignment: dock.vertical ? Qt.AlignHCenter : Qt.AlignVCenter
                    flickableDirection: dock.vertical ? Flickable.VerticalFlick : Flickable.HorizontalFlick
                    leftMargin: !dock.vertical && dock.pinned ? Math.max(0, (width - appsRow.width) / 2) : 0
                    topMargin: dock.vertical && dock.pinned ? Math.max(0, (height - appsRow.height) / 2) : 0
                    contentWidth: dock.vertical ? width : appsRow.width
                    contentHeight: dock.vertical ? appsRow.height : height
                    clip: true
                    boundsBehavior: Flickable.StopAtBounds
                    // Molette : défilement horizontal quand la liste dépasse l'écran.
                    WheelHandler {
                        enabled: dock.vertical ? parent.contentHeight > parent.height : parent.contentWidth > parent.width
                        acceptedDevices: PointerDevice.Mouse | PointerDevice.TouchPad
                        onWheel: event => {
                            const f = parent;
                            const d = event.angleDelta.y !== 0 ? event.angleDelta.y : event.angleDelta.x;
                            if (dock.vertical)
                                f.contentY = Math.max(0, Math.min(f.contentHeight - f.height, f.contentY - d));
                            else
                                f.contentX = Math.max(0, Math.min(f.contentWidth - f.width, f.contentX - d));
                        }
                    }
                    Item {
                        id: appsRow
                        width: dock.vertical ? dock.sz(44) : dock.dockItems.length * dock.sz(46) + (dock.pinnedCount > 0 ? dock.sz(14) : 0)
                        height: dock.vertical ? dock.dockItems.length * dock.sz(46) + (dock.pinnedCount > 0 ? dock.sz(14) : 0) : dock.sz(44)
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
                                x: dock.vertical ? 0 : dock.visualIndex(index) * dock.sz(46) + (index >= dock.pinnedCount && dock.pinnedCount > 0 ? dock.sz(14) : 0)
                                y: dock.vertical ? dock.visualIndex(index) * dock.sz(46) + (index >= dock.pinnedCount && dock.pinnedCount > 0 ? dock.sz(14) : 0) : 0
                                z: dock.dragId === modelData.id ? 10 : 0
                                Behavior on x {
                                    Anim {
                                        duration: Appearance.anim.durations.expressiveFastEffects
                                        easing.bezierCurve: Appearance.anim.curves.standardDecel
                                    }
                                }
                                transform: Translate {
                                    x: dock.vertical ? 0 : dock.dragId === app.modelData.id ? dock.dragDelta + (dock.dragIndex - dock.dropIndex) * dock.sz(46) : 0
                                    y: dock.vertical && dock.dragId === app.modelData.id ? dock.dragDelta + (dock.dragIndex - dock.dropIndex) * dock.sz(46) : 0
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
                                        const global = mapToGlobal(mouse.x, mouse.y);
                                        startGlobal = dock.vertical ? global.y : global.x;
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
                                        const global = mapToGlobal(mouse.x, mouse.y);
                                        let delta = (dock.vertical ? global.y : global.x) - startGlobal;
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
                                    anchors.bottom: dock.vertical ? undefined : parent.bottom
                                    anchors.right: dock.vertical ? parent.right : undefined
                                    anchors.horizontalCenter: dock.vertical ? undefined : parent.horizontalCenter
                                    anchors.verticalCenter: dock.vertical ? parent.verticalCenter : undefined
                                    anchors.bottomMargin: 1
                                    anchors.rightMargin: 1
                                    width: dock.vertical ? dock.sz(3) : Math.round((app.modelData.active ? 15 : 4) * dock.dockScale)
                                    height: dock.vertical ? Math.round((app.modelData.active ? 15 : 4) * dock.dockScale) : dock.sz(3)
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
                    Layout.alignment: dock.vertical ? Qt.AlignHCenter : Qt.AlignVCenter
                    vertical: dock.vertical
                    menuOpen: dock.menuOpen
                    onMenuRequested: (anchor, data) => dock.showMenu("desktop", data, anchor)
                }
                // Groupe repliable (replié par défaut, état conservé dans dockDrawerOpen) : seule la largeur rognée
                // s'anime, donc les boutons cachés ne prennent pas de place et ne sont pas cliquables.
                Item {
                    id: drawer
                    objectName: "dockDrawerGroup"
                    property bool open: Bridge.settings.dockDrawerOpen ?? false
                    readonly property real full: dock.vertical ? drawerRow.implicitHeight : drawerRow.implicitWidth
                    property real w: open ? full : 0
                    Behavior on w {
                        enabled: !Appearance.reducedEffects
                        Anim {
                            duration: Appearance.anim.durations.normal
                        }
                    }
                    Layout.preferredWidth: dock.vertical ? dock.sz(40) : w
                    Layout.preferredHeight: dock.vertical ? w : dock.sz(40)
                    implicitWidth: dock.sz(40)
                    implicitHeight: dock.sz(40)
                    clip: true
                    GridLayout {
                        id: drawerRow
                        columns: dock.vertical ? 1 : 0
                        rows: dock.vertical ? 0 : 1
                        anchors.right: dock.vertical ? undefined : parent.right
                        anchors.top: dock.vertical ? parent.top : undefined
                        anchors.verticalCenter: dock.vertical ? undefined : parent.verticalCenter
                        anchors.horizontalCenter: dock.vertical ? parent.horizontalCenter : undefined
                        rowSpacing: Appearance.padding.small
                        columnSpacing: Appearance.padding.small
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
                    implicitHeight: dock.sz(24)
                    Layout.alignment: Qt.AlignHCenter
                    icon: dock.vertical ? (drawer.open ? "expand_less" : "expand_more") : (drawer.open ? "chevron_right" : "chevron_left")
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
                PeripheralBatteryPill { vertical: dock.vertical }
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
        width: dock.vertical ? parent.width : Appearance.px(12)
        height: dock.vertical ? Appearance.px(12) : parent.height
        anchors.right: dock.vertical ? undefined : parent.right
        anchors.bottom: dock.vertical ? parent.bottom : undefined
        anchors.left: dock.vertical ? parent.left : undefined
        anchors.top: dock.vertical ? undefined : parent.top
        cursorShape: dock.vertical ? Qt.SizeVerCursor : Qt.SizeHorCursor
        property real originAxis
        property real originLength
        onPressed: mouse => {
            const global = mapToGlobal(mouse.x, mouse.y);
            originAxis = dock.vertical ? global.y : global.x;
            originLength = dock.vertical ? dock.height : dock.width;
        }
        onPositionChanged: mouse => {
            if (!pressed)
                return;
            const global = mapToGlobal(mouse.x, mouse.y);
            const delta = (dock.vertical ? global.y : global.x) - originAxis;
            const maximum = dock.vertical ? Bridge.screenHeight - 24 : Bridge.screenWidth - 24;
            dock.customWidth = Math.max(Appearance.px(560), Math.min(maximum, originLength + 2 * delta));
        }
        onReleased: Bridge.action("preference", {
            key: "dockWidth",
            value: dock.vertical ? dock.height : dock.width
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
