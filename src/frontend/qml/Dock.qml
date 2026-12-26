// Adaptateur Windows de la fenêtre du bas, réutilisant StateLayer, la typographie, les contrôles et les courbes de Caelestia.
import QtQuick
import QtQuick.Window
import QtQuick.Shapes
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import qs.modules.dashboard
import "DockItems.js" as DockItems

Window {
    id: dock
    // Une Window transitoire est différée tant que son tableau de bord propriétaire est masqué sous Windows.
    transientParent: null
    title: "Winlestia · Dock Caelestia"
    color: "transparent"
    flags: (Bridge.preview ? Qt.Window
        : Qt.Tool) | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint | (Bridge.dockPeek ? 0
            : Qt.WindowDoesNotAcceptFocus)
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
    // Comme la barre Windows : Maj = nouvelle fenêtre, Ctrl+Maj = administrateur (l'UAC reste seul juge).
    function activateApp(appId, modifiers) {
        previewClose();
        Bridge.closePanel();
        let action = "click";
        if (modifiers & Qt.ShiftModifier)
            action = modifiers & Qt.ControlModifier ? "admin" : "open";
        Bridge.action("dockApp", {
            id: appId,
            hwnd: appData(appId)?.hwnd ?? 0,
            action: action
        });
    }
    function appMenu(item) {
        const data = appData(item.appId);
        if (data)
            showMenu("app", data, item);
    }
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
    property bool menuOpen: dockMenu.visible || clockPanel.visible || trayOpen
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
    // Les compagnons IA se tiennent sur le dock ouvert, au-dessus de la corbeille, des fichiers et de la recherche.
    // Coupés dans les réglages : la fenêtre n’est pas créée du tout.
    Instantiator {
        id: compagnonsLoader
        // Dans le délégué, `dock` désignerait la propriété du même nom de DockCompagnons.
        readonly property var host: dock
        objectName: "dockCompagnonsLoader"
        active: typeof Compagnons !== "undefined" && !!Compagnons && Compagnons.pixels !== false
        delegate: DockCompagnons {
            objectName: "dockCompagnons"
            dock: compagnonsLoader.host
            anchors: [recycleButton, filesButton, searchButton].filter(item => item.visible)
            fallback: startButton
            onMenuRequested: (bot, x, y) => {
                clockPanel.visible = false;
                dockMenu.openAt("companion", bot, x, y);
            }
        }
    }
    DockClockPanel {
        id: clockPanel
        objectName: "dockClockPanel"
    }
    // Second clic sur l'horloge = fermer, même si l'appui a déjà refermé le panneau (focus perdu, clic extérieur).
    property bool clockWasOpen: false
    function toggleClockPanel(item, wasOpen) {
        if (wasOpen) {
            clockPanel.visible = false;
            return;
        }
        previewClose();
        dockMenu.visible = false;
        const point = item.mapToGlobal(item.width / 2, 0);
        clockPanel.openAt(point.x, dock.y + dock.offset);
    }
    function showMenu(kind, data, item) {
        clockPanel.visible = false;
        const point = item.mapToGlobal(item.width / 2, 0);
        dockMenu.openAt(kind, data, point.x, dock.y + dock.offset);
    }
    property bool shown: Bridge.preview
    // Pointeur sur le dock (lu par la visite guidée).
    readonly property alias pointerInside: pointerProbe.hovered
    HoverHandler {
        id: pointerProbe
    }
    // Barre fixe (dockAutoHide désactivé) : pleine largeur, jamais masquée, réserve le bord bas (appbar côté backend).
    // En plein écran elle redevient le dock flottant révélé à la demande.
    readonly property bool pinned: Bridge.dockStatic && !Bridge.screenFullscreen && !Bridge.dockQuiet
    // Option dockFloating : le dock fixe garde sa largeur de contenu, arrondi et centré, avec la marge basse du dock flottant (flat = barre
    // pleine largeur).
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
    // Mise en place : tant que le premier état complet n'est pas arrivé et posé (une image plus tard), largeur et positions ne s'animent
    // pas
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
    readonly property real wantedWidth: Math.max(customWidth > 0 ? Math.max(Math.round(Appearance.px(560)), customWidth)
        : Math.round(Appearance.px(560)), dockRow.implicitWidth + sideMargins)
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
    // Grille des applications : tuile, pas régulier et intervalle entre épinglées et ouvertes (séparateur au milieu).
    readonly property int appTile: sz(44)
    readonly property int appPitch: sz(48)
    // Les deux séparateurs ont le même vide de chaque côté.
    readonly property int sepGap: sz(10)
    readonly property int groupGap: 2 * sepGap + 1 - (appPitch - appTile)
    onHeightChanged: {
        Bridge.updateSurfaces();
        reportBar();
    }
    x: Bridge.screenX + (Bridge.screenWidth - windowWidth) / 2
    y: Bridge.screenY + Bridge.screenHeight - height - (flat ? 0 : bottomGap)
    visible: (Bridge.settings.dockVisible ?? Bridge.taskbarEnabled) && shownCore
        && ((!Bridge.screenFullscreen && !Bridge.dockQuiet) || Bridge.dockPeek)
    // Révélation en plein écran (Win seul) : le dock prend l'activation ; la perdre (retour au jeu) referme la révélation.
    // Activation différée : les flags (WindowDoesNotAcceptFocus) sont appliqués avant ; un activeChanged(false) avant la première
    // activation est ignoré.
    property bool peekWasActive: false
    Shortcut {
        sequence: "Escape"
        enabled: Bridge.dockPeek && !dock.menuOpen
        onActivated: Bridge.dockDismiss()
    }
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
            // Parcours au clavier, seulement quand le dock a déjà le focus : les flèches passent d'un bouton à l'autre.
            focus: true
            Keys.onPressed: event => {
                if (event.key !== Qt.Key_Left && event.key !== Qt.Key_Right)
                    return;
                const next = (dock.activeFocusItem ?? this).nextItemInFocusChain(event.key === Qt.Key_Right);
                next?.forceActiveFocus(Qt.TabFocusReason);
                event.accepted = true;
            }
            opacity: dock.contentOpacity
            transform: Translate {
                y: dock.offset + (1 - dock.intro) * dock.sz(8)
            }
            // Capsule discrète qui groupe la zone système (tiroir, outils, notifications).
            Rectangle {
                id: systemCapsule
                readonly property real from: drawer.w > .5 ? drawer.x : drawerToggle.visible ? drawerToggle.x
                    : barRepeater.count > 0 ? barRepeater.itemAt(0)?.x ?? 0 : 0
                readonly property real to: {
                    let edge = 0;
                    for (let i = 0; i < barRepeater.count; i++) {
                        const item = barRepeater.itemAt(i);
                        if (item?.visible)
                            edge = Math.max(edge, item.x + item.width);
                    }
                    return edge;
                }
                visible: to > from
                x: dockRow.x + from - Appearance.padding.smaller
                width: to - from + Appearance.padding.smaller * 2
                height: Math.min(dock.sz(40), dockRow.height)
                y: dockRow.y + (dockRow.height - height) / 2
                radius: height / 2
                color: Qt.alpha(Colours.palette.m3onSurface, .06)
                border.width: 1
                border.color: Qt.alpha(Colours.palette.m3onSurface, .08)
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
                    id: startButton
                    objectName: "dockStart"
                    activeFocusOnTab: true
                    Accessible.role: Accessible.Button
                    Accessible.name: qsTr("Démarrer")
                    Accessible.onPressAction: Bridge.openTab(3)
                    Keys.onReturnPressed: Bridge.openTab(3)
                    Keys.onEnterPressed: Bridge.openTab(3)
                    Keys.onSpacePressed: Bridge.openTab(3)
                    Keys.onMenuPressed: dock.showMenu("system", {}, startButton)
                    FocusRing {
                        target: startButton
                    }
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
                        spacing: dock.sz(3)
                        Repeater {
                            model: 4
                            Rectangle {
                                width: dock.sz(10)
                                height: dock.sz(10)
                                color: Colours.palette.m3primary
                                radius: Appearance.rounding.tiny / 8
                            }
                        }
                    }
                }
                IconButton {
                    objectName: "dockRecycle"
                    implicitHeight: dock.sz(36)
                    font.pointSize: dock.sz(24) * .75
                    id: recycleButton
                    visible: dock.launcherShown("recycle")
                    icon: Bridge.settings.recycleFull ? "delete_forever" : "delete"
                    type: IconButton.Text
                    inactiveOnColour: Colours.palette.m3onSurface
                    // Retour visuel bref (accent de la palette) après un envoi à la Corbeille ; un seul Timer one-shot, rien au repos.
                    checked: recycleFlash
                    property bool recycleFlash: false
                    Accessible.name: qsTr("Corbeille")
                    Keys.onMenuPressed: dock.showMenu("recycle", {
                        name: qsTr("Corbeille")
                    }, recycleButton)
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
                    // Fichiers glissés depuis l'Explorateur ou Fichiers : envoyés à la Corbeille (action recycleFiles, confirmations
                    // Windows).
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
                    id: filesButton
                    objectName: "dockFiles"
                    implicitHeight: dock.sz(36)
                    font.pointSize: dock.sz(24) * .75
                    visible: dock.launcherShown("files")
                    icon: "folder"
                    type: IconButton.Text
                    inactiveOnColour: Colours.palette.m3onSurface
                    Accessible.name: qsTr("Files")
                    onClicked: Bridge.action("openFiles", {})
                }
                IconButton {
                    id: searchButton
                    objectName: "dockSearch"
                    implicitHeight: dock.sz(36)
                    font.pointSize: dock.sz(24) * .75
                    visible: dock.launcherShown("search")
                    icon: "search"
                    type: IconButton.Text
                    inactiveOnColour: Colours.palette.m3onSurface
                    Accessible.name: qsTr("Rechercher")
                    onClicked: Bridge.action("palette", {})
                }
                Rectangle {
                    visible: dock.launcherShown("start")
                        || dock.launcherShown("recycle")
                        || dock.launcherShown("files")
                        || dock.launcherShown("search")
                    implicitWidth: 1
                    implicitHeight: dock.sz(24)
                    color: Qt.alpha(Colours.palette.m3onSurface, .24)
                    Layout.leftMargin: dock.sepGap - dockRow.spacing
                    Layout.rightMargin: dock.sepGap - dockRow.spacing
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
                        width: dock.liveCount * dock.appPitch + (dock.pinnedCount > 0 ? dock.groupGap : 0)
                        height: dock.sz(44)
                        Repeater {
                            model: dockModel
                            StyledRect {
                                id: app
                                required property string appId
                                required property string name
                                required property bool hasWindow
                                required property bool pinned
                                required property bool active
                                required property bool attention
                                required property int count
                                required property bool leaving
                                required property int index
                                objectName: "dock-app-" + appId
                                width: dock.appTile
                                height: dock.appTile
                                radius: Appearance.rounding.normal
                                x: dock.visualIndex(index) * dock.appPitch + (index >= dock.pinnedCount
                                    && dock.pinnedCount > 0 ? dock.groupGap : 0)
                                z: dock.dragId === appId ? 10 : 0
                                // Apparition / disparition : 0 → 1 (échelle + opacité). Valeur de départ 0 seulement si le dock est en
                                // place.
                                property real presence: dock.ready && !dock.reduced ? 0 : 1
                                Behavior on presence {
                                    enabled: dock.ready && !dock.reduced
                                    Anim {
                                        duration: Appearance.anim.durations.expressiveFastEffects
                                        easing.bezierCurve: app.leaving ? Appearance.anim.curves.standardAccel
                                            : Appearance.anim.curves.emphasizedDecel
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
                                        x: dock.dragId === app.appId ? dock.dragDelta + (dock.dragIndex - dock.dropIndex) * dock.appPitch
                                            : 0
                                    },
                                    Translate {
                                        id: slide
                                    }
                                ]
                                color: fileDrop.containsDrag ? Colours.palette.m3primaryContainer : active
                                    ? Qt.alpha(Colours.palette.m3onSurface, .11) : "transparent"
                                border.width: fileDrop.containsDrag ? 2 : 0
                                border.color: Colours.palette.m3primary
                                activeFocusOnTab: !leaving
                                Accessible.role: Accessible.Button
                                Accessible.name: name
                                Accessible.onPressAction: dock.activateApp(appId, Qt.NoModifier)
                                Keys.onPressed: event => {
                                    if (event.key === Qt.Key_Menu || (event.key === Qt.Key_F10 && event.modifiers & Qt.ShiftModifier))
                                        dock.appMenu(app);
                                    else if (event.key === Qt.Key_Return || event.key === Qt.Key_Enter || event.key === Qt.Key_Space) {
                                        if (!event.isAutoRepeat)
                                            dock.activateApp(app.appId, event.modifiers);
                                    } else
                                        return;
                                    event.accepted = true;
                                }
                                FocusRing {
                                    target: app
                                    grow: 0
                                }
                                // Survol « verre » : voile et filet arrondis.
                                Rectangle {
                                    anchors.fill: parent
                                    radius: app.radius
                                    color: Qt.alpha(Colours.palette.m3onSurface, .07)
                                    border.width: 1
                                    border.color: Qt.alpha(Colours.palette.m3onSurface, .16)
                                    visible: previewHover.hovered
                                }
                                // Léger agrandissement au survol, enfoncement au clic.
                                property real iconScale: appMouse.pressed ? .9 : previewHover.hovered ? 1.1 : 1
                                Behavior on iconScale {
                                    enabled: !dock.reduced
                                    Anim {
                                        duration: Appearance.anim.durations.expressiveFastEffects
                                        easing.bezierCurve: Appearance.anim.curves.standardDecel
                                    }
                                }
                                // Fichiers glissés sur l'icône : ouverts par l'application (copie, la source n'est jamais déplacée).
                                // Rester dessus ramène sa fenêtre au premier plan, comme dans la barre Windows.
                                DropArea {
                                    id: fileDrop
                                    objectName: "dockAppDrop"
                                    anchors.fill: parent
                                    enabled: !app.leaving
                                    onEntered: drag => {
                                        if (!drag.hasUrls || !Bridge.linkTools.hasLocalFiles(drag.urls)) {
                                            drag.accepted = false;
                                            return;
                                        }
                                        drag.accept(Qt.CopyAction);
                                        dock.previewClose();
                                        if (app.hasWindow)
                                            raiseTimer.restart();
                                    }
                                    onPositionChanged: drag => drag.accept(Qt.CopyAction)
                                    onExited: raiseTimer.stop()
                                    onDropped: drop => {
                                        raiseTimer.stop();
                                        const paths = Bridge.linkTools.localPaths(drop.urls);
                                        if (paths.length === 0)
                                            return;
                                        Bridge.action("dockApp", {
                                            id: app.appId,
                                            action: "openFiles",
                                            paths: paths
                                        });
                                        drop.accept(Qt.CopyAction);
                                    }
                                }
                                Timer {
                                    id: raiseTimer
                                    interval: 600
                                    onTriggered: Bridge.action("dockApp", {
                                        id: app.appId,
                                        hwnd: dock.appData(app.appId)?.hwnd ?? 0,
                                        action: "activate"
                                    })
                                }
                                StateLayer {
                                    function onClicked() {
                                        dock.activateApp(app.appId, Qt.NoModifier);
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
                                    height: dock.sz(24)
                                    anchors.left: parent.right
                                    anchors.leftMargin: dock.sepGap
                                    anchors.verticalCenter: parent.verticalCenter
                                    color: Qt.alpha(Colours.palette.m3onSurface, .24)
                                }
                                MouseArea {
                                    id: appMouse
                                    anchors.fill: parent
                                    acceptedButtons: Qt.LeftButton
                                    preventStealing: true
                                    property real startGlobal
                                    property bool moving: false
                                    property bool held: false  // un appui long ne devient pas un clic au relâchement
                                    onPressed: mouse => {
                                        startGlobal = mapToGlobal(mouse.x, mouse.y).x;
                                        moving = false;
                                        held = false;
                                    }
                                    onPressAndHold: {
                                        held = true;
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
                                                dock.dragIndex + Math.round(delta / dock.appPitch)));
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
                                    onReleased: mouse => {
                                        if (moving)
                                            dock.commitMove();
                                        else if (!held)
                                            dock.activateApp(app.appId, mouse.modifiers);
                                    }
                                }
                                SequentialAnimation on rotation {
                                    // Pas de tremblement en effets réduits : l'échelle des durées (0.1) en ferait une vibration à ~27 Hz.
                                    running: !Appearance.reducedMotion && dock.dragId === app.appId
                                        && !(Bridge.reducedEffects || Bridge.quiet)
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
                                    anchors.verticalCenterOffset: -dock.sz(2)
                                    scale: app.iconScale
                                    width: dock.sz(32)
                                    height: dock.sz(32)
                                    // Résolution du plus grand état (survol) : l'icône reste nette.
                                    sourceSize.width: Math.ceil(36 * dock.dockScale * Screen.devicePixelRatio)
                                    sourceSize.height: Math.ceil(36 * dock.dockScale * Screen.devicePixelRatio)
                                    fillMode: Image.PreserveAspectFit
                                    asynchronous: true
                                    source: Bridge.iconUrl(app.appId, Bridge.iconRevision)
                                }
                                // Même repli que l'onglet Espaces quand l'icône manque ou ne se charge pas.
                                WorkspacesLetter {
                                    objectName: "dockAppLetter"
                                    anchors.centerIn: parent
                                    size: dock.sz(30)
                                    scale: app.iconScale
                                    name: app.name
                                    visible: appIcon.status !== Image.Ready
                                }
                                Rectangle {
                                    // Attention (FlashWindow) : quelques pulsations puis un fond d'accent fixe, jusqu'à l'activation.
                                    id: attentionGlow
                                    anchors.fill: parent
                                    radius: app.radius
                                    color: Colours.palette.m3tertiary
                                    visible: app.attention && !app.active
                                    opacity: 0.24
                                    SequentialAnimation on opacity {
                                        running: !Appearance.reducedMotion && attentionGlow.visible && !dock.reduced
                                        SequentialAnimation {
                                            loops: 3
                                            NumberAnimation {
                                                to: 0.45
                                                duration: Appearance.anim.durations.expressiveFastEffects
                                            }
                                            NumberAnimation {
                                                to: 0.12
                                                duration: Appearance.anim.durations.expressiveFastEffects
                                            }
                                        }
                                        NumberAnimation {
                                            to: 0.24
                                            duration: Appearance.anim.durations.expressiveFastEffects
                                        }
                                    }
                                }
                                Rectangle {
                                    anchors.bottom: parent.bottom
                                    anchors.horizontalCenter: parent.horizontalCenter
                                    anchors.bottomMargin: 1
                                    width: Math.round((app.active ? 18 : 6) * dock.dockScale)
                                    height: dock.sz(4)
                                    radius: height / 2
                                    color: Colours.palette.m3primary
                                    Behavior on width {
                                        enabled: dock.ready && !dock.reduced
                                        Anim {
                                            duration: Appearance.anim.durations.expressiveFastSpatial
                                            easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
                                        }
                                    }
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
                                implicitHeight: dock.sz(34)
                                font.pointSize: dock.sz(20) * .75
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
                    implicitHeight: dock.sz(34)
                    font.pointSize: dock.sz(20) * .75
                    icon: drawer.open ? "chevron_right" : "chevron_left"
                    type: IconButton.Text
                    inactiveOnColour: Colours.palette.m3onSurfaceVariant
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
                                implicitHeight: dock.sz(34)
                                font.pointSize: dock.sz(20) * .75
                                onMenuRequested: name => dock.showMenu(name, {}, barSlot)
                            }
                        }
                        Component {
                            id: trayComponent
                            DockTray {
                                settled: dock.ready
                                k: dock.dockScale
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
                                dock.barDropIndex = DockItems.dropIndex(
                                    dock.shownTools.map(id => barRepeater.itemAt(dock.barTools.indexOf(id))?.width ?? 0), dockRow.spacing,
                                    barSlot.slot, translation.x);
                            }
                        }
                    }
                }
                PeripheralBatteryPill {}
                StyledRect {
                    id: clock
                    objectName: "dockClock"
                    Layout.leftMargin: Appearance.padding.normal
                    Layout.rightMargin: Appearance.padding.smaller
                    implicitWidth: clockColumn.implicitWidth + Appearance.padding.small
                    implicitHeight: clockColumn.implicitHeight
                    radius: Appearance.rounding.small
                    color: "transparent"
                    activeFocusOnTab: true
                    Accessible.role: Accessible.Button
                    Accessible.name: qsTr("Régler la date et l'heure") + " : " + Time.format("hh:mm") + ", " + Time.format("dd MMM")
                    function toggle() {
                        dock.toggleClockPanel(clock, clockPanel.visible);
                    }
                    Accessible.onPressAction: clock.toggle()
                    Keys.onReturnPressed: clock.toggle()
                    Keys.onEnterPressed: clock.toggle()
                    Keys.onSpacePressed: clock.toggle()
                    FocusRing {
                        target: clock
                    }
                    StateLayer {
                        onPressedChanged: if (pressed)
                            dock.clockWasOpen = clockPanel.visible || Math.abs(Date.now() - clockPanel.closedAt) < 250
                        function onClicked() {
                            dock.toggleClockPanel(clock, dock.clockWasOpen);
                        }
                    }
                    Column {
                        id: clockColumn
                        anchors.centerIn: parent
                        StyledText {
                            anchors.horizontalCenter: parent.horizontalCenter
                            text: Time.format("hh:mm")
                            font.pointSize: Appearance.font.size.normal * dock.dockScale
                            font.weight: Font.Medium
                        }
                        StyledText {
                            anchors.horizontalCenter: parent.horizontalCenter
                            text: Time.format("dd MMM")
                            font.pointSize: Appearance.font.size.small * dock.dockScale
                            color: Colours.palette.m3onSurfaceVariant
                        }
                    }
                }
                // Extrémité du dock : afficher le bureau, un second appui rend les fenêtres (Win+D).
                Item {
                    id: showDesktop
                    objectName: "dockShowDesktop"
                    implicitWidth: dock.sz(10)
                    implicitHeight: dock.sz(34)
                    activeFocusOnTab: true
                    function toggle() {
                        Bridge.action("systemAction", {
                            id: "desktop"
                        });
                    }
                    Accessible.role: Accessible.Button
                    Accessible.name: qsTr("Afficher le bureau")
                    Accessible.onPressAction: showDesktop.toggle()
                    Keys.onReturnPressed: showDesktop.toggle()
                    Keys.onEnterPressed: showDesktop.toggle()
                    Keys.onSpacePressed: showDesktop.toggle()
                    FocusRing {
                        target: showDesktop
                    }
                    Rectangle {
                        anchors.centerIn: parent
                        width: showDesktopHover.hovered ? dock.sz(4) : dock.sz(2)
                        height: dock.sz(24)
                        radius: width / 2
                        color: showDesktopHover.hovered ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3onSurface, .24)
                    }
                    HoverHandler {
                        id: showDesktopHover
                        cursorShape: Qt.PointingHandCursor
                    }
                    TapHandler {
                        onTapped: showDesktop.toggle()
                    }
                    ShellToolTip {
                        visible: showDesktopHover.hovered
                        delay: 400
                        text: qsTr("Afficher le bureau")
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
        z: -1  // les zones plus précises (icônes, Corbeille) passent avant l'envoi au téléphone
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
        // Clic droit du lanceur : le menu d'application du dock, au pointeur.
        function onAppMenuRequested(entry, x, y) {
            dockMenu.openAt("app", entry, x, y);
        }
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
