// Menus du dock : fenêtre indépendante et bornée, jamais une surface d'entrée plein écran qui capterait les clics.
import QtQuick
import QtQuick.Window
import QtQuick.Templates as T
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.services
import qs.config

Window {
    id: menu
    title: "Winlestia · Menu du dock"
    transientParent: null
    flags: Qt.Tool | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint
    color: "transparent"
    // La largeur suit l'échelle de l'interface comme le texte, sinon les libellés se coupent.
    width: kind === "desktop" ? Math.max(300, Appearance.px(346)) : kind === "stop" ? Math.max(300, Appearance.px(346))
        : kind === "running" ? Math.max(440, Appearance.px(508))
        : Math.max(390, Appearance.px(450))
    height: Math.min(maxWindowHeight, body.implicitHeight + 2 * pad)
    readonly property int maxWindowHeight: Math.min(Appearance.px(760), Bridge.screenHeight - Appearance.px(120))
    // Coins imbriqués : rayon intérieur = rayon extérieur − marge.
    readonly property int outerRadius: Appearance.rounding.large
    readonly property int pad: Appearance.px(8)
    readonly property int innerRadius: Math.max(0, outerRadius - pad)
    property real reveal: 1
    property string kind: "app"
    property var entry: ({})
    property bool fromRunning: false
    property bool backgroundTab: false
    property string powerChoice: ""
    property bool uninstallKeepData: true
    property real anchorX: 0
    property real anchorY: 0
    function openAt(type, data, px, py) {
        if (type === "running")
            Bridge.action("runningRefresh", {});
        fromRunning = type === "running";
        kind = type;
        powerChoice = "";
        uninstallKeepData = true;
        backgroundTab = false;
        entry = data ?? ({});
        anchorX = px;
        anchorY = py;
        // Un seul panneau flottant à la fois (comme Caelestia) : le menu peut atteindre le haut de l'écran et recouvrir les onglets.
        if (Bridge.window?.panelOpen)
            Bridge.closePanel();
        position();
        clearRows();
        visible = true;
        if (!Appearance.reducedEffects)
            openAnim.restart();
        syncRows(true);
        settleTimer.restart();
        requestActivate();
    }
    function position() {
        x = Math.max(Bridge.screenX + 8, Math.min(anchorX - width / 2, Bridge.screenX + Bridge.screenWidth - width - 8));
        y = Math.max(Bridge.screenY + 8, anchorY - height - 8);
    }
    // Le panneau du haut qui s'ouvre (tableau de bord, onglets) ferme le menu au lieu de s'y superposer.
    Connections {
        target: Bridge.window
        enabled: menu.visible
        function onPanelOpenChanged() {
            if (Bridge.window?.panelOpen)
                menu.visible = false;
        }
    }
    onHeightChanged: if (visible)
        position()
    onWidthChanged: if (visible)
        position()
    // Se ferme quand une autre fenêtre prend le focus (événementiel) ; le sondage du pointeur
    // ci-dessous ne couvre que les clics sans changement de focus (ex. le dock lui-même).
    property bool wasActive: false
    onActiveChanged: {
        if (active)
            wasActive = true;
        else if (visible && wasActive) {
            wasActive = false;
            visible = false;
        }
    }
    onVisibleChanged: if (!visible) {
        wasActive = false;
        powerChoice = "";
        disarm();
        rowsHeld = false;
        settleTimer.stop();
        clearRows();
    }
    onKindChanged: {
        disarm();
        if (kind === "running")
            syncRows(true);
    }
    onBackgroundTabChanged: {
        disarm();
        clearRows();
        syncRows(true);
        settleTimer.restart();
        if (!Appearance.reducedEffects)
            tabFade.restart();
    }
    // Vide la liste sans transition (les glissements ne servent qu'aux changements d'un relevé à l'autre).
    function clearRows() {
        rowsAnimated = false;
        rowsModel.clear();
    }
    function setSort(key) {
        if (sortKey === key)
            return;
        sortKey = key;
        disarm();
        syncRows(true);
    }
    // Liste de tâches de la vue « running » : lignes mises à jour en place (jamais recréées) pour garder survol, bouton armé et icônes.
    // Applications en cours + icônes de notification sans processus connu (une ligne d'arrière-plan chacune : toute application de la
    // zone de notification apparaît).
    readonly property var liveApps: {
        const stats = Bridge.taskbarStats ?? {};
        const apps = Array.from(Bridge.runningApps ?? [], a => Object.assign({}, a, {
            cpu: stats[a.id]?.cpu ?? 0,
            mem: stats[a.id]?.mem ?? 0
        }));
        const owned = {};
        for (const app of apps)
            if (app.trayKey)
                owned[app.trayKey] = true;
        for (const icon of Array.from(Bridge.trayIcons ?? []))
            if (!owned[icon.key] && !icon.hidden)
                apps.push({
                    id: "tray:" + icon.key,
                    name: icon.name || icon.tip,
                    background: true,
                    canStop: false,
                    cpu: 0,
                    mem: 0,
                    procs: 0,
                    trayKey: icon.key,
                    trayOnly: true
                });
        return apps;
    }
    onLiveAppsChanged: syncRows(false)
    function trayOf(key) {
        return key ? Array.from(Bridge.trayIcons ?? []).find(t => t.key === key) : undefined;
    }
    // Clic natif sur l'icône de notification de la ligne. Le menu n'est jamais masqué avant : il se referme tout seul en perdant
    // l'activation (onActiveChanged) quand l'application prend le premier plan ; closeLate ne sert que si rien ne l'a prise.
    function trayClick(key, kind) {
        if (!key)
            return false;
        Bridge.action("trayClick", {
            key: key,
            kind: kind
        });
        closeLate.restart();
        return true;
    }
    Timer {
        id: closeLate
        interval: 1500
        repeat: false
        onTriggered: if (menu.visible && menu.active)
            menu.visible = false
    }
    // Ouverture courte depuis l'icône (aucune animation au repos ni en effets réduits).
    NumberAnimation {
        id: openAnim
        target: menu
        property: "reveal"
        from: 0
        to: 1
        duration: Appearance.anim.durations.expressiveFastEffects
        easing.type: Easing.BezierSpline
        easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
    }
    // Fondu au changement d'onglet : la liste est reconstruite, pas animée ligne par ligne.
    NumberAnimation {
        id: tabFade
        target: runningBox
        property: "opacity"
        from: 0
        to: 1
        duration: Appearance.anim.durations.small
        easing.type: Easing.BezierSpline
        easing.bezierCurve: Appearance.anim.curves.standard
    }
    // Tailles structurelles de la vue « running » (sans jeton Appearance équivalent).
    readonly property int taskRowHeight: 54
    readonly property int taskIconSize: 30
    readonly property int taskCpuWidth: Math.max(76, Appearance.px(88))
    readonly property int taskMemWidth: Math.max(64, Appearance.px(88))
    readonly property int taskFiguresWidth: taskCpuWidth + Appearance.spacing.small + taskMemWidth
    readonly property int taskStopSize: 32
    readonly property int taskListSpacing: 4
    readonly property int taskHeaderHeight: 26
    readonly property int taskEmptyHeight: 120
    property string armedId: ""
    property bool rowsHeld: false
    property bool rowsAnimated: false
    property string sortKey: "mem"
    property real maxMem: 0
    property real maxCpu: 0
    property real sumCpu: 0
    property real sumMem: 0
    property int runningCount: 0
    property int backgroundCount: 0
    ListModel {
        id: rowsModel
    }
    Timer {
        id: refreshTimer
        interval: 2000
        repeat: true
        running: menu.visible && menu.kind === "running"
        onTriggered: Bridge.action("runningRefresh", {})
    }
    // Les transitions ne s'activent qu'une fois la liste initiale posée : rien ne glisse à l'ouverture ni au changement d'onglet.
    Timer {
        id: settleTimer
        interval: 150
        repeat: false
        onTriggered: menu.rowsAnimated = true
    }
    Timer {
        id: armTimer
        interval: 3000
        repeat: false
        onTriggered: menu.armedId = ""
    }
    function arm(id) {
        armedId = id;
        armTimer.restart();
    }
    function disarm() {
        armedId = "";
        armTimer.stop();
    }
    function stopRow(id, isBackground) {
        if (armedId !== id) {
            arm(id);
            return;
        }
        disarm();
        const app = (Bridge.runningApps ?? []).find(a => a.id === id);
        Bridge.action("dockApp", {
            id: id,
            hwnd: app?.hwnd ?? 0,
            action: isBackground ? "stop" : "closeAll",
            confirmed: true
        });
    }
    function fmtCpu(value) {
        return value < 0.1 ? "—" : (value >= 10 ? Math.round(value) : value.toFixed(1).replace(".", ",")) + " %";
    }
    function fmtMem(mb) {
        return mb <= 0 ? "—" : mb >= 1024 ? (mb / 1024).toFixed(1).replace(".", ",") + " Go" : Math.round(mb) + " Mo";
    }
    function rowSub(app) {
        if (app.background)
            return (app.procs ?? 0) > 1 ? qsTr("%1 processus").arg(app.procs) : "";
        const windows = app.windows ?? [];
        return (app.count ?? 0) > 1 ? qsTr("%1 fenêtres").arg(app.count) : windows.length === 1 ? windows[0].title ?? "" : "";
    }
    function rowData(app) {
        return {
            rid: app.id,
            name: app.name ?? "",
            sub: rowSub(app),
            canStop: !!app.canStop,
            isBackground: !!app.background,
            trayKey: app.trayKey ?? "",
            trayOnly: !!app.trayOnly,
            trayIcon: trayOf(app.trayKey)?.icon ?? "",
            cpu: app.cpu ?? 0,
            mem: app.mem ?? 0
        };
    }
    // Ordre par usage, sur des valeurs arrondies (CPU à l'entier, mémoire à 10 Mo) pour que le bruit d'un échantillon ne réordonne pas.
    function rowOrder(a, b) {
        const cpu = Math.round(b.cpu ?? 0) - Math.round(a.cpu ?? 0);
        const mem = Math.round((b.mem ?? 0) / 10) - Math.round((a.mem ?? 0) / 10);
        return (sortKey === "cpu" ? cpu || mem : mem || cpu) || (a.name ?? "").localeCompare(b.name ?? "");
    }
    function syncRows(force) {
        if (!visible || kind !== "running")
            return;
        const all = liveApps ?? [];
        runningCount = all.filter(a => !a.background).length;
        backgroundCount = all.length - runningCount;
        const fresh = all.filter(a => !!a.background === backgroundTab);
        const byId = {};
        for (const app of fresh)
            byId[app.id] = app;
        for (let i = rowsModel.count - 1; i >= 0; i--)
            if (!byId[rowsModel.get(i).rid])
                rowsModel.remove(i);
        if (armedId !== "" && !byId[armedId])
            disarm();
        const known = {};
        for (let i = 0; i < rowsModel.count; i++) {
            const current = rowsModel.get(i);
            known[current.rid] = true;
            const next = rowData(byId[current.rid]);
            for (const key in next)
                if (current[key] !== next[key])
                    rowsModel.setProperty(i, key, next[key]);
        }
        const wanted = fresh.slice().sort(rowOrder);
        if (!force && (rowsHeld || armedId !== "")) {
            for (const app of wanted)
                if (!known[app.id])
                    rowsModel.append(rowData(app));
        } else {
            for (let i = 0; i < wanted.length; i++) {
                let at = -1;
                for (let j = i; j < rowsModel.count; j++)
                    if (rowsModel.get(j).rid === wanted[i].id) {
                        at = j;
                        break;
                    }
                if (at < 0)
                    rowsModel.insert(i, rowData(wanted[i]));
                else if (at !== i)
                    rowsModel.move(at, i, 1);
            }
        }
        let cpu = 0, mem = 0, mostMem = 0, mostCpu = 0;
        for (const app of fresh) {
            cpu += app.cpu ?? 0;
            mem += app.mem ?? 0;
            mostMem = Math.max(mostMem, app.mem ?? 0);
            mostCpu = Math.max(mostCpu, app.cpu ?? 0);
        }
        sumCpu = Math.min(100, cpu);
        sumMem = mem;
        maxMem = mostMem;
        maxCpu = mostCpu;
    }
    function powerLabel(id) {
        return id === "logout" ? qsTr("Se déconnecter") : id === "sleep" ? qsTr("Mettre en veille") : id === "hibernate"
            ? qsTr("Hibernation") : id === "restart" ? qsTr("Redémarrer") : id === "shutdown" ? qsTr("Éteindre") : "";
    }
    function closeDesktop() {
        const index = (entry.index ?? 0) + 1;
        visible = false;
        Bridge.action("desktopClose", {
            index: index
        });
    }
    Timer {
        id: focusCheck
        objectName: "outsideClickTimer"
        interval: 100
        repeat: true
        running: menu.visible
        onTriggered: if (Bridge.menuOutsideClick(menu.x, menu.y, menu.width, menu.height))
            menu.visible = false
    }
    Shortcut {
        sequence: "Escape"
        enabled: menu.visible
        // Depuis la confirmation d'arrêt, Échap revient au menu de l'application.
        onActivated: if (menu.kind === "stop")
            menu.kind = "app";
        else
            menu.visible = false
    }
    function selectEntry(data) {
        entry = data;
        kind = "app";
    }
    function appAction(action, hwnd) {
        if (action === "stop" && kind !== "stop") {
            kind = "stop";
            return;
        }
        const selected = entry;
        if (fromRunning)
            kind = "running";
        else
            visible = false;
        Bridge.action("dockApp", {
            id: selected.id,
            hwnd: hwnd ?? selected.hwnd ?? 0,
            action: action,
            confirmed: action === "stop"
        });
    }
    function jumpAction(category, index, title) {
        const selected = entry;
        if (fromRunning)
            kind = "running";
        else
            visible = false;
        Bridge.action("dockApp", {
            id: selected.id,
            action: "jumpItem",
            c: category,
            i: index,
            title: title ?? ""
        });
    }
    // Menu Windows regroupé : mêmes entrées, rangées par famille.
    readonly property var systemGroups: [
        {
            title: qsTr("Session"),
            ids: ["power", "desktop"]
        },
        {
            title: qsTr("Outils système"),
            ids: ["apps", "explorer", "settings", "control", "taskmgr", "events", "system", "devices", "network", "disks", "computer"]
        },
        {
            title: "Winlestia",
            ids: ["terminal", "terminalAdmin", "winjets", "run"]
        }
    ]
    readonly property var groupedSystemItems: systemGroups.reduce((rows, group) => rows.concat(group.ids.map((id, i) =>
        Object.assign({
            title: i === 0 ? group.title : ""
        }, systemItems.find(item => item.id === id)))), [])
    readonly property var systemItems: [
        {
            id: "apps",
            text: qsTr("Applications installées"),
            icon: "apps"
        },
        {
            id: "power",
            text: qsTr("Alimentation et veille"),
            icon: "power_settings_new"
        },
        {
            id: "events",
            text: qsTr("Observateur d’événements"),
            icon: "event_note"
        },
        {
            id: "system",
            text: qsTr("Informations système"),
            icon: "info"
        },
        {
            id: "devices",
            text: qsTr("Gestionnaire de périphériques"),
            icon: "devices"
        },
        {
            id: "network",
            text: qsTr("Connexions réseau"),
            icon: "lan"
        },
        {
            id: "disks",
            text: qsTr("Gestion des disques"),
            icon: "storage"
        },
        {
            id: "computer",
            text: qsTr("Gestion de l’ordinateur"),
            icon: "desktop_windows"
        },
        {
            id: "terminal",
            text: qsTr("Terminal Winlestia"),
            icon: "terminal"
        },
        {
            id: "terminalAdmin",
            text: qsTr("Terminal Winlestia — administrateur"),
            icon: "admin_panel_settings"
        },
        {
            id: "taskmgr",
            text: qsTr("Gestionnaire des tâches"),
            icon: "monitoring"
        },
        {
            id: "settings",
            text: qsTr("Paramètres Windows"),
            icon: "settings"
        },
        {
            id: "control",
            text: qsTr("Panneau de configuration"),
            icon: "tune"
        },
        {
            id: "explorer",
            text: qsTr("Explorateur de fichiers"),
            icon: "folder_open"
        },
        {
            id: "winjets",
            text: qsTr("Ajouter un Winjet"),
            icon: "widgets"
        },
        {
            id: "run",
            text: qsTr("Exécuter / rechercher"),
            icon: "search"
        },
        {
            id: "desktop",
            text: qsTr("Afficher le bureau"),
            icon: "desktop_windows"
        }
    ]
    // Liste de raccourcis native de l'application (catégories + tâches) aplatie en lignes : en-tête, élément ou séparateur.
    readonly property var jumpRows: {
        const rows = [];
        for (const [c, category] of (entry.jump ?? []).entries()) {
            rows.push({
                kind: "header",
                group: category.kind,
                text: category.name || (category.kind === 2 ? qsTr("Tâches") : category.kind === 1 ? qsTr("Récents") : "")
            });
            for (const item of category.items)
                rows.push(item.sep ? {
                    kind: "sep"
                } : {
                    kind: "item",
                    c: c,
                    group: category.kind,
                    i: item.i,
                    text: item.title
                });
        }
        if (rows.length > 0)
            rows.push({
                kind: "sep"
            });
        return rows;
    }
    readonly property var appItems: [
        {
            id: "open",
            short: entry.launcher ? qsTr("Ouvrir") : qsTr("Nouvelle fenêtre"),
            text: entry.launcher ? qsTr("Ouvrir") : qsTr("Ouvrir une nouvelle fenêtre"),
            icon: "open_in_new"
        },
        {
            id: "admin",
            text: qsTr("Exécuter en administrateur"),
            icon: "admin_panel_settings"
        },
        {
            id: "pin",
            short: entry.pinned ? qsTr("Détacher") : qsTr("Épingler"),
            text: entry.pinned ? qsTr("Détacher de la barre des tâches") : qsTr("Épingler à la barre des tâches"),
            icon: "keep"
        },
        {
            id: "favorite",
            short: qsTr("Favori"),
            text: entry.favorite ? qsTr("Retirer des favoris") : qsTr("Ajouter aux favoris et au dock"),
            icon: "star"
        },
        {
            id: "reveal",
            short: qsTr("Emplacement"),
            text: qsTr("Afficher dans l’Explorateur"),
            icon: "folder_open"
        },
        {
            id: "minimize",
            text: qsTr("Réduire la fenêtre"),
            icon: "remove",
            window: true
        },
        {
            id: "maximize",
            text: qsTr("Agrandir la fenêtre"),
            icon: "crop_square",
            window: true
        },
        {
            id: "close",
            text: qsTr("Fermer cette fenêtre"),
            icon: "close",
            window: true
        },
        {
            id: "closeAll",
            text: qsTr("Fermer toutes les fenêtres (") + (entry.count ?? 0) + ")",
            icon: "close_fullscreen",
            window: true
        },
        {
            id: "stop",
            text: qsTr("Arrêter l’application…"),
            icon: "stop_circle",
            stop: true
        }
    ].filter(item => (!entry.launcher || ["open", "admin", "reveal", "pin"].includes(item.id)) && (!item.window || (entry.count ?? 0) > 0)
        && (!item.stop || entry.canStop) && (item.id !== "admin"
        || entry.canElevate !== false))
    readonly property var quickItems: appItems.filter(item => !!item.short)
    readonly property var closingIds: ["close", "closeAll", "stop"]
    readonly property var listItems: appItems.filter(item => !item.short && !closingIds.includes(item.id) && !stateIds.includes(item.id))
    readonly property var stateIds: ["minimize", "maximize"]
    readonly property var stateItems: appItems.filter(item => stateIds.includes(item.id))
    readonly property var closingItems: appItems.filter(item => closingIds.includes(item.id))
    readonly property var powerItems: powerChoice === "" ? [
        {
            id: "lock",
            text: qsTr("Verrouiller"),
            icon: "lock"
        },
        {
            id: "logout",
            text: qsTr("Se déconnecter"),
            icon: "logout"
        },
        {
            id: "sleep",
            text: qsTr("Mettre en veille"),
            icon: "bedtime"
        },
        {
            id: "hibernate",
            text: qsTr("Hibernation"),
            icon: "downloading"
        },
        {
            id: "restart",
            text: qsTr("Redémarrer"),
            icon: "restart_alt"
        },
        {
            id: "shutdown",
            text: qsTr("Éteindre"),
            icon: "power_settings_new"
        },
        {
            id: "quitWinlestia",
            text: qsTr("Fermer Winlestia"),
            icon: "exit_to_app"
        }
    ].filter(item => item.id !== "hibernate" || Bridge.hibernateAvailable) : powerChoice === "uninstall" ? [] : [
        {
            id: "confirm",
            text: qsTr("Confirmer"),
            icon: "check"
        },
        {
            id: "cancel",
            text: qsTr("Annuler"),
            icon: "close"
        }
    ]
    function powerAction(id) {
        if (id === "quitWinlestia") {
            Bridge.action("quit", {});
            visible = false;
        } else if (id === "lock") {
            Bridge.action("systemAction", {
                id: id
            });
            visible = false;
        } else if (id === "cancel")
            powerChoice = "";
        else if (id === "confirm") {
            Bridge.action("systemAction", {
                id: powerChoice,
                confirmed: true
            });
            visible = false;
        } else
            powerChoice = id;
    }
    function systemAction(id) {
        visible = false;
        if (id === "run")
            Bridge.navigate("palette");
        else if (id === "winjets")
            Bridge.action("settings", {
                section: "winjets"
            });
        else
            Bridge.action("systemAction", {
                id: id
            });
    }
    // Pictogramme d'un raccourci : tâche, page, ou type du fichier récent d'après son extension.
    function jumpIcon(title, category) {
        if (category === 2)
            return "bolt";
        const ext = (/\.([a-z0-9]{2,5})$/i.exec(title ?? "")?.[1] ?? "").toLowerCase();
        if (["png", "jpg", "jpeg", "gif", "webp", "bmp", "svg"].includes(ext))
            return "image";
        if (["mp4", "mkv", "avi", "mov", "webm"].includes(ext))
            return "movie";
        if (["mp3", "wav", "flac", "ogg", "m4a"].includes(ext))
            return "music_note";
        if (["zip", "7z", "rar"].includes(ext))
            return "folder_zip";
        if (["py", "js", "ts", "qml", "cpp", "cs", "json", "html", "css"].includes(ext))
            return "code";
        return ext ? "description" : "history";
    }
    component Line: Item {
        height: Appearance.px(9)
        Rectangle {
            anchors.verticalCenter: parent.verticalCenter
            x: Appearance.padding.smaller
            width: parent.width - 2 * x
            height: 1
            color: Qt.alpha(Colours.palette.m3onSurface, .12)
        }
    }
    component MenuRow: StyledRect {
        id: menuRow
        property string glyph
        property string label
        property bool danger: false
        property bool off: false
        property color glyphColor: danger ? Qt.tint(Colours.palette.m3error, Qt.alpha(Colours.palette.m3onSurface, .4))
            : Colours.palette.m3onSurfaceVariant
        signal triggered
        function activate() {
            if (!off)
                triggered();
        }
        height: Appearance.px(34)
        color: "transparent"
        opacity: off ? .4 : 1
        activeFocusOnTab: visible && !off
        Accessible.role: Accessible.MenuItem
        Accessible.name: label
        Accessible.onPressAction: activate()
        Keys.onReturnPressed: activate()
        Keys.onEnterPressed: activate()
        Keys.onSpacePressed: activate()
        FocusRing {
            target: menuRow
        }
        StateLayer {
            disabled: menuRow.off
            color: menuRow.danger ? Qt.tint(Colours.palette.m3error, Qt.alpha(Colours.palette.m3onSurface, .4))
                : Colours.palette.m3onSurface
            function onClicked() {
                menuRow.activate();
            }
        }
        RowLayout {
            anchors.fill: parent
            anchors.leftMargin: Appearance.padding.normal
            anchors.rightMargin: Appearance.padding.normal
            spacing: Appearance.spacing.normal
            MaterialIcon {
                text: menuRow.glyph
                font.pointSize: Appearance.font.size.large
                color: menuRow.glyphColor
            }
            StyledText {
                Layout.fillWidth: true
                text: menuRow.label
                font.pointSize: Appearance.font.size.small
                elide: Text.ElideRight
                color: menuRow.danger ? Qt.tint(Colours.palette.m3error, Qt.alpha(Colours.palette.m3onSurface, .4))
                    : Colours.palette.m3onSurface
            }
        }
    }
    Item {
        id: panel
        anchors.fill: parent
        opacity: menu.reveal
        transform: Scale {
            origin.x: Math.max(0, Math.min(menu.width, menu.anchorX - menu.x))
            origin.y: menu.height
            xScale: .94 + .06 * menu.reveal
            yScale: xScale
        }
        GlassSurface {
            objectName: "menuBackground"
            anchors.fill: parent
            radius: menu.outerRadius
            level: "menu"   // teinte la plus dense, sans ombre (coupée net au bord de la fenêtre)
        }
        Flickable {
            id: scroller
            anchors.fill: parent
            anchors.margins: menu.pad
            clip: true
            contentWidth: width
            contentHeight: body.implicitHeight
            boundsBehavior: Flickable.StopAtBounds
            interactive: contentHeight > height
            // Barre fine aux couleurs de la palette, seulement si le menu déborde.
            T.ScrollBar.vertical: T.ScrollBar {
                id: thinBar
                parent: panel
                x: panel.width - width - 2
                y: menu.outerRadius
                height: panel.height - 2 * menu.outerRadius
                implicitWidth: 4
                minimumSize: .1
                visible: menu.kind !== "running" && size < 1
                contentItem: Rectangle {
                    implicitWidth: 4
                    radius: 2
                    color: Qt.alpha(Colours.palette.m3onSurfaceVariant, thinBar.pressed || thinBar.hovered ? .8 : .45)
                }
            }
            Column {
                id: body
                width: scroller.width
                // Flèches : parcours des lignes au clavier.
                focus: true
                Keys.onPressed: event => {
                    if (event.key !== Qt.Key_Up && event.key !== Qt.Key_Down)
                        return;
                    const next = (menu.activeFocusItem ?? this).nextItemInFocusChain(event.key === Qt.Key_Down);
                    next?.forceActiveFocus(Qt.TabFocusReason);
                    event.accepted = true;
                }
                spacing: Appearance.px(2)
                MenuRow {
                    visible: menu.fromRunning && menu.kind === "app"
                    width: body.width
                    radius: menu.innerRadius
                    glyph: "arrow_back"
                    label: qsTr("Retour")
                    onTriggered: menu.kind = "running"
                }
                // En-tête : icône, nom, état.
                Item {
                    id: header
                    readonly property bool isApp: menu.kind === "app"
                    visible: menu.kind !== "stop"
                    width: body.width
                    height: Math.max(tile.height, headText.implicitHeight) + Appearance.padding.smaller * 2
                    StyledRect {
                        id: tile
                        x: Appearance.padding.smaller
                        anchors.verticalCenter: parent.verticalCenter
                        width: Appearance.px(44)
                        height: width
                        radius: menu.innerRadius
                        color: Qt.alpha(Colours.palette.m3onSurface, .07)
                        Image {
                            id: headIcon
                            visible: header.isApp && status === Image.Ready
                            anchors.centerIn: parent
                            width: Appearance.px(32)
                            height: width
                            sourceSize.width: Math.ceil(width * Screen.devicePixelRatio)
                            sourceSize.height: Math.ceil(width * Screen.devicePixelRatio)
                            fillMode: Image.PreserveAspectFit
                            asynchronous: true
                            source: header.isApp && menu.entry.id ? Bridge.iconUrl(menu.entry.id, Bridge.iconRevision) : ""
                        }
                        MaterialIcon {
                            visible: !headIcon.visible
                            anchors.centerIn: parent
                            text: menu.kind === "desktop" ? "desktop_windows" : menu.kind === "system" ? "grid_view"
                                : menu.kind === "power" ? "power_settings_new" : menu.kind === "recycle" ? "delete"
                                : menu.kind === "companion" ? "smart_toy" : "apps"
                            font.pointSize: Appearance.font.size.title
                            color: Colours.palette.m3primary
                        }
                    }
                    Column {
                        id: headText
                        anchors.left: tile.right
                        anchors.leftMargin: Appearance.spacing.normal
                        anchors.right: parent.right
                        anchors.rightMargin: Appearance.padding.smaller
                        anchors.verticalCenter: parent.verticalCenter
                        StyledText {
                            width: parent.width
                            text: menu.kind === "desktop" ? (menu.entry.name || qsTr("Bureau %1").arg((menu.entry.index ?? 0) + 1))
                                : menu.kind === "system" ? "Windows · Winlestia" : menu.kind === "power" ? qsTr("Alimentation")
                                : menu.kind === "running" ? qsTr("Applications") : menu.entry.name ?? qsTr("Application")
                            font.pointSize: Appearance.font.size.normal
                            font.weight: Font.Medium
                            elide: Text.ElideRight
                        }
                        StyledText {
                            visible: header.isApp && !menu.entry.launcher
                            width: parent.width
                            text: menu.entry.background ? qsTr("En arrière-plan") : (menu.entry.count === 1 ? qsTr("%1 fenêtre")
                                : qsTr("%1 fenêtres")).arg(menu.entry.count ?? 0)
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3onSurfaceVariant
                            elide: Text.ElideRight
                        }
                        StyledText {
                            visible: header.isApp && !menu.entry.launcher && !!menu.entry.path
                            width: parent.width
                            text: menu.entry.path ?? ""
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3onSurfaceVariant
                            elide: Text.ElideMiddle
                        }
                    }
                }
                StyledText {
                    objectName: "runningSummary"
                    visible: menu.kind === "running"
                    width: parent.width - Appearance.padding.smaller * 2
                    x: Appearance.padding.smaller
                    text: {
                        const apps = (rowsModel.count === 1 ? qsTr("%1 application") : qsTr("%1 applications")).arg(rowsModel.count);
                        const mem = (menu.sumMem / 1024).toFixed(1).replace(".", ",");
                        return apps + " · " + qsTr("processeur") + " " + Math.round(menu.sumCpu) + " % · "
                            + qsTr("mémoire") + " " + mem + " Go";
                    }
                    font.pointSize: Appearance.font.size.small
                    color: Colours.palette.m3onSurfaceVariant
                    elide: Text.ElideRight
                    bottomPadding: Appearance.padding.smaller
                }
                Row {
                    visible: menu.kind === "running"
                    x: Appearance.padding.smaller
                    spacing: Appearance.padding.small
                    IconTextButton {
                        text: qsTr("En cours") + " " + menu.runningCount
                        checked: !menu.backgroundTab
                        onClicked: menu.backgroundTab = false
                    }
                    IconTextButton {
                        text: qsTr("Arrière-plan") + " " + menu.backgroundCount
                        checked: menu.backgroundTab
                        onClicked: menu.backgroundTab = true
                    }
                }
                StyledText {
                    visible: menu.kind === "power" && menu.powerChoice !== "" && menu.powerChoice !== "uninstall"
                    width: parent.width - 12
                    x: Appearance.padding.smaller
                    text: qsTr("%1 ?").arg(menu.powerLabel(menu.powerChoice))
                    font.pointSize: Appearance.font.size.small
                    color: Colours.palette.m3onSurfaceVariant
                    bottomPadding: Appearance.padding.smaller
                }
                Repeater {
                    model: menu.kind === "power" ? menu.powerItems.filter(item => item.id !== "quitWinlestia") : []
                    delegate: MenuRow {
                        required property var modelData
                        objectName: "power-" + modelData.id
                        width: body.width
                        height: Appearance.px(46)
                        radius: menu.innerRadius
                        glyph: modelData.icon
                        label: modelData.text
                        glyphColor: Colours.palette.m3primary
                        onTriggered: menu.powerAction(modelData.id)
                    }
                }
                Line {
                    visible: menu.kind === "power" && menu.powerChoice === ""
                    width: body.width
                }
                StyledText {
                    visible: menu.kind === "power" && menu.powerChoice === ""
                    x: Appearance.padding.normal
                    height: Appearance.px(20)
                    text: "Winlestia"
                    font.pointSize: Appearance.font.size.small
                    font.weight: Font.Medium
                    color: Colours.palette.m3onSurfaceVariant
                }
                MenuRow {
                    visible: menu.kind === "power" && menu.powerChoice === ""
                    objectName: "power-quitWinlestia"
                    width: body.width
                    height: visible ? Appearance.px(34) : 0
                    radius: menu.innerRadius
                    glyph: "exit_to_app"
                    label: qsTr("Fermer Winlestia")
                    onTriggered: menu.powerAction("quitWinlestia")
                }
                // Entrée secondaire, séparée des actions de session courantes ; la confirmation se déplie ici.
                MenuRow {
                    visible: menu.kind === "power" && menu.powerChoice === ""
                    objectName: "power-uninstall"
                    width: body.width
                    height: visible ? Appearance.px(34) : 0
                    radius: menu.innerRadius
                    glyph: "delete_forever"
                    label: qsTr("Désinstaller Winlestia")
                    onTriggered: {
                        menu.uninstallKeepData = true;
                        menu.powerChoice = "uninstall";
                    }
                }
                Item {
                    id: uninstallPanel
                    objectName: "uninstallPanel"
                    visible: menu.kind === "power" && menu.powerChoice === "uninstall"
                    width: body.width
                    height: visible ? uninstallColumn.implicitHeight : 0
                    // Entrée = Annuler (choix par défaut) ; Échap ferme le menu sans rien faire.
                    focus: visible
                    onVisibleChanged: if (visible)
                        forceActiveFocus()
                    Keys.onReturnPressed: menu.powerChoice = ""
                    Keys.onEnterPressed: menu.powerChoice = ""
                    Column {
                        id: uninstallColumn
                        width: parent.width
                        spacing: Appearance.spacing.normal
                        StyledText {
                            width: parent.width - 12
                            x: 6
                            text: qsTr("Désinstaller Winlestia ?")
                            font.pointSize: Appearance.font.size.normal
                        }
                        StyledText {
                            width: parent.width - 12
                            x: 6
                            text: qsTr(
                                "La barre des tâches et l’explorateur Windows sont d’abord restaurés, puis le shell se ferme. La "
                                + "désinstallation se termine dans une fenêtre dédiée.")
                            wrapMode: Text.WordWrap
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3onSurfaceVariant
                        }
                        StyledRadioButton {
                            objectName: "uninstall-keep"
                            x: 6
                            text: qsTr("Garder mes réglages et données")
                            checked: menu.uninstallKeepData
                            onClicked: menu.uninstallKeepData = true
                        }
                        StyledRadioButton {
                            objectName: "uninstall-remove"
                            x: 6
                            text: qsTr("Supprimer aussi mes données (envoyées à la Corbeille)")
                            checked: !menu.uninstallKeepData
                            onClicked: menu.uninstallKeepData = false
                        }
                        Row {
                            x: parent.width - width
                            spacing: Appearance.spacing.small
                            TextButton {
                                id: uninstallCancel
                                objectName: "uninstall-cancel"
                                type: TextButton.Tonal
                                text: qsTr("Annuler")
                                // Focus par défaut : anneau visible tant que le clavier n'a pas bougé.
                                border.width: uninstallPanel.visible ? 2 : 0
                                border.color: Colours.palette.m3primary
                                onClicked: menu.powerChoice = ""
                            }
                            TextButton {
                                objectName: "uninstall-confirm"
                                type: TextButton.Text
                                text: qsTr("Désinstaller")
                                inactiveOnColour: Colours.palette.m3error
                                onClicked: {
                                    Bridge.action("uninstall", {
                                        keepData: menu.uninstallKeepData
                                    });
                                    menu.visible = false;
                                }
                            }
                        }
                    }
                }
                MenuRow {
                    visible: menu.kind === "companion"
                    objectName: "companionOpenRow"
                    width: body.width
                    height: visible ? Appearance.px(40) : 0
                    radius: menu.innerRadius
                    glyph: "open_in_new"
                    label: qsTr("Ouvrir")
                    onTriggered: {
                        menu.visible = false;
                        Compagnons.open(menu.entry.key);
                    }
                }
                MenuRow {
                    // Robots coupés : rien à faire sortir.
                    visible: menu.kind === "companion" && Compagnons.robots !== false
                    objectName: "companionStrollRow"
                    width: body.width
                    height: visible ? Appearance.px(40) : 0
                    radius: menu.innerRadius
                    glyph: menu.entry.out ? "home" : "directions_walk"
                    label: menu.entry.out ? qsTr("Rappeler au dock") : qsTr("Envoyer sur le bureau")
                    onTriggered: {
                        menu.visible = false;
                        Compagnons.stroll(menu.entry.key);
                    }
                }
                MenuRow {
                    visible: menu.kind === "companion"
                    objectName: "companionRemoveRow"
                    width: body.width
                    height: visible ? Appearance.px(40) : 0
                    radius: menu.innerRadius
                    glyph: "visibility_off"
                    label: qsTr("Ne plus suivre")
                    onTriggered: {
                        menu.visible = false;
                        Compagnons.setActive(menu.entry.key, false);
                    }
                }
                MenuRow {
                    visible: menu.kind === "recycle"
                    objectName: "recycleEmptyRow"
                    width: body.width
                    height: visible ? Appearance.px(40) : 0
                    radius: menu.innerRadius
                    glyph: "delete_forever"
                    label: qsTr("Vider la Corbeille…")
                    danger: true
                    onTriggered: {
                        menu.visible = false;
                        Bridge.action("emptyRecycleBin", {});
                    }
                }
                MenuRow {
                    visible: menu.kind === "desktop"
                    objectName: "desktopCloseRow"
                    width: body.width
                    height: visible ? Appearance.px(40) : 0
                    radius: menu.innerRadius
                    glyph: "close"
                    label: qsTr("Fermer le bureau")
                    danger: true
                    off: !menu.entry.canClose
                    onTriggered: menu.closeDesktop()
                }
                StyledText {
                    visible: menu.kind === "desktop"
                    width: parent.width - 12
                    x: Appearance.padding.normal
                    text: qsTr("Les fenêtres passent sur le bureau voisin")
                    font.pointSize: Appearance.font.size.small
                    wrapMode: Text.WordWrap
                    color: Colours.palette.m3onSurfaceVariant
                    topPadding: Appearance.padding.small
                    bottomPadding: Appearance.padding.small
                }
                // Fenêtres ouvertes.
                Line {
                    visible: menu.kind === "app" && (menu.entry.windows?.length ?? 0) > 0
                    width: body.width
                }
                Repeater {
                    model: menu.kind === "app" ? (menu.entry.windows ?? []) : []
                    delegate: MenuRow {
                        required property var modelData
                        width: body.width
                        radius: menu.innerRadius
                        glyph: "web_asset"
                        glyphColor: Colours.palette.m3primary
                        label: modelData.title ?? ""
                        onTriggered: menu.appAction("activate", modelData.hwnd)
                    }
                }
                // Raccourcis de l'application (récents, tâches).
                Line {
                    visible: menu.kind === "app" && menu.jumpRows.length > 0
                    width: body.width
                }
                Repeater {
                    // La séparation finale de la liste est portée par la rangée de boutons.
                    model: menu.kind === "app" ? menu.jumpRows.slice(0, -1) : []
                    delegate: Item {
                        id: jumpRow
                        required property var modelData
                        width: body.width
                        height: modelData.kind === "sep" ? Appearance.px(9) : modelData.kind === "header" ? Appearance.px(24)
                            : Appearance.px(32)
                        StyledText {
                            visible: jumpRow.modelData.kind === "header"
                            anchors.fill: parent
                            anchors.leftMargin: Appearance.padding.normal
                            verticalAlignment: Text.AlignVCenter
                            text: jumpRow.modelData.text ?? ""
                            font.pointSize: Appearance.font.size.small
                            font.weight: Font.Medium
                            color: Colours.palette.m3onSurfaceVariant
                            elide: Text.ElideRight
                        }
                        Line {
                            visible: jumpRow.modelData.kind === "sep"
                            width: parent.width
                        }
                        MenuRow {
                            visible: jumpRow.modelData.kind === "item"
                            anchors.fill: parent
                            radius: menu.innerRadius
                            glyph: menu.jumpIcon(jumpRow.modelData.text, jumpRow.modelData.group)
                            label: jumpRow.modelData.text ?? ""
                            onTriggered: menu.jumpAction(jumpRow.modelData.c, jumpRow.modelData.i, jumpRow.modelData.text)
                        }
                    }
                }
                Line {
                    visible: menu.kind === "app"
                    width: body.width
                }
                // Actions fréquentes en une rangée de boutons.
                Row {
                    id: quickRow
                    visible: menu.kind === "app"
                    x: Appearance.padding.smaller
                    width: body.width - 2 * x
                    spacing: Appearance.px(4)
                    Repeater {
                        model: menu.kind === "app" ? menu.quickItems : []
                        delegate: StyledRect {
                            id: quick
                            required property var modelData
                            function activate() {
                                menu.appAction(modelData.id);
                            }
                            width: (quickRow.width - quickRow.spacing * (menu.quickItems.length - 1)) / menu.quickItems.length
                            height: Appearance.px(70)
                            radius: menu.innerRadius
                            color: Qt.alpha(Colours.palette.m3onSurface, .07)
                            activeFocusOnTab: true
                            Accessible.role: Accessible.MenuItem
                            Accessible.name: modelData.text
                            Accessible.onPressAction: activate()
                            Keys.onReturnPressed: activate()
                            Keys.onEnterPressed: activate()
                            Keys.onSpacePressed: activate()
                            FocusRing {
                                target: quick
                            }
                            StateLayer {
                                function onClicked() {
                                    quick.activate();
                                }
                            }
                            Column {
                                anchors.centerIn: parent
                                width: parent.width - Appearance.px(4)
                                spacing: Appearance.px(2)
                                MaterialIcon {
                                    anchors.horizontalCenter: parent.horizontalCenter
                                    text: quick.modelData.icon
                                    fill: (quick.modelData.id === "favorite" && menu.entry.favorite)
                                        || (quick.modelData.id === "pin" && menu.entry.pinned) ? 1 : 0
                                    font.pointSize: Appearance.font.size.large
                                    color: Colours.palette.m3primary
                                }
                                StyledText {
                                    width: parent.width
                                    // Deux lignes réservées pour tous : même corps dans les quatre langues.
                                    height: labelMetrics.height * 2
                                    horizontalAlignment: Text.AlignHCenter
                                    id: quickLabel
                                    text: quick.modelData.short
                                    font.pointSize: Appearance.font.size.small - 1
                                    wrapMode: Text.WordWrap
                                    maximumLineCount: 2
                                    elide: Text.ElideRight
                                    FontMetrics {
                                        id: labelMetrics
                                        font: quickLabel.font
                                    }
                                }
                            }
                            HoverHandler {
                                id: quickHover
                            }
                            ShellToolTip {
                                visible: quickHover.hovered
                                delay: 500
                                text: quick.modelData.text
                            }
                        }
                    }
                }
                Item {
                    visible: menu.kind === "app"
                    width: 1
                    height: Appearance.px(2)
                }
                Repeater {
                    model: menu.kind === "system" ? menu.groupedSystemItems : []
                    delegate: Column {
                        id: systemRow
                        required property var modelData
                        width: body.width
                        Line {
                            visible: systemRow.modelData.title !== ""
                            width: parent.width
                        }
                        StyledText {
                            visible: systemRow.modelData.title !== ""
                            x: Appearance.padding.normal
                            height: Appearance.px(20)
                            text: systemRow.modelData.title
                            font.pointSize: Appearance.font.size.small
                            font.weight: Font.Medium
                            color: Colours.palette.m3onSurfaceVariant
                        }
                        MenuRow {
                            width: parent.width
                            height: Appearance.px(30)
                            radius: menu.innerRadius
                            glyph: systemRow.modelData.icon
                            label: systemRow.modelData.text
                            onTriggered: menu.systemAction(systemRow.modelData.id)
                        }
                    }
                }
                Repeater {
                    model: menu.kind === "app" ? menu.listItems : []
                    delegate: MenuRow {
                        required property var modelData
                        width: body.width
                        height: Appearance.px(32)
                        radius: menu.innerRadius
                        glyph: modelData.icon
                        label: modelData.text
                        onTriggered: menu.appAction(modelData.id)
                    }
                }
                // Réduire / agrandir : une rangée compacte.
                Row {
                    visible: menu.kind === "app" && menu.stateItems.length > 0
                    width: body.width
                    Repeater {
                        model: menu.kind === "app" ? menu.stateItems : []
                        delegate: MenuRow {
                            required property var modelData
                            width: body.width / 2
                            height: Appearance.px(32)
                            radius: menu.innerRadius
                            glyph: modelData.icon
                            label: modelData.text
                            onTriggered: menu.appAction(modelData.id)
                        }
                    }
                }
                // Fermeture, à part, en couleur d'erreur.
                Line {
                    visible: menu.kind === "app" && menu.closingItems.length > 0
                    width: body.width
                }
                Repeater {
                    model: menu.kind === "app" ? menu.closingItems : []
                    delegate: MenuRow {
                        required property var modelData
                        width: body.width
                        height: Appearance.px(32)
                        radius: menu.innerRadius
                        glyph: modelData.icon
                        label: modelData.text
                        danger: true
                        onTriggered: menu.appAction(modelData.id)
                    }
                }
                // Confirmation d'arrêt : elle prend la place du menu au lieu de s'y superposer.
                Column {
                    id: stopPanel
                    objectName: "stopPanel"
                    visible: menu.kind === "stop"
                    width: body.width
                    topPadding: Appearance.padding.large
                    bottomPadding: Appearance.padding.smaller
                    onVisibleChanged: if (visible)
                        stopCancel.forceActiveFocus();
                    else
                        body.forceActiveFocus()
                    StyledRect {
                        anchors.horizontalCenter: parent.horizontalCenter
                        width: Appearance.px(60)
                        height: width
                        radius: Appearance.rounding.normal
                        color: Qt.alpha(Colours.palette.m3onSurface, .07)
                        Image {
                            id: stopIcon
                            visible: status === Image.Ready
                            anchors.centerIn: parent
                            width: Appearance.px(40)
                            height: width
                            sourceSize.width: Math.ceil(width * Screen.devicePixelRatio)
                            sourceSize.height: Math.ceil(width * Screen.devicePixelRatio)
                            fillMode: Image.PreserveAspectFit
                            asynchronous: true
                            source: stopPanel.visible && menu.entry.id ? Bridge.iconUrl(menu.entry.id, Bridge.iconRevision) : ""
                        }
                        MaterialIcon {
                            visible: !stopIcon.visible
                            anchors.centerIn: parent
                            text: "stop_circle"
                            font.pointSize: Appearance.font.size.extraLarge
                            color: Colours.palette.m3error
                        }
                    }
                    StyledText {
                        objectName: "stopTitle"
                        x: Appearance.padding.normal
                        width: parent.width - 2 * x
                        topPadding: Appearance.spacing.normal
                        horizontalAlignment: Text.AlignHCenter
                        text: qsTr("Arrêter %1 ?").arg(menu.entry.name ?? qsTr("Application"))
                        textFormat: Text.PlainText
                        font.pointSize: Appearance.font.size.large
                        font.weight: Font.Medium
                        wrapMode: Text.Wrap
                        maximumLineCount: 2
                        elide: Text.ElideRight
                    }
                    StyledText {
                        // Plus étroit que le titre : deux lignes équilibrées, sans mot isolé.
                        anchors.horizontalCenter: parent.horizontalCenter
                        width: Math.min(parent.width - 2 * Appearance.padding.normal, Appearance.px(270))
                        topPadding: Appearance.padding.small
                        bottomPadding: Appearance.spacing.large
                        horizontalAlignment: Text.AlignHCenter
                        text: qsTr("Les modifications non enregistrées seront perdues.")
                        font.pointSize: Appearance.font.size.small
                        color: Colours.palette.m3onSurfaceVariant
                        wrapMode: Text.WordWrap
                    }
                    Row {
                        id: stopActions
                        x: Appearance.padding.smaller
                        width: parent.width - 2 * x
                        spacing: Appearance.spacing.normal
                        // Entrée = Annuler (choix par défaut) ; flèches pour passer d'un bouton à l'autre.
                        TextButton {
                            id: stopCancel
                            objectName: "stop-cancel"
                            width: (stopActions.width - stopActions.spacing) / 2
                            height: Appearance.px(40)
                            type: TextButton.Tonal
                            text: qsTr("Annuler")
                            KeyNavigation.right: stopConfirm
                            onClicked: menu.kind = "app"
                        }
                        TextButton {
                            id: stopConfirm
                            objectName: "stop-confirm"
                            width: stopCancel.width
                            height: stopCancel.height
                            text: qsTr("Arrêter")
                            inactiveColour: Colours.palette.m3error
                            inactiveOnColour: Colours.palette.m3onError
                            KeyNavigation.left: stopCancel
                            onClicked: menu.appAction("stop")
                        }
                    }
                }
                Item {
                    objectName: "runningEmpty"
                    visible: menu.kind === "running" && rowsModel.count === 0
                    width: body.width
                    height: visible ? menu.taskEmptyHeight : 0
                    Column {
                        anchors.centerIn: parent
                        spacing: Appearance.spacing.small
                        MaterialIcon {
                            anchors.horizontalCenter: parent.horizontalCenter
                            text: "apps"
                            font.pointSize: Appearance.font.size.extraLarge
                            color: Colours.palette.m3onSurfaceVariant
                        }
                        StyledText {
                            anchors.horizontalCenter: parent.horizontalCenter
                            text: menu.backgroundTab ? qsTr("Aucune application en arrière-plan") : qsTr("Aucune application ouverte")
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3onSurfaceVariant
                        }
                    }
                }
                Item {
                    objectName: "runningHeader"
                    visible: menu.kind === "running" && rowsModel.count > 0
                    width: body.width
                    height: visible ? menu.taskHeaderHeight : 0
                    StyledText {
                        anchors.left: parent.left
                        anchors.leftMargin: Appearance.padding.smaller
                        anchors.verticalCenter: parent.verticalCenter
                        text: qsTr("Application")
                        font.pointSize: Appearance.font.size.small
                        color: Colours.palette.m3onSurfaceVariant
                    }
                    Repeater {
                        model: [
                            {
                                key: "cpu",
                                text: qsTr("Processeur"),
                                inset: menu.taskMemWidth + Appearance.spacing.small
                            },
                            {
                                key: "mem",
                                text: qsTr("Mémoire"),
                                inset: 0
                            }
                        ]
                        delegate: MouseArea {
                            id: sortHead
                            required property var modelData
                            readonly property bool active: menu.sortKey === modelData.key
                            objectName: "sort-" + modelData.key
                            anchors.right: parent.right
                            anchors.rightMargin: Appearance.padding.large + modelData.inset
                            anchors.verticalCenter: parent.verticalCenter
                            width: headRow.width
                            height: parent.height
                            cursorShape: Qt.PointingHandCursor
                            onClicked: menu.setSort(modelData.key)
                            Row {
                                id: headRow
                                anchors.right: parent.right
                                anchors.verticalCenter: parent.verticalCenter
                                MaterialIcon {
                                    visible: sortHead.active
                                    anchors.verticalCenter: parent.verticalCenter
                                    text: "arrow_drop_down"
                                    font.pointSize: Appearance.font.size.larger
                                    color: Colours.palette.m3primary
                                }
                                StyledText {
                                    anchors.verticalCenter: parent.verticalCenter
                                    text: sortHead.modelData.text
                                    font.pointSize: Appearance.font.size.small
                                    color: sortHead.active ? Colours.palette.m3onSurface : Colours.palette.m3onSurfaceVariant
                                }
                            }
                        }
                    }
                }
                Item {
                    id: runningBox
                    objectName: "runningList"
                    visible: menu.kind === "running"
                    width: body.width
                    height: visible ? Math.min(runningList.contentHeight,
                        Math.max(menu.taskRowHeight, menu.maxWindowHeight - 2 * menu.pad - y)) : 0
                    HoverHandler {
                        onHoveredChanged: menu.rowsHeld = hovered
                    }
                    ListView {
                        id: runningList
                        anchors.fill: parent
                        clip: true
                        spacing: menu.taskListSpacing
                        model: rowsModel
                        interactive: contentHeight > height
                        boundsBehavior: Flickable.StopAtBounds
                        add: Transition {
                            enabled: menu.rowsAnimated && !Appearance.reducedEffects
                            ParallelAnimation {
                                Anim {
                                    property: "opacity"
                                    from: 0
                                    to: 1
                                    duration: Appearance.anim.durations.small
                                }
                                Anim {
                                    property: "scale"
                                    from: 0.96
                                    to: 1
                                    duration: Appearance.anim.durations.small
                                }
                                Anim {
                                    property: "x"
                                    from: Appearance.padding.large
                                    to: 0
                                    duration: Appearance.anim.durations.normal
                                    easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
                                }
                            }
                        }
                        remove: Transition {
                            enabled: menu.rowsAnimated && !Appearance.reducedEffects
                            ParallelAnimation {
                                Anim {
                                    property: "opacity"
                                    to: 0
                                    duration: Appearance.anim.durations.small
                                }
                                Anim {
                                    property: "scale"
                                    to: 0.96
                                    duration: Appearance.anim.durations.small
                                }
                            }
                        }
                        move: Transition {
                            enabled: menu.rowsAnimated && !Appearance.reducedEffects
                            ParallelAnimation {
                                Anim {
                                    property: "y"
                                    duration: Appearance.anim.durations.normal
                                }
                                Anim {
                                    properties: "opacity,scale"
                                    to: 1
                                    duration: Appearance.anim.durations.small
                                }
                            }
                        }
                        displaced: Transition {
                            enabled: menu.rowsAnimated && !Appearance.reducedEffects
                            ParallelAnimation {
                                Anim {
                                    property: "y"
                                    duration: Appearance.anim.durations.normal
                                }
                                Anim {
                                    properties: "opacity,scale"
                                    to: 1
                                    duration: Appearance.anim.durations.small
                                }
                            }
                        }
                        delegate: StyledRect {
                            id: taskRow
                            required property string rid
                            required property string name
                            required property string sub
                            required property bool canStop
                            required property bool isBackground
                            required property string trayKey
                            required property bool trayOnly
                            required property string trayIcon
                            required property real cpu
                            required property real mem
                            readonly property bool armed: menu.armedId === rid
                            readonly property bool stoppable: !isBackground || canStop
                            readonly property bool showStop: stoppable && (rowHover.hovered || stopButton.activeFocus || armed)
                            readonly property real share: {
                                const most = menu.sortKey === "cpu" ? menu.maxCpu : menu.maxMem;
                                return most > 0 ? Math.min(1, (menu.sortKey === "cpu" ? cpu : mem) / most) : 0;
                            }
                            objectName: "running-row-" + rid
                            width: runningList.width
                            height: menu.taskRowHeight
                            radius: Appearance.rounding.normal
                            color: Colours.palette.m3surfaceContainer
                            scale: rowLayer.pressed ? 0.985 : 1
                            Behavior on scale {
                                enabled: !Appearance.reducedEffects
                                Anim {
                                    duration: Appearance.anim.durations.small
                                }
                            }
                            HoverHandler {
                                id: rowHover
                            }
                            // Jauge : part de la clé de tri active par rapport à la plus grande ligne de l'onglet.
                            Rectangle {
                                objectName: "meter"
                                anchors.left: parent.left
                                anchors.top: parent.top
                                anchors.bottom: parent.bottom
                                radius: parent.radius
                                width: parent.width * taskRow.share
                                color: Qt.alpha(Colours.palette.m3primary, 0.14)
                                Behavior on width {
                                    enabled: !Appearance.reducedEffects
                                    Anim {
                                        duration: Appearance.anim.durations.normal
                                    }
                                }
                            }
                            StateLayer {
                                id: rowLayer
                                // Une ligne d'arrière-plan réagit (survol, appui) dès qu'elle a une icône de notification.
                                disabled: taskRow.isBackground && taskRow.trayKey === ""
                                function onClicked() {
                                    if (taskRow.isBackground) {
                                        menu.trayClick(taskRow.trayKey, "left");
                                        return;
                                    }
                                    const app = (Bridge.runningApps ?? []).find(a => a.id === parent.rid);
                                    if (app)
                                        menu.selectEntry(app);
                                }
                                onDoubleClicked: if (taskRow.isBackground)
                                    menu.trayClick(taskRow.trayKey, "double")
                            }
                            TapHandler {
                                enabled: taskRow.isBackground
                                acceptedButtons: Qt.RightButton
                                onTapped: {
                                    // Menu natif de l'application, demandé sans masquer le nôtre (voir trayClick). Sans icône de
                                    // notification connue : repli sur la recherche par programme, qui répond par un avis.
                                    if (!menu.trayClick(taskRow.trayKey, "right"))
                                        Bridge.action("dockApp", {
                                            id: taskRow.rid,
                                            action: "trayMenu"
                                        });
                                }
                            }
                            RowLayout {
                                anchors.fill: parent
                                anchors.leftMargin: Appearance.padding.large
                                anchors.rightMargin: Appearance.padding.large
                                anchors.topMargin: Appearance.padding.small
                                anchors.bottomMargin: Appearance.padding.small
                                spacing: Appearance.spacing.normal
                                Item {
                                    Layout.preferredWidth: menu.taskIconSize
                                    Layout.preferredHeight: menu.taskIconSize
                                    Layout.alignment: Qt.AlignVCenter
                                    Image {
                                        id: appLogo
                                        anchors.fill: parent
                                        sourceSize.width: Math.ceil(menu.taskIconSize * Screen.devicePixelRatio)
                                        sourceSize.height: Math.ceil(menu.taskIconSize * Screen.devicePixelRatio)
                                        source: taskRow.trayIcon !== "" ? Bridge.localUrl(taskRow.trayIcon)
                                            : taskRow.trayOnly ? "" : Bridge.iconUrl(taskRow.rid, Bridge.iconRevision)
                                        asynchronous: true
                                        fillMode: Image.PreserveAspectFit
                                    }
                                    MaterialIcon {
                                        anchors.centerIn: parent
                                        text: "apps"
                                        visible: appLogo.status !== Image.Ready
                                        color: Colours.palette.m3primary
                                    }
                                }
                                Column {
                                    Layout.fillWidth: true
                                    Layout.alignment: Qt.AlignVCenter
                                    StyledText {
                                        width: parent.width
                                        text: taskRow.name
                                        font.pointSize: Appearance.font.size.normal
                                        elide: Text.ElideRight
                                    }
                                    StyledText {
                                        visible: text !== ""
                                        width: parent.width
                                        text: taskRow.sub
                                        font.pointSize: Appearance.font.size.small
                                        color: Colours.palette.m3onSurfaceVariant
                                        elide: Text.ElideRight
                                    }
                                }
                                Item {
                                    Layout.preferredWidth: menu.taskFiguresWidth
                                    Layout.fillHeight: true
                                    Row {
                                        anchors.right: parent.right
                                        anchors.verticalCenter: parent.verticalCenter
                                        spacing: Appearance.spacing.small
                                        opacity: taskRow.showStop ? 0 : 1
                                        StyledText {
                                            width: menu.taskCpuWidth
                                            horizontalAlignment: Text.AlignRight
                                            text: menu.fmtCpu(taskRow.cpu)
                                            font.pointSize: Appearance.font.size.small
                                            font.family: Appearance.font.family.mono
                                            color: taskRow.cpu >= 10 ? Colours.palette.m3primary : taskRow.cpu < 0.1
                                                ? Colours.palette.m3onSurfaceVariant : Colours.palette.m3onSurface
                                        }
                                        StyledText {
                                            width: menu.taskMemWidth
                                            horizontalAlignment: Text.AlignRight
                                            text: menu.fmtMem(taskRow.mem)
                                            font.pointSize: Appearance.font.size.small
                                            font.family: Appearance.font.family.mono
                                            color: taskRow.mem <= 0 ? Colours.palette.m3onSurfaceVariant : Colours.palette.m3onSurface
                                        }
                                    }
                                    StyledRect {
                                        id: stopButton
                                        objectName: "stop-" + taskRow.rid
                                        visible: taskRow.stoppable
                                        opacity: taskRow.showStop ? 1 : 0
                                        anchors.right: parent.right
                                        anchors.verticalCenter: parent.verticalCenter
                                        height: menu.taskStopSize
                                        width: taskRow.armed ? armedLabel.implicitWidth + Appearance.padding.larger * 2 : menu.taskStopSize
                                        radius: Appearance.rounding.full
                                        color: taskRow.armed ? Colours.palette.m3error : "transparent"
                                        border.width: activeFocus ? 1 : 0
                                        border.color: Colours.palette.m3primary
                                        activeFocusOnTab: true
                                        Keys.onReturnPressed: menu.stopRow(taskRow.rid, taskRow.isBackground)
                                        Keys.onSpacePressed: menu.stopRow(taskRow.rid, taskRow.isBackground)
                                        Behavior on width {
                                            Anim {
                                                duration: Appearance.anim.durations.small
                                            }
                                        }
                                        Behavior on opacity {
                                            Anim {
                                                duration: Appearance.anim.durations.small
                                            }
                                        }
                                        StateLayer {
                                            disabled: !taskRow.showStop
                                            radius: parent.radius
                                            color: taskRow.armed ? Colours.palette.m3onError : Colours.palette.m3onSurface
                                            function onClicked() {
                                                menu.stopRow(taskRow.rid, taskRow.isBackground);
                                            }
                                        }
                                        MaterialIcon {
                                            anchors.centerIn: parent
                                            visible: !taskRow.armed
                                            text: "close"
                                            font.pointSize: Appearance.font.size.large
                                            color: Colours.palette.m3onSurfaceVariant
                                        }
                                        StyledText {
                                            id: armedLabel
                                            anchors.centerIn: parent
                                            visible: taskRow.armed
                                            text: qsTr("Arrêter ?")
                                            font.pointSize: Appearance.font.size.small
                                            color: Colours.palette.m3onError
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
