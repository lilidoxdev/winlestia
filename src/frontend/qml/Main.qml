// Hôte Windows natif des vues Caelestia. Un seul état de navigation gère fermeture et focus.
import QtQuick
import QtQuick.Window
import QtQuick.Shapes
import QtQml
import Quickshell
import qs.config
import qs.services
import qs.components
import qs.modules.dashboard as Dashboard
import "winjets"
import "lock"
import "fx"
import "NoticeText.js" as NoticeText

Window {
    id: window
    title: "Winlestia · Caelestia"
    color: "transparent"
    flags: (Bridge.preview ? Qt.Window : Qt.Tool) | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint
        // Passe de rendu à blanc : fenêtre ni activable ni cible de la souris tant qu'elle est garée hors écran.
        | (warmParked ? (Qt.WindowDoesNotAcceptFocus | Qt.WindowTransparentForInput) : 0)
    property bool peek: Bridge.preview
    // édition des Winjets : le panneau ne s'ouvre pas
    readonly property bool winjetsEditing: !!Bridge.winjets && Bridge.winjets.editMode === true
    property bool edgePeek: false  // peek né d'un maintien sur le bord haut (événement shell), seul autorisé en plein écran
    property string pageMode: "dashboard"
    property bool extraOpen: false
    // Panneau réellement ouvert (tableau de bord ou onglet), distinct de l'aperçu au survol qui montre aussi la fenêtre.
    readonly property bool panelOpen: pageMode === "dashboard" ? vis.dashboard : extraOpen
    // Retient le panneau ouvert malgré la sortie du pointeur (lue par le sondeur de pointeur) : dialogue, réglages, saisie de texte.
    readonly property bool holdOpen: sessionDialog.open || pageMode === "settings"
        || !!(browser.item && (browser.item.dialogOpen || browser.item.menuOpen)) ||
        (!!activeFocusItem && activeFocusItem.cursorPosition !== undefined && String(activeFocusItem.text ?? "").length > 0)
    // Page affichée dans le Centre de contrôle : "main", "wifi", "bluetooth" ou "sound".
    property string controlsPage: "main"
    property bool wifiSampling: extraOpen && pageMode === "controls" && controlsPage === "wifi"
    onWifiSamplingChanged: subscribe()
    property int menuDuration: Math.round(
        Appearance.anim.durations.expressiveFastSpatial
        * (["audio", "microphone", "mixer", "controls"].includes(pageMode) ? .6 : 1))
    property bool audioSampling: extraOpen && (pageMode === "audio" || pageMode === "microphone" || pageMode === "mixer" ||
        (pageMode === "controls" && controlsPage === "sound"))
    onAudioSamplingChanged: subscribe()
    property bool controlsOpen: pageMode === "controls" && extraOpen
    // Hauteur cible de la palette figée le temps de son ouverture (0 = aucune ouverture en cours) ; levée à la fin de l'animation.
    property real paletteOpenTarget: 0
    property real extraHeight: {
        if (!extraOpen)
            return 0;
        const paletteBody = paletteOpenTarget > 0 && pageMode === "palette";
        return (paletteBody ? paletteOpenTarget : extraBody.implicitHeight) + 36;
    }
    // Échelle proportionnelle à l'écran (1.0 sur l'écran de référence) ; les marges de silhouette (40/20 px, voir panel_path) restent
    // fixes.
    readonly property real ui: Bridge.uiScale ?? 1
    function px(value) {
        return Math.round(value * ui);
    }
    // Plafonnée à la largeur de l'écran (moins la marge de silhouette) quelle que soit la page.
    property real contentWidth: Math.min(Math.max(px(300), Bridge.screenWidth - 80),
        pageMode === "workspace" ? Math.min(px(1220), Bridge.screenWidth - 80) :
        pageMode === "palette" ?
            (palette.item && palette.item.wide ? Math.min(px(1320), Bridge.screenWidth - 80) : px(660)) :
        pageMode === "settings" ? Math.min(px(1360), Bridge.screenWidth - 80) :
        pageMode === "clipboard" ? px(730) :
        pageMode === "tools" ? px(760) :
        pageMode === "audio" || pageMode === "microphone" ? px(650) :
        pageMode === "mixer" ? px(490) :
        pageMode === "capture" ? px(620) :
        px(450))

    // Réserve du rail social. Le rail est sa propre fenêtre collée au bord droit du même écran (Bridge.screenX/Width).
    // Seul le recouvrement réel entre le tableau de bord centré et le rail est réservé : rien ne bouge tant qu'ils ne se touchent pas ;
    // le panneau glisse alors vers la gauche (jusqu'à la marge d'écran) et seulement si cela ne suffit pas, les volets rétrécissent
    // (drawer.maxWidth, échelle minimale dans Content). Sur une très petite largeur logique, le reste recouvre le tableau de bord.
    readonly property bool railBound: pageMode === "dashboard"
    readonly property real railLeft: Bridge.screenWidth - socialRail.reservedWidth
    readonly property real dashboardOverlap: railBound ? Math.max(0, (Bridge.screenWidth + panelWidth) / 2 - railLeft) : 0
    readonly property real dashboardShift: Math.min(dashboardOverlap, Math.max(0, (Bridge.screenWidth - panelWidth) / 2 - 8))
    // L'ouverture du rail anime la réserve : panelWidth doit alors suivre le contenu mis à l'échelle image par image.
    readonly property bool railMoving: socialRail.reservedWidth > 0 && socialRail.reveal < 1
    property real panelWidth: Math.ceil((pageMode === "dashboard" ? Math.max(px(600), drawer.implicitWidth || px(854)) : contentWidth) + 40)
    property real panelHeight: Bridge.fileDragNearTop ? 0 :
        Math.ceil(Math.max(1, pageMode === "dashboard" ?
            (vis.dashboard ? drawer.implicitHeight : peek ? px(82) : 0) : extraHeight))
    // Vrai tant qu'une des deux animations (largeur, hauteur) tourne ; le passage à faux est regroupé (relance du Behavior).
    property bool widthAnimRunning: false
    property bool heightAnimRunning: false
    readonly property bool animRunning: widthAnimRunning || heightAnimRunning
    property bool animating: false
    readonly property bool profiling: Bridge.panelProfiling
    property bool profileFrame: false
    function pmark(label) {
        if (profiling)
            Bridge.panelMark(label);
    }
    function panelName() {
        if (pageMode === "dashboard")
            return ["dashboard", "media", "performance", "access"][drawer.dashState.currentTab] ?? "dashboard";
        return pageMode;
    }
    function setAnimating(value) {
        if (animating === value)
            return;
        animating = value;
        pmark(value ? "anim-start" : "anim-end");
        Bridge.setPanelAnimating(value, panelName());
    }
    onAnimRunningChanged: {
        if (animRunning)
            setAnimating(true);
        else
            Qt.callLater(() => {
                if (!window.animRunning)
                    window.setAnimating(false);
            });
    }
    // La largeur de fenêtre reste stable (large) sauf si le panneau est décalé par le rail : elle épouse alors le panneau pour rester à
    // l'écran.
    // Filets : si le Behavior ne signale jamais sa fin, ou si la fenêtre est masquée, l'état retombe à faux ; un nouveau changement de
    // running réévalue normalement. Arrêté au repos.
    Timer {
        interval: Math.max(250 * (Bridge.settings.motionScale ?? 1), window.heightDuration * (Bridge.settings.motionScale ?? 1)) + 500
        running: window.animating
        repeat: false
        onTriggered: window.setAnimating(false)
    }
    width: dashboardShift > 0 ? Math.ceil(panelWidth) + 16 : Math.max(Math.min(px(1600), Bridge.screenWidth - 16), Math.ceil(panelWidth))
    height: Math.max(Math.min(px(900), Bridge.screenHeight - Config.border.thickness), Math.ceil(panelHeight))
    Behavior on panelWidth {
        enabled: !Appearance.reducedEffects && !window.railMoving
        Anim {
            onRunningChanged: window.widthAnimRunning = running
            duration: Math.max(1, Math.round(Appearance.anim.durations.expressiveEffects * (Bridge.settings.motionScale ?? 1)))
            easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
        }
    }
    Behavior on panelHeight {
        enabled: !Appearance.reducedEffects
        Anim {
            duration: Math.max(1, Math.round(window.heightDuration * (Bridge.settings.motionScale ?? 1)))
            easing.bezierCurve: window.heightCurve
            onRunningChanged: {
                window.heightAnimRunning = running;
                if (running) {
                    if (window.tracing)
                        Bridge.trace("anim-start");
                    return;
                }
                window.paletteOpenTarget = 0;
                if (window.tracing)
                    Bridge.trace("anim-done");
            }
        }
    }
    // Filet : si aucune animation ne tourne à l'ouverture (hauteur déjà à la cible), la hauteur figée est levée ; arrêté au repos.
    Timer {
        interval: window.heightDuration + window.paletteOpenGuardMs
        running: window.paletteOpenTarget > 0
        repeat: false
        onTriggered: window.paletteOpenTarget = 0
    }
    readonly property int paletteOpenGuardMs: 400
    // Palette : ouverture courte à décélération franche (le contenu répond dès la première image), fermeture plus brève
    // encore ; les autres panneaux gardent la durée d'origine.
    readonly property int panelHeightDuration: 260
    // Préchargement du navigateur d'espaces, de la palette et de l'onde de choc dès la fin du démarrage : la première ouverture ne paie
    // plus la création.
    readonly property int warmDelay: 300
    readonly property int heightDuration: {
        if (pageMode !== "palette")
            return panelHeightDuration;
        return extraOpen ? Appearance.anim.durations.small : Appearance.anim.durations.expressiveFastEffects;
    }
    readonly property var heightCurve: {
        if (pageMode !== "palette")
            return Appearance.anim.curves.emphasizedDecel;
        return extraOpen ? Appearance.anim.curves.standardDecel : Appearance.anim.curves.emphasizedAccel;
    }
    // Trace d'ouverture opt-in (WINLESTIA_TRACE_OPEN=1, voir open_trace.py) : aucune connexion active sinon.
    readonly property bool tracing: Bridge.traceEnabled()
    property bool traceFrame: false
    Connections {
        target: window
        enabled: window.tracing && window.traceFrame
        function onFrameSwapped() {
            window.traceFrame = false;
            Bridge.trace("first-frame");
        }
    }
    Connections {
        target: window
        enabled: window.profiling && window.profileFrame
        function onFrameSwapped() {
            window.profileFrame = false;
            window.pmark("first-frame");
        }
    }
    onPanelWidthChanged: Bridge.updateSurfaces()
    onPanelHeightChanged: Bridge.updateSurfaces()
    property int dashboardTab: drawer.dashState.currentTab
    // Centré sur l'écran, décalé vers la gauche du recouvrement réel avec le rail social.
    x: warmParked ? warmParkX : Bridge.screenX + (Bridge.screenWidth - width) / 2 - dashboardShift
    y: Bridge.screenY + Math.max(Bridge.workInsetTop ?? 0, Config.border.thickness)
    // En plein écran, l'aperçu ne s'affiche qu'après un temps d'arrêt sur le bord haut (bridge_pointer) ; une ouverture voulue s'affiche
    // par-dessus le jeu.
    visible: (panelHeight > 1 && (!Bridge.screenFullscreen || pageMode !== "dashboard" || vis.dashboard || window.edgePeek)) || warmExpose
    // Passe de rendu à blanc, unique (WINLESTIA_NO_WARMRENDER=1 la coupe) : la fenêtre est exposée une fois, garée hors écran, non
    // activable et transparente aux entrées ; chaque surface lourde y rend une vraie image (attente de frameSwapped, jamais de
    // sondage) pour que swapchain, pipelines, atlas de glyphes et textures existent avant la première ouverture visible.
    // Toute ouverture réelle (ou plein écran) l'interrompt aussitôt et rend la fenêtre à ses valeurs normales.
    readonly property bool warmRenderEnabled: Bridge.warmRenderEnabled === true && !Bridge.preview
    property bool warmRunning: false
    property bool warmParked: false
    property bool warmDone: false
    property int warmStep: 0
    property int warmSavedTab: 0
    // dernier onglet écrit par la passe : seule une valeur encore égale est restaurée (sinon l'utilisateur l'a changée)
    property int warmWrote: -1
    property int warmAttempts: 0
    property int warmParkX: 0
    property real warmParkDpr: 1
    property string warmParkScreen: ""
    readonly property bool warmExpose: warmRunning && warmParked
    // panelAnimating ignoré pendant la passe (elle peut elle-même animer la largeur) ; les vraies ouvertures sont couvertes par les autres
    // signaux.
    readonly property bool warmBusy: (!warmRunning && Bridge.panelAnimating === true) || Bridge.screenFullscreen === true || peek
        || extraOpen ||
        vis.dashboard || pageMode !== "dashboard" || panelHeight > 1 || sessionDialog.open || tutorialLoader.active
    readonly property bool warmChainDone: warmStepTimer.begun && warmStepTimer.next >= warmStepTimer.loaders.length
    function warmBegin() {
        if (!warmRenderEnabled || warmDone || warmRunning || warmBusy || visible || !warmChainDone)
            return;
        warmAttempts++;
        warmSavedTab = drawer.dashState.currentTab;
        warmWrote = -1;
        warmStep = 0;
        // Hors de l'union de tous les écrans (à gauche), taille inchangée.
        const screens = Qt.application.screens;
        let minX = 0;
        for (let i = 0; i < screens.length; i++)
            minX = Math.min(minX, screens[i].virtualX);
        warmParkX = minX - width - 200;
        warmParkDpr = window.screen ? window.screen.devicePixelRatio : 1;
        warmParkScreen = window.screen ? window.screen.name : "";
        warmLog("begin");
        drawer.warm = true;
        warmRunning = true;
        warmParked = true;
        warmGuard.restart();
    }
    function warmLog(label) {
        if (profiling)
            pmark("warm-" + label + " x=" + x + " y=" + y + " w=" + width + " h=" + height + " dpr=" + (window.screen
                ? window.screen.devicePixelRatio : 0) +
                " screen=" + (window.screen ? window.screen.name : ""));
    }
    // Écran ou échelle changés depuis le début de la passe : le garage a déclenché un changement de DPI, on abandonne pour de bon.
    function warmDpiChanged() {
        return window.screen && (window.screen.name !== warmParkScreen || window.screen.devicePixelRatio !== warmParkDpr);
    }
    function warmFinish(completed) {
        if (!warmRunning)
            return;
        warmGuard.stop();
        const loaders = [tools, audio, fullMixer, capturePane, preferences, clipboard];
        for (let i = 0; i < loaders.length; i++)
            loaders[i].warmShow = false;
        drawer.warm = false;
        // Abandon par ouverture voulue (vis.dashboard) : l'onglet demandé prime ; sinon on ne restaure que si la passe en est l'auteur.
        if (warmWrote >= 0 && drawer.dashState.currentTab === warmWrote && (completed || !vis.dashboard))
            drawer.dashState.currentTab = warmSavedTab;
        warmWrote = -1;
        // D'abord masquer (exposition retirée), puis seulement rendre position et drapeaux : pas d'éclair à l'écran.
        warmRunning = false;
        warmParked = false;
        if (completed || warmAttempts >= 2)
            warmDone = true;
        warmLog("end");
    }
    // Une étape par image rendue : onglets 0..3 du tableau de bord, puis un volet à la fois (toujours à pleine opacité côté item).
    function warmAdvance() {
        if (!warmRunning)
            return;
        const loaders = [tools, audio, fullMixer, capturePane, preferences, clipboard];
        if (warmDpiChanged()) {
            warmFinish(false);
            warmDone = true;
            return;
        }
        const s = warmStep++;
        if (s < 4) {
            warmWrote = s;
            drawer.dashState.currentTab = s;
        } else {
            if (s === 4) {
                warmWrote = warmSavedTab;
                drawer.dashState.currentTab = warmSavedTab;
            }
            const prev = s - 5;
            const cur = s - 4;
            if (prev >= 0)
                loaders[prev].warmShow = false;
            if (cur >= loaders.length) {
                warmFinish(true);
                return;
            }
            loaders[cur].warmShow = true;
        }
        warmGuard.restart();
    }
    onWarmRunningChanged: Bridge.setWarmRunning(warmRunning)
    onScreenChanged: {
        warmLog("screen-changed");
        if (warmRunning && warmDpiChanged()) {
            warmFinish(false);
            warmDone = true;
        }
    }
    onWarmBusyChanged: {
        if (warmBusy) {
            warmStartTimer.stop();
            if (warmRunning)
                warmFinish(false);
        } else if (warmChainDone && !warmDone) {
            warmStartTimer.restart();
        }
    }
    Connections {
        target: window
        enabled: window.warmRunning
        function onFrameSwapped() {
            window.warmAdvance();
        }
    }
    // Filet à un coup, armé seulement pendant la passe : si aucune image n'arrive (fenêtre occultée), l'étape avance quand même.
    Timer {
        id: warmGuard
        interval: 400
        repeat: false
        onTriggered: window.warmAdvance()
    }
    // Laisse finir les chargements asynchrones du préchargement avant la passe ; un seul coup, relancé par un événement.
    Timer {
        id: warmStartTimer
        interval: 600
        repeat: false
        onTriggered: window.warmBegin()
    }
    property int servicePage: pageMode === "dashboard" ? drawer.dashState.currentTab :
        pageMode === "controls" ? 4 :
        pageMode === "clipboard" ? 6 :
        pageMode === "audio" || pageMode === "microphone" || pageMode === "mixer" ? 7 : 5
    function subscribe() {
        Bridge.subscribe(pageMode === "dashboard" ? vis.dashboard : extraOpen, servicePage);
    }
    // Centre de la palette une fois ouverte, en pixels logiques depuis le coin haut-gauche de l'écran du shell : la fenêtre est centrée
    // sur l'écran (largeur stable, ou celle de la palette si elle est plus large), le panneau en occupe le haut sur extraHeight.
    readonly property int paletteWidth: px(660)
    readonly property real paletteMargin: 80
    readonly property real paletteBodyPadding: 36
    // Hauteur estimée de la palette tant que son chargement asynchrone n'a pas fourni l'élément (titre + liste + pied).
    readonly property real paletteHeightEstimate: px(520)
    function lockWindowsExist() {
        if (Bridge.lock.locked ?? false)
            return true;
        for (let i = 0; i < lockRepeater.count; i++) {
            const entry = lockRepeater.itemAt(i);
            if (entry && (entry.lingering || entry.item))
                return true;
        }
        return false;
    }
    function fireShockwave() {
        if (lockWindowsExist()) {
            if (tracing)
                Bridge.trace("shock skipped reason=locked");
            return;
        }
        // En jeu : pas de capture d'écran ni d'effet au-dessus du plein écran.
        if (Bridge.screenFullscreen) {
            if (tracing)
                Bridge.trace("shock skipped reason=fullscreen");
            return;
        }
        const wide = palette.item && palette.item.wide;
        const panelW = Math.ceil((wide ? Math.min(px(1320), Bridge.screenWidth - paletteMargin) : paletteWidth) + 40);
        const paletteH = palette.item ? palette.item.implicitHeight : paletteHeightEstimate;
        const panelH = Math.ceil(paletteH + paletteBodyPadding);
        const winW = Math.max(Math.min(px(1600), Bridge.screenWidth - 16), panelW);
        const cx = (Bridge.screenWidth - winW) / 2 + winW / 2;
        const cy = Math.max(0, Config.border.thickness) + panelH / 2;
        shockwave.fire(window.screen, cx, cy);
    }
    Shockwave {
        id: shockwave
        shell: window
        wanted: Bridge.settings.shockwave ?? true
    }
    function openMode(mode) {
        // Un second événement palette sur la palette déjà ouverte la ferme (même chemin que Échap).
        if (mode === "palette" && extraOpen && pageMode === "palette" && visible) {
            if (tracing) {
                traceFrame = false;
                Bridge.trace("close");
            }
            Bridge.dismissPanel();
            return;
        }
        if (tracing) {
            traceFrame = mode !== "close";
            Bridge.trace("openMode " + mode);
        }
        if (profiling) {
            profileFrame = mode !== "close";
            pmark("open-request " + mode);
        }
        if (mode === "close") {
            vis.dashboard = false;
            peek = false;
            edgePeek = false;
            extraOpen = false;
            controlsPage = "main";
            subscribe();
            return;
        }
        if (mode === "toggle") {
            if (visible && pageMode === "dashboard" && vis.dashboard) {
                Bridge.dismissPanel();
                return;
            }
            mode = "dashboard";
        }
        if (mode === "dashboard" || mode === "media" || mode === "music" || mode === "performance" || mode === "access") {
            extraOpen = false;
            pageMode = "dashboard";
            // Les modes explicites choisissent leur onglet ; une ouverture simple ou une bascule garde le dernier onglet de la session.
            if (mode === "media")
                drawer.dashState.currentTab = 1;
            else if (mode === "music")
                drawer.dashState.currentTab = 0;
            else if (mode === "performance")
                drawer.dashState.currentTab = 2;
            else if (mode === "access")
                drawer.dashState.currentTab = 3;
            vis.dashboard = true;
            peek = true;
        } else {
            controlsPage = "main";
            vis.dashboard = false;
            peek = false;
            edgePeek = false;
            // Onde de choc : capture AVANT que le panneau n'apparaisse (jamais pendant la fermeture), puis la palette s'ouvre.
            if (mode.split(":")[0] === "palette" && !(extraOpen && pageMode === "palette") && !visible)
                fireShockwave();
            // Hauteur cible figée pendant l'ouverture de la palette : l'animation ne repart pas quand le chargement ou les résultats
            // changent la hauteur.
            if (mode.split(":")[0] === "palette" && !(extraOpen && pageMode === "palette"))
                paletteOpenTarget = palette.item ? palette.item.implicitHeight : paletteHeightEstimate;
            pageMode = mode.split(":")[0];
            extraOpen = true;
            if (pageMode === "palette")
                Qt.callLater(() => {
                    if (palette.item)
                        palette.item.reset();
                });
            if (pageMode === "settings" && mode === "settings:social") {
                if (preferences.item)
                    preferences.item.openSection("social");
                else
                    preferences.pendingSection = "social";
            }
            if (pageMode === "settings" && mode === "settings:bookmarks") {
                if (preferences.item)
                    preferences.item.openSection("bookmarks");
                else
                    preferences.pendingSection = "bookmarks";
            }
            if (pageMode === "settings" && mode.indexOf("settings:") === 0 && !["social", "bookmarks", "winjets"].includes(mode.slice(9))) {
                if (preferences.item)
                    preferences.item.openSection(mode.slice(9));
                else
                    preferences.pendingSection = mode.slice(9);
            }
            if (pageMode === "settings" && mode === "settings:winjets") {
                if (preferences.item)
                    preferences.item.openSection("winjets");
                else
                    preferences.pendingSection = "winjets";
            }
        }
        subscribe();
        Bridge.activate();
    }
    onVisibleChanged: {
        if (tracing) {
            traceFrame = true;
            Bridge.trace(visible ? "visible" : "hidden");
        }
        if (!visible) {
            sessionDialog.open = false;
            setAnimating(false);
        }
        subscribe();
    }
    onExtraOpenChanged: if (!extraOpen) {
        paletteOpenTarget = 0;
        sessionDialog.open = false;
        if (shockwave.active)
            shockwave.stop();
    }
    onPageModeChanged: sessionDialog.open = false
    onControlsOpenChanged: subscribe()
    Shortcut {
        sequence: "Escape"
        enabled: window.visible && !sessionDialog.open && !(browser.item && browser.item.dialogOpen)
        onActivated: {
            if (window.pageMode === "controls" && window.controlsPage !== "main")
                window.controlsPage = "main";
            else
                Bridge.dismissPanel();
        }
    }
    Shortcut {
        sequence: "Ctrl+1"
        enabled: window.visible && window.pageMode !== "settings"
        onActivated: Bridge.navigate("workspace:apps")
    }
    Shortcut {
        sequence: "Ctrl+2"
        enabled: window.visible && window.pageMode !== "settings"
        onActivated: Bridge.navigate("workspace:games")
    }
    Shortcut {
        sequence: "Ctrl+3"
        enabled: window.visible && window.pageMode !== "settings"
        onActivated: Bridge.navigate("workspace:projects")
    }
    Shortcut {
        sequence: "Ctrl+4"
        enabled: window.visible && window.pageMode !== "settings"
        onActivated: Bridge.navigate("workspace:documents")
    }
    Shortcut {
        sequence: "Ctrl+H"
        enabled: window.visible && window.pageMode !== "settings"
        onActivated: Bridge.navigate("dashboard")
    }

    PersistentProperties {
        id: vis
        property bool dashboard: false
        property bool launcher: false
    }
    Binding {
        target: Config.appearance.anim.durations
        property: "scale"
        value: Bridge.settings.motionScale ?? 1
    }
    // Tous les fonds sont dessinés une seule fois par la surface d'écran partagée ; ce fond ne comble que le manque de lisibilité (voir
    // Colours.panelFloor) sous les onglets et le contenu du panneau, dans la silhouette de panel_path (corps entre 20 px et width - 20).
    Rectangle {
        anchors.horizontalCenter: parent.horizontalCenter
        y: 0
        width: Math.max(0, window.panelWidth - 40)
        height: window.panelHeight
        bottomLeftRadius: Math.min(25, height / 2)
        bottomRightRadius: Math.min(25, height / 2)
        color: Colours.panelBacking(Screen.name)
        visible: height > 1 && color.a > 0
    }
    Dashboard.Wrapper {
        id: drawer
        maxWidth: Math.max(drawer.minWidth, Math.min(window.railBound ? railLeft - 16 - 40 : Bridge.screenWidth, Bridge.screenWidth - 80))
        maxHeight: Bridge.screenHeight - Math.max(Bridge.workInsetTop ?? 0, Config.border.thickness)
            - Math.max(Bridge.workInsetBottom ?? 0, Config.border.thickness)
        y: window.warmExpose ? 0 : Math.min(0, window.panelHeight - implicitHeight)
        anchors.horizontalCenter: parent.horizontalCenter
        visibilities: vis
        visible: window.pageMode === "dashboard" && (vis.dashboard || (!window.peek && window.panelHeight > 1) || window.warmExpose)
    }
    Dashboard.Tabs {
        anchors.top: parent.top
        anchors.topMargin: 15
        anchors.horizontalCenter: parent.horizontalCenter
        width: window.panelWidth - 70
        nonAnimWidth: width
        strip: true
        state: drawer.dashState
        visible: window.pageMode === "dashboard" && window.peek && !vis.dashboard
    }
    // Voile de confirmation de session : la silhouette du panneau (corps et arrondi bas), pas seulement son contenu.
    Item {
        anchors.horizontalCenter: parent.horizontalCenter
        width: Math.max(0, window.panelWidth - 40)
        height: window.panelHeight
        z: 100
            ConfirmDialog {
                id: sessionDialog
                cardWidth: window.px(340)
                scrimRadius: Math.min(25, parent.height / 2)
                destructive: true
                property string choice: ""
                function label(id) {
                    return id === "lock" ? qsTr("Verrouiller") :
                        id === "logout" ? qsTr("Se déconnecter") :
                        id === "sleep" ? qsTr("Mettre en veille") :
                        id === "hibernate" ? qsTr("Hibernation") :
                        id === "restart" ? qsTr("Redémarrer") :
                        id === "shutdown" ? qsTr("Éteindre") : "";
                }
                title: qsTr("%1 ?").arg(label(choice))
                message: choice === "lock" ? qsTr("Ta session sera verrouillée.")
                    : qsTr("Les modifications non enregistrées seront perdues.")
                confirmText: label(choice)
                onConfirmed: {
                    const id = choice;
                    Bridge.closePanel();
                    Bridge.action("systemAction", {
                        id: id,
                        confirmed: true
                    });
                }
            }
    }
    Item {
        id: extraBody
        anchors.top: parent.top
        anchors.topMargin: 18
        anchors.horizontalCenter: parent.horizontalCenter
        width: window.panelWidth - 80
        implicitHeight: Math.max(sessionDialog.open ? px(260) : 0, window.warmExpose ? px(400) : 0,
            window.pageMode === "workspace" ? browser.implicitHeight :
            window.pageMode === "palette" ? palette.implicitHeight :
            window.pageMode === "settings" ? preferences.implicitHeight :
            window.pageMode === "clipboard" ? clipboard.implicitHeight :
            window.pageMode === "tools" ? tools.implicitHeight :
            window.pageMode === "audio" || window.pageMode === "microphone" ? audio.implicitHeight :
            window.pageMode === "mixer" ? fullMixer.implicitHeight :
            window.pageMode === "capture" ? capturePane.implicitHeight :
            controls.implicitHeight)
        visible: window.pageMode !== "dashboard" || window.warmExpose
        clip: true
        opacity: window.extraOpen || window.warmExpose ? 1 : 0
        Behavior on opacity {
            enabled: !Appearance.reducedEffects && !window.warmRunning
            Anim {
                duration: Appearance.anim.durations.small
            }
        }
        WindowsControls {
            id: controls
            width: parent.width
            visible: window.pageMode === "controls"
            page: window.controlsPage
            onRequestPage: name => window.controlsPage = name
        }
        Timer {
            id: warmTimer
            interval: window.warmDelay
            running: true
            repeat: false
            onTriggered: {
                browser.warm = true;
                palette.warm = true;
                shockwave.warm();
                warmStepTimer.begun = true;
                warmStepTimer.start();
            }
        }
        // Préchargement échelonné et unique (un panneau par passage, jamais répété) des panneaux lourds restants ; différé pendant
        // une animation de panneau ou un plein écran, et arrêté une fois la liste épuisée.
        Timer {
            id: warmStepTimer
            property int next: 0
            readonly property var loaders: [tools, audio, capturePane, preferences, clipboard, fullMixer]
            interval: 120
            repeat: false
            readonly property bool blocked: Bridge.panelAnimating === true || Bridge.screenFullscreen === true
            property bool begun: false
            function resume() {
                if (begun && !blocked && next < loaders.length)
                    restart();
            }
            onTriggered: {
                // Bloqué : on s'arrête (aucune boucle d'attente) ; la reprise vient des signaux de Connections ci-dessous.
                if (blocked)
                    return;
                loaders[next].warm = true;
                next++;
                if (next < loaders.length)
                    start();
                else
                    warmStartTimer.restart();
            }
        }
        Connections {
            target: Bridge
            function onScreenFullscreenChanged() {
                warmStepTimer.resume();
            }
            function onPanelAnimatingChanged() {
                warmStepTimer.resume();
            }
        }
        PaneLoader {
            id: tools
            want: window.pageMode === "tools"
            asynchronous: !want
            sourceComponent: ToolsPane {}
        }
        PaneLoader {
            id: audio
            want: window.pageMode === "audio" || window.pageMode === "microphone"
            asynchronous: !want
            sourceComponent: AudioPane {
                microphone: window.pageMode === "microphone"
            }
        }
        PaneLoader {
            id: fullMixer
            want: window.pageMode === "mixer"
            asynchronous: !want
            sourceComponent: MixerPane {
                standalone: true
                onDismiss: Bridge.dismissPanel()
            }
        }
        PaneLoader {
            id: capturePane
            want: window.pageMode === "capture"
            asynchronous: !want
            sourceComponent: CapturePane {}
        }
        PaneLoader {
            id: browser
            want: window.pageMode === "workspace"
            asynchronous: true
            sourceComponent: WorkspaceBrowser {}
        }
        PaneLoader {
            id: palette
            want: window.pageMode === "palette"
            asynchronous: true
            sourceComponent: PalettePane {}
            onLoaded: {
                if (window.tracing)
                    Bridge.trace("palette-loaded");
                if (want)
                    item.reset();
                else
                    // Préchargement : mêmes résultats vides que l'ouverture (sans le focus), la hauteur est définitive avant la première
                    // ouverture.
                    Bridge.searchPalette("");
            }
        }
        PaneLoader {
            id: preferences
            want: window.pageMode === "settings"
            asynchronous: !want
            property string pendingSection: ""
            sourceComponent: ShellPreferences {}
            onLoaded: if (pendingSection !== "") {
                item.openSection(pendingSection);
                pendingSection = "";
            }
        }
        PaneLoader {
            id: clipboard
            want: window.pageMode === "clipboard"
            asynchronous: !want
            sourceComponent: ClipboardPane {}
        }
        Connections {
            target: Bridge
            function onSessionRequested(id) {
                sessionDialog.choice = id;
                sessionDialog.open = true;
            }
        }
    }
    // Panneaux paresseux conservés : instanciés au premier affichage, puis gardés chargés.
    // Espace et Palette sont aussi préchargés en asynchrone après l'inactivité.
    component PaneLoader: Loader {
        property bool want: false
        property bool once: false
        property bool warm: false
        property bool warmShow: false  // passe de rendu à blanc : visible sans être voulu
        width: parent.width
        visible: (want || warmShow) && item !== null
        active: want || once || warm
        onWantChanged: if (want)
            once = true
        Component.onCompleted: if (want)
            once = true
    }
    Connections {
        target: drawer.dashState
        function onCurrentTabChanged() {
            window.subscribe();
        }
    }
    Connections {
        target: Bridge
        function onNavigationRequested(mode) {
            if (mode !== "close" && window.winjetsEditing)
                return;
            window.openMode(mode);
        }
        function onTabRequested(index) {
            if (window.winjetsEditing)
                return;
            window.pageMode = "dashboard";
            window.extraOpen = false;
            drawer.dashState.currentTab = index;
            vis.dashboard = true;
            window.peek = true;
            window.subscribe();
            Bridge.activate();
        }
        function onShellEvent(event) {
            if (event === "peek" && !vis.dashboard && !window.extraOpen && !window.winjetsEditing) {
                window.pageMode = "dashboard";
                window.peek = true;
                window.edgePeek = true;
            }
        }
        function onNoticeChanged() {
            noticeTimer.restart();
        }
        // Panneau fermé : l'avis du moteur (échec d'une action) passe par une petite fenêtre à part.
        function onEngineNotice(text) {
            if (window.panelOpen)
                return;
            if (!window.noticeBlocked) {
                window.showNotice(text);
            } else if (NoticeText.important(text)) {
                window.heldNotice = text;
                window.heldAt = Date.now();
            }
        }
    }
    // Jeu ou plein écran : rien par-dessus. Le dernier avis important attend la sortie, trois minutes au plus, sans minuteur.
    readonly property bool noticeBlocked: Bridge.screenFullscreen === true || Bridge.quiet === true
    property string heldNotice: ""
    property real heldAt: 0
    function showNotice(text) {
        noticeOsdLoader.active = true;
        noticeOsdLoader.item.show(text);
    }
    onNoticeBlockedChanged: {
        if (noticeBlocked) {
            const osd = noticeOsdLoader.item;
            // Un avis important coupé par l'arrivée du jeu est gardé pour la sortie.
            if (osd && osd.visible && NoticeText.important(osd.lastText)) {
                heldNotice = osd.lastText;
                heldAt = osd.lastAt;
            }
            if (osd)
                osd.hide();
            return;
        }
        const text = heldNotice;
        heldNotice = "";
        if (text && !panelOpen && Date.now() - heldAt < 180000)
            showNotice(text);
    }
    Timer {
        id: noticeTimer
        interval: 5000
    }
    StyledRect {
        anchors.bottom: parent.bottom
        anchors.bottomMargin: window.height - window.panelHeight + 14
        anchors.horizontalCenter: parent.horizontalCenter
        width: Math.min(window.panelWidth - 80, window.px(640))
        height: noticeLabel.implicitHeight + 22
        radius: Appearance.rounding.normal
        color: Colours.palette.m3surfaceContainerHighest
        border.width: 1
        border.color: Colours.palette.m3outlineVariant
        opacity: noticeTimer.running ? 1 : 0
        visible: opacity > .01
        Behavior on opacity {
            enabled: !Appearance.reducedEffects
            Anim {
                duration: Appearance.anim.durations.small
            }
        }
        StyledText {
            id: noticeLabel
            anchors.centerIn: parent
            width: parent.width - 26
            text: NoticeText.localized(Bridge.notice)
            wrapMode: Text.Wrap
            font.pointSize: Appearance.font.size.small
        }
    }
    Loader {
        id: recycleLoader
        property bool once: false
        active: Bridge.fileDragNearTop || once
        onLoaded: once = true
        sourceComponent: RecycleDrop {}
    }
    Repeater {
        model: Bridge.frameScreens
        delegate: Item {
            id: frameHolder
            required property var modelData
            ScreenFrame {
                modelData: frameHolder.modelData
            }
            Instantiator {
                model: 1
                active: Bridge.settings.desktopLogo ?? false
                delegate: DesktopLogo {
                    modelData: frameHolder.modelData
                }
            }
        }
    }
    // Écran de verrouillage : n'existe que verrouillé (et le temps de l'animation de sortie).
    Repeater {
        id: lockRepeater
        model: Bridge.frameScreens
        delegate: Loader {
            id: lockLoader
            required property var modelData
            required property int index
            property bool lingering: false
            active: (Bridge.lock.locked ?? false) || lingering
            onLoaded: lingering = true
            sourceComponent: LockScreen {
                modelData: lockLoader.modelData
                primary: lockLoader.index === 0
                screenIndex: lockLoader.index
                onClosed: lockLoader.lingering = false
            }
        }
    }
    CaptureWindow {}
    DictationOverlay {
        dock: bottomDock
    }
    Loader {
        id: wallpaperSwitcher
        active: false
        sourceComponent: WallpaperSwitcher {
            onCloseRequested: wallpaperSwitcher.active = false
        }
    }
    Loader {
        id: windowOverview
        active: false
        sourceComponent: WindowOverview {
            onCloseRequested: windowOverview.active = false
        }
    }
    // Chargée d'avance (affichage immédiat) ; cachée, elle ne contient rien et ne fait rien.
    Loader {
        asynchronous: true
        sourceComponent: AltTab {}
    }
    Connections {
        target: Bridge
        function onShellEvent(event) {
            if (event === "wallpaper-switcher")
                wallpaperSwitcher.active = !wallpaperSwitcher.active;
            else if (event === "overview")
                windowOverview.active = !windowOverview.active;
        }
    }
    // Un seul retour visuel : la Pilule quand elle est réglée et pas en silence, sinon l'indicateur du bord droit.
    readonly property bool pillShown: (Bridge.settings.pill ?? true) && !Bridge.quiet
    Loader {
        id: osdLoader
        active: (Bridge.settings.osd ?? true) && !window.pillShown
        sourceComponent: Osd {
            // Le dock social déployé occupe le bord droit : le curseur se range à côté.
            sideInset: socialRail.visible ? socialRail.inset + socialRail.contentBump - socialRail.offset + 10 : 0
        }
    }
    Loader {
        id: noticeOsdLoader
        active: false
        sourceComponent: NoticeOsd {}
    }
    Loader {
        id: livePillLoader
        objectName: "livePillLoader"
        active: window.pillShown
        sourceComponent: LivePill {}
    }
    // Cartes Winjets du bureau (fenêtres natives sous les autres fenêtres) ; rien tant qu'il n'y a pas d'instance.
    WinjetLayer {
        id: winjetLayer
    }
    Dock {
        id: bottomDock
        objectName: "bottomDock"
    }
    // Carte Winlestia Link : fenêtre chargée seulement tant qu'une demande attend une réponse ou qu'une réception est affichée.
    Loader {
        active: Bridge.link.hasIncoming === true
        sourceComponent: LinkPairPrompt {}
    }
    SocialRail {
        id: socialRail
    }
    BookmarksRail {
        id: bookmarksRail
    }
    // Visite guidée du premier lancement : rien n'est chargé tant qu'elle ne tourne pas.
    Loader {
        id: tutorialLoader
        objectName: "tutorialLoader"
        active: false
        // Dock posé et rendu à blanc passé : la visite peut s'ouvrir (signal unique, sans minuteur).
        readonly property bool shellReady: bottomDock.ready && !window.warmRunning
            && (!window.warmRenderEnabled || window.warmDone || window.warmAttempts > 0 || window.visible)
        onShellReadyChanged: if (shellReady)
            Bridge.tutorialShellReady()
        Component.onCompleted: if (shellReady)
            Bridge.tutorialShellReady()
        onLoaded: item.closeRequested.connect(() => tutorialLoader.active = false)
        // Echec de chargement : noté au journal, sans marquer la visite comme vue ni la relancer en boucle.
        onStatusChanged: if (status === Loader.Error) {
            active = false;
            Bridge.tutorialFailed("Tutorial.qml ne se charge pas");
        }
    }
    Connections {
        target: Bridge
        function onTutorialRequested() {
            tutorialLoader.setSource(Qt.resolvedUrl("Tutorial.qml"), {
                panel: window,
                dock: bottomDock,
                social: socialRail,
                bookmarks: bookmarksRail,
                overview: windowOverview
            });
            tutorialLoader.active = true;
        }
        function onTutorialAborted() {
            if (tutorialLoader.item)
                tutorialLoader.item.cleanup();
            tutorialLoader.active = false;
        }
    }
}
