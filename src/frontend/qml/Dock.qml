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
    title: "Winlestia · Dock Caelestia"
    color: "transparent"
    flags: (Bridge.preview ? Qt.Window
        : Qt.Tool) | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint | (Bridge.dockPeek ? 0 : Qt.WindowDoesNotAcceptFocus)
    // Modèle mis à jour par diff (jamais recréé) : les icônes gardent leur état et les ajouts / retraits s'animent.
    ListModel {
        id: dockModel
    }
    function appData(id) {
        return Array.from(Bridge.taskbarApps ?? []).find(a => a.id === id) ?? null;
    }
    function dropLeaving(id) {
        for (let i = 0; i < dockModel.count; i++)
            if (dockModel.get(i).appId === id && dockModel.get(i).leaving) {
                dockModel.remove(i);
                break;
            }
        countPinned();
    }
    function countPinned() {
        let n = 0, live = 0;
        for (let i = 0; i < dockModel.count; i++) {
            if (dockModel.get(i).leaving)
                continue;
            live++;
            if (dockModel.get(i).pinned)
                n++;
        }
        pinnedCount = n;
        liveCount = live;
    }
    function syncDock() {
        const wanted = Array.from(Bridge.taskbarApps ?? []);
        const animate = ready && !reduced;
        const keys = {};
        for (const app of wanted)
            keys[app.id] = true;
        // Retrait : fondu d'abord (ligne marquée « leaving », supprimée en fin d'animation), instantané sinon.
        for (let n = dockModel.count - 1; n >= 0; n--) {
            const row = dockModel.get(n);
            if (keys[row.appId])
                continue;
            if (!animate)
                dockModel.remove(n);
            else if (!row.leaving)
                dockModel.setProperty(n, "leaving", true);
        }
        let at = 0;
        for (const app of wanted) {
            while (at < dockModel.count && dockModel.get(at).leaving && dockModel.get(at).appId !== app.id)
                at++;
            const row = {
                appId: app.id,
                name: app.name ?? "",
                hasWindow: (app.hwnd ?? 0) > 0,
                pinned: !!app.pinned,
                active: !!app.active,
                attention: !!app.attention,
                count: app.count ?? 0,
                leaving: false
            };
            let found = -1;
            for (let j = at; j < dockModel.count; j++)
                if (dockModel.get(j).appId === app.id) {
                    found = j;
                    break;
                }
            if (found < 0) {
                dockModel.insert(Math.min(at, dockModel.count), row);
            } else {
                if (found !== at)
                    dockModel.move(found, at, 1);
                for (const k in row)
                    if (dockModel.get(at)[k] !== row[k])
                        dockModel.setProperty(at, k, row[k]);
            }
            at++;
        }
        countPinned();
    }
    property string dragId: ""
    property int dragIndex: -1
    property int dropIndex: -1
    property real dragDelta: 0
    property int pinnedCount: 0
    // Lignes non sortantes : une ligne « leaving » (fondu de sortie) ne compte ni dans la largeur ni dans les index envoyés au backend.
    property int liveCount: 0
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
        let id = dragId, to = dropIndex;
        dockModel.move(dragIndex, to, 1);
        let liveTo = 0;
        for (let i = 0; i < to; i++)
            if (!dockModel.get(i).leaving)
                liveTo++;
        Bridge.action("dockApp", {
            id: id,
            action: "reorder",
            index: liveTo
        });
        dragId = "";
        dragIndex = -1;
        dropIndex = -1;
        dragDelta = 0;
    }
    // Panneau de la zone de notification ouvert : compte comme un menu ouvert (le dock reste affiché sous le panneau).
    property bool trayOpen: false
    property bool menuOpen: dockMenu.visible || trayOpen
    // Réorganisation des outils de la barre (glisser-déposer) : index parmi dock.barTools, le décalage visuel est animé par les glisseurs.
    property string barDragId: ""
    property int barDragIndex: -1
    property int barDropIndex: -1
    property real barDragDelta: 0
    property real barDragStep: 0
    // Le déclencheur de la zone de notification sans icône est masqué : il garde sa place dans l'ordre mais pas dans le calcul du glisser.
    readonly property int trayCount: Array.from(Bridge.trayIcons ?? []).length
    readonly property var shownTools: barTools.filter(id => id !== "tray" || trayCount > 0)
    function barShift(i, step) {
        if (barDragIndex < 0 || i < 0)
            return 0;
        if (i === barDragIndex)
            return barDragDelta;
        if (barDragIndex < barDropIndex && i > barDragIndex && i <= barDropIndex)
            return -step;
        if (barDragIndex > barDropIndex && i >= barDropIndex && i < barDragIndex)
            return step;
        return 0;
    }
    function commitBarMove() {
        const id = barDragId;
        // Index parmi les outils affichés -> index parmi tous les outils de la barre (le tray masqué est ignoré).
        const to = Math.max(0, barTools.indexOf(shownTools[barDropIndex] ?? id));
        barDragId = "";
        barDragIndex = -1;
        barDropIndex = -1;
        barDragDelta = 0;
        barDragStep = 0;
        const next = DockItems.reorderBar(layoutLists.bar, layoutLists.drawer, id, to);
        if (JSON.stringify(next) !== layoutKey)
            Bridge.action("dockLayout", {
                bar: next.bar,
                drawer: next.drawer
            });
    }
    // Aperçus de fenêtres (bulle native dans le backend) : demandés après un délai de survol, jamais pendant masqué / glissement / menu /
    // déplacement.
    property string previewId: ""
    readonly property bool previewAllowed: shown && offset === 0 && !menuOpen && dragId === "" && (Bridge.settings.dockVisible
        ?? Bridge.taskbarEnabled)
    function previewRequest(item, cursor) {
        if (!previewAllowed || item.count < 1 || !item.hasWindow)
            return;
        previewEndTimer.stop();
        const c = item.mapToGlobal(item.width / 2, 0), p = item.mapToGlobal(cursor.x, cursor.y);
        previewId = item.appId;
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
    // Option dockFloating : le dock fixe garde sa largeur de contenu, arrondi et centré, avec la marge basse du dock flottant (flat = barre pleine largeur).
    readonly property bool flat: pinned && !Bridge.dockFloating
    readonly property real bottomGap: Bridge.screenFullscreen ? 12 : Math.max(Bridge.workInsetBottom ?? 0, Config.border.thickness)
    onFlatChanged: reportBar()
    onPinnedChanged: {
        if (pinned)
            shown = true;
        syncShown();
        reportBar();
    }
    function reportBar() {
        // Barre fixe posée au ras du bord d'écran (recouvre la bande du cadre) : réservation = hauteur visible exacte.
        Bridge.reportDockBar(pinned ? height + (flat ? 0 : bottomGap) : 0);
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
    readonly property real contentOpacity: (reduced ? fade : Math.max(0, Math.min(1, 1 - offset / (height * 0.6)))) * intro
    // Vrai seulement pendant une transition de masquage lancée depuis un dock visible : basculer reducedEffects
    // dock masqué anime décalage/fondu mais ne doit jamais afficher la fenêtre.
    property bool hiding: false
    // Mise en place : tant que le premier état complet n'est pas arrivé et posé (une image plus tard), largeur et positions ne s'animent pas
    // et le contenu reste masqué ; ensuite il apparaît d'un bloc (fondu + courte montée), sans animer la largeur de la fenêtre.
    property bool ready: false
    readonly property bool stateReady: Bridge.preview || Bridge.dockReady !== false
    onStateReadyChanged: if (stateReady && !ready)
        Qt.callLater(() => dock.ready = dock.stateReady)
    // Filet de sécurité, un seul tir : le dock ne reste jamais invisible si la liste des apps tarde.
    Timer {
        interval: 2000
        running: !dock.ready
        repeat: false
        onTriggered: dock.ready = true
    }
    property real intro: ready ? 1 : 0
    Behavior on intro {
        enabled: !dock.reduced
        Anim {
            duration: Appearance.anim.durations.expressiveFastEffects
            easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
        }
    }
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
        syncDock();
        windowWidth = targetWidth;
        if (stateReady)
            Qt.callLater(() => dock.ready = dock.stateReady);
        syncShown();
        reportBar();
    }
    property real customWidth: Bridge.settings.dockWidth ?? 0
    // Largeur voulue = contenu réel (icônes épinglées + en cours incluses) ; plafonnée à l'écran, la liste d'applis défile alors.
    readonly property real sideMargins: 2 * (Bridge.frameEnabled && !Bridge.screenFullscreen ? 34 : Appearance.spacing.large)
    readonly property real wantedWidth: Math.max(customWidth > 0 ? Math.max(Math.round(Appearance.px(560)), customWidth) : Math.round(Appearance.px(560)), dockRow.implicitWidth + sideMargins)
    readonly property real targetWidth: flat ? Bridge.screenWidth : Math.min(Bridge.screenWidth - 24, wantedWidth)
    // La fenêtre ne s'anime jamais : elle saute à la largeur finale quand elle grandit et garde sa largeur tant que le rétrécissement
    // visuel dure. Seule la pilule (visualWidth : fond verre natif via panelWidth + rognage du contenu) s'anime, centrée dans la fenêtre.
    property real visualWidth: targetWidth
    readonly property real panelWidth: visualWidth
    property real windowWidth: 600
    width: windowWidth
    function settleWidth() {
        if (!widthAnim.running)
            windowWidth = targetWidth;
    }
    onTargetWidthChanged: {
        if (targetWidth > windowWidth)
            windowWidth = targetWidth;
        Qt.callLater(settleWidth);
    }
    onVisualWidthChanged: Bridge.updateSurfaces()
    Behavior on visualWidth {
        enabled: dock.ready && dock.visible && !Appearance.reducedEffects && !dock.flat
        Anim {
            id: widthAnim
            duration: Appearance.anim.durations.expressiveFastSpatial
            easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
            // Verre natif synchronisé à chaque image seulement pendant l'animation, puis synchro finale exacte.
            onRunningChanged: {
                Bridge.setSurfaceLive(running);
                if (!running)
                    dock.settleWidth();
            }
        }
    }
    // Échelle utilisateur (75..150 %, 100 = taille d'origine) : hauteur, tuiles, icônes et repères suivent ; la géométrie qui en dépend
    // (masque du contour, zone de survol, obstacles de la Pilule, menus) lit la hauteur vivante de la fenêtre.
    readonly property real dockScale: Math.max(75, Math.min(150, Bridge.settings.dockScale ?? 100)) / 100
    // Dock et contenu (espacements, polices, icônes d'Appearance) suivent la même échelle uiScale : figée tant qu'un panneau est ouvert.
    function sz(value) {
        return Math.max(1, Math.round(Appearance.px(value) * dockScale));
    }
    height: flat ? sz(48) : sz(68)
    onHeightChanged: {
        Bridge.updateSurfaces();
        reportBar();
    }
    x: Bridge.screenX + (Bridge.screenWidth - windowWidth) / 2
    y: Bridge.screenY + Bridge.screenHeight - height - (flat ? 0 : bottomGap)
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
        width: dock.visualWidth
        height: parent.height
        x: (parent.width - width) / 2
        clip: true
        Item {
            objectName: "dockContent"
            anchors.fill: parent
            opacity: dock.contentOpacity
            transform: Translate {
                y: dock.offset + (1 - dock.intro) * dock.sz(8)
            }
            RowLayout {
                id: dockRow
                anchors.fill: parent
                anchors.topMargin: dock.flat ? 0 : Appearance.padding.smaller
                anchors.bottomMargin: dock.flat ? 0 : Appearance.padding.smaller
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
                    id: recycleButton
                    visible: dock.launcherShown("recycle")
                    icon: Bridge.settings.recycleFull ? "delete_forever" : "delete"
                    type: IconButton.Text
                    // Retour visuel bref (accent de la palette) après un envoi à la Corbeille ; un seul Timer one-shot, rien au repos.
                    checked: recycleFlash
                    property bool recycleFlash: false
                    Accessible.name: qsTr("Corbeille")
                    onClicked: Bridge.action("openRecycleBin", {})
                    Timer {
                        id: recycleFlashTimer
                        interval: 900
                        repeat: false
                        onTriggered: recycleButton.recycleFlash = false
                    }
                    Connections {
                        target: Bridge
                        function onShellEvent(event) {
                            if (event === "recycled") {
                                recycleButton.recycleFlash = true;
                                recycleFlashTimer.restart();
                            }
                        }
                    }
                    MouseArea {
                        anchors.fill: parent
                        acceptedButtons: Qt.RightButton
                        onClicked: dock.showMenu("recycle", {
                            name: qsTr("Corbeille")
                        }, recycleButton)
                    }
                    // Fichiers glissés depuis l'Explorateur ou Fichiers : envoyés à la Corbeille (action recycleFiles, confirmations Windows).
                    DropArea {
                        anchors.fill: parent
                        onDropped: drop => {
                            const paths = [];
                            for (const url of drop.urls) {
                                const text = String(url);
                                if (text.startsWith("file:"))
                                    paths.push(decodeURIComponent(text.replace(/^file:\/\/\//, "")));
                            }
                            if (paths.length > 0)
                                Bridge.action("recycleFiles", {
                                    paths: paths
                                });
                        }
                    }
                    HoverHandler {
                        id: recycleHover
                    }
                    ShellToolTip {
                        visible: recycleHover.hovered
                        delay: 400
                        text: qsTr("Ouvrir la Corbeille")
                    }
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
                    leftMargin: dock.flat ? Math.max(0, (width - appsRow.width) / 2) : 0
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
                        width: dock.liveCount * dock.sz(46) + (dock.pinnedCount > 0 ? dock.sz(14) : 0)
                        height: dock.sz(44)
                        Repeater {
                            model: dockModel
                            StyledRect {
                                id: app
                                required property string appId
                                required property bool hasWindow
                                required property bool pinned
                                required property bool active
                                required property bool attention
                                required property int count
                                required property bool leaving
                                required property int index
                                objectName: "dock-app-" + appId
                                width: dock.sz(42)
                                height: dock.sz(42)
                                radius: Appearance.rounding.normal
                                x: dock.visualIndex(index) * dock.sz(46) + (index >= dock.pinnedCount && dock.pinnedCount > 0 ? dock.sz(14) : 0)
                                z: dock.dragId === appId ? 10 : 0
                                // Apparition / disparition : 0 → 1 (échelle + opacité). Valeur de départ 0 seulement si le dock est en place.
                                property real presence: dock.ready && !dock.reduced ? 0 : 1
                                Behavior on presence {
                                    enabled: dock.ready && !dock.reduced
                                    Anim {
                                        duration: Appearance.anim.durations.expressiveFastEffects
                                        easing.bezierCurve: app.leaving ? Appearance.anim.curves.standardAccel : Appearance.anim.curves.emphasizedDecel
                                    }
                                }
                                opacity: presence
                                scale: 0.6 + 0.4 * presence
                                onPresenceChanged: if (leaving && presence <= 0.01)
                                    Qt.callLater(() => dock.dropLeaving(app.appId))
                                Component.onCompleted: presence = Qt.binding(() => app.leaving ? 0 : 1)
                                // Glissement horizontal par transformation (x posé tout de suite, pas de relayout par image).
                                property real prevX: x
                                onXChanged: {
                                    const delta = prevX - x;
                                    prevX = x;
                                    if (!dock.ready || dock.reduced || dock.dragId === appId || Math.abs(delta) < 0.5)
                                        return;
                                    slide.x += delta;
                                    slideAnim.restart();
                                }
                                Anim {
                                    id: slideAnim
                                    target: slide
                                    property: "x"
                                    to: 0
                                    duration: Appearance.anim.durations.expressiveFastEffects
                                    easing.bezierCurve: Appearance.anim.curves.standardDecel
                                }
                                transform: [
                                    Translate {
                                        x: dock.dragId === app.appId ? dock.dragDelta + (dock.dragIndex - dock.dropIndex) * dock.sz(46) : 0
                                    },
                                    Translate {
                                        id: slide
                                    }
                                ]
                                color: active ? Colours.palette.m3secondaryContainer : "transparent"
                                StateLayer {
                                    function onClicked() {
                                        dock.previewClose();
                                        Bridge.closePanel();
                                        Bridge.action("dockApp", {
                                            id: app.appId,
                                            hwnd: dock.appData(app.appId)?.hwnd ?? 0,
                                            action: "click"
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
                                    onClicked: mouse => {
                                        const data = dock.appData(app.appId);
                                        if (!data)
                                            return;
                                        // Maj + clic droit : menu système natif de la fenêtre ; sinon menu du dock.
                                        if ((mouse.modifiers & Qt.ShiftModifier) && (data.hwnd ?? 0) > 0) {
                                            dock.previewClose();
                                            Bridge.action("dockApp", {
                                                id: app.appId,
                                                hwnd: data.hwnd,
                                                action: "sysmenu"
                                            });
                                        } else
                                            dock.showMenu("app", data, app);
                                    }
                                }
                                MouseArea {
                                    // Clic milieu : nouvelle instance (même chemin que « Ouvrir une nouvelle fenêtre »).
                                    anchors.fill: parent
                                    acceptedButtons: Qt.MiddleButton
                                    onClicked: {
                                        dock.previewClose();
                                        Bridge.action("dockApp", {
                                            id: app.appId,
                                            action: "open"
                                        });
                                    }
                                }
                                Rectangle {
                                    visible: app.pinned && app.index === dock.pinnedCount - 1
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
                                        if (app.pinned)
                                            beginMove();
                                    }
                                    function beginMove() {
                                        dock.previewClose();
                                        moving = true;
                                        dock.dragId = app.appId;
                                        dock.dragIndex = app.index;
                                        dock.dropIndex = app.index;
                                    }
                                    onPositionChanged: mouse => {
                                        if (!pressed || !app.pinned)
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
                                        Qt.callLater(dock.syncDock);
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
                                            Bridge.action("dockApp", {
                                                id: app.appId,
                                                hwnd: dock.appData(app.appId)?.hwnd ?? 0,
                                                action: "click"
                                            });
                                        }
                                    }
                                }
                                SequentialAnimation on rotation {
                                    // Pas de tremblement en effets réduits : l'échelle des durées (0.1) en ferait une vibration à ~27 Hz.
                                    running: dock.dragId === app.appId && !(Bridge.reducedEffects || Bridge.quiet)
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
                                    id: appIcon
                                    // Fondu à la première image prête seulement : un changement de source ne repasse pas par 0.
                                    property bool shownOnce: false
                                    onStatusChanged: if (status === Image.Ready)
                                        shownOnce = true
                                    opacity: shownOnce || status === Image.Ready ? 1 : 0
                                    Behavior on opacity {
                                        enabled: !dock.reduced
                                        Anim {
                                            duration: Appearance.anim.durations.expressiveFastEffects
                                            easing.bezierCurve: Appearance.anim.curves.standardDecel
                                        }
                                    }
                                    anchors.centerIn: parent
                                    width: dock.sz(28)
                                    height: dock.sz(28)
                                    sourceSize.width: Math.ceil(28 * dock.dockScale * Screen.devicePixelRatio)
                                    sourceSize.height: Math.ceil(28 * dock.dockScale * Screen.devicePixelRatio)
                                    fillMode: Image.PreserveAspectFit
                                    asynchronous: true
                                    source: Bridge.iconUrl(app.appId, Bridge.iconRevision)
                                }
                                Rectangle {
                                    // Attention (FlashWindow) : quelques pulsations puis un fond d'accent fixe, jusqu'à l'activation.
                                    id: attentionGlow
                                    anchors.fill: parent
                                    radius: app.radius
                                    color: Colours.palette.m3tertiary
                                    visible: app.attention && !app.active
                                    opacity: 0.35
                                    SequentialAnimation on opacity {
                                        running: attentionGlow.visible && !dock.reduced
                                        SequentialAnimation {
                                            loops: 3
                                            NumberAnimation {
                                                to: 0.75
                                                duration: Appearance.anim.durations.expressiveFastEffects
                                            }
                                            NumberAnimation {
                                                to: 0.15
                                                duration: Appearance.anim.durations.expressiveFastEffects
                                            }
                                        }
                                        NumberAnimation {
                                            to: 0.35
                                            duration: Appearance.anim.durations.expressiveFastEffects
                                        }
                                    }
                                }
                                Rectangle {
                                    anchors.bottom: parent.bottom
                                    anchors.horizontalCenter: parent.horizontalCenter
                                    anchors.bottomMargin: 1
                                    width: Math.round((app.active ? 15 : 4) * dock.dockScale)
                                    height: dock.sz(3)
                                    radius: Appearance.rounding.tiny / 2
                                    color: Colours.palette.m3primary
                                    visible: app.hasWindow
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
                    id: barRepeater
                    model: dock.barTools
                    Loader {
                        id: barSlot
                        required property var modelData
                        required property int index
                        readonly property bool isTray: modelData === "tray"
                        // Rang parmi les outils affichés (-1 : tray masqué).
                        readonly property int slot: dock.shownTools.indexOf(modelData)
                        readonly property real step: width + dockRow.spacing
                        readonly property bool dragging: dock.barDragId === modelData
                        sourceComponent: isTray ? trayComponent : slotComponent
                        Layout.preferredWidth: isTray ? (item?.w ?? 0) : (item?.implicitWidth ?? 0)
                        Layout.preferredHeight: item?.implicitHeight ?? 0
                        visible: !isTray || (item?.w ?? 0) > 0.5
                        z: dragging ? 2 : 0
                        transform: Translate {
                            x: dock.barShift(barSlot.slot, dock.barDragStep)
                            Behavior on x {
                                enabled: !dock.reduced && !barSlot.dragging
                                Anim {
                                    duration: Appearance.anim.durations.expressiveFastSpatial
                                    easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
                                }
                            }
                        }
                        Component {
                            id: slotComponent
                            DockSlot {
                                itemId: barSlot.modelData
                                onMenuRequested: name => dock.showMenu(name, {}, barSlot)
                            }
                        }
                        Component {
                            id: trayComponent
                            DockTray {
                                settled: dock.ready
                                onOpenChanged: dock.trayOpen = open
                                Component.onDestruction: dock.trayOpen = false
                            }
                        }
                        // Glissement horizontal au-delà du seuil seulement : un simple clic reste un clic.
                        DragHandler {
                            target: null
                            yAxis.enabled: false
                            dragThreshold: 8
                            enabled: barSlot.slot >= 0
                            onActiveChanged: {
                                if (active) {
                                    dock.previewClose();
                                    dock.barDragId = barSlot.modelData;
                                    dock.barDragIndex = barSlot.slot;
                                    dock.barDropIndex = barSlot.slot;
                                    dock.barDragStep = barSlot.step;
                                } else if (dock.barDragId === barSlot.modelData)
                                    dock.commitBarMove();
                            }
                            onTranslationChanged: {
                                if (!active || dock.barDragId !== barSlot.modelData)
                                    return;
                                dock.barDragDelta = translation.x;
                                dock.barDropIndex = DockItems.dropIndex(dock.shownTools.map(id => barRepeater.itemAt(dock.barTools.indexOf(id))?.width ?? 0), dockRow.spacing, barSlot.slot, translation.x);
                            }
                        }
                    }
                }
                PeripheralBatteryPill {}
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
        x: (dock.width + dock.visualWidth) / 2 - width
        anchors.top: parent.top
        anchors.bottom: parent.bottom
        cursorShape: Qt.SizeHorCursor
        property real originX
        property real originWidth
        onPressed: mouse => {
            originX = mapToGlobal(mouse.x, mouse.y).x;
            originWidth = dock.targetWidth;
        }
        onPositionChanged: mouse => {
            if (pressed)
                dock.customWidth = Math.max(Appearance.px(560), Math.min(Bridge.screenWidth - 24, originWidth + 2 * (mapToGlobal(mouse.x,
                    mouse.y).x - originX)));
        }
        onReleased: Bridge.action("preference", {
            key: "dockWidth",
            value: dock.targetWidth
        })
    }
    // Winlestia Link : des fichiers déposés sur le dock partent vers le téléphone appairé et joignable. Rien tant qu'il n'y en a pas.
    DropArea {
        id: linkDrop
        objectName: "dockLinkDrop"
        anchors.fill: parent
        enabled: Bridge.link.canSend
        onEntered: drag => {
            drag.accepted = drag.hasUrls && Bridge.linkTools.hasLocalFiles(drag.urls);
        }
        onDropped: drop => {
            if (drop.hasUrls && Bridge.linkTools.sendFiles(Bridge.link.sendTarget.id, drop.urls))
                drop.acceptProposedAction();
        }

        Rectangle {
            objectName: "dockLinkChip"
            anchors.centerIn: parent
            visible: linkDrop.containsDrag
            width: Math.min(parent.width - Appearance.padding.large * 2, chipRow.implicitWidth + Appearance.padding.large * 2)
            height: chipRow.implicitHeight + Appearance.padding.normal * 2
            radius: Appearance.rounding.full
            color: Colours.palette.m3primaryContainer

            Row {
                id: chipRow
                anchors.centerIn: parent
                spacing: Appearance.spacing.small

                MaterialIcon {
                    anchors.verticalCenter: parent.verticalCenter
                    text: "send_to_mobile"
                    color: Colours.palette.m3onPrimaryContainer
                }

                StyledText {
                    anchors.verticalCenter: parent.verticalCenter
                    text: qsTr("Envoyer à %1").arg(Bridge.link.sendTarget.name ?? "")
                    color: Colours.palette.m3onPrimaryContainer
                    elide: Text.ElideRight
                }
            }
        }
    }
    Connections {
        target: Bridge
        function onDockChanged() {
            if (!dock.dragId)
                dock.syncDock();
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
