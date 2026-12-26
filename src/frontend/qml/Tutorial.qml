// Visite guidée : scène plein écran opaque, NON topmost. L'utilisateur fait le vrai geste, le vrai panneau (topmost) s'ouvre au-dessus, la
// scène le détecte et explique. Chargée par Main.qml seulement pendant la visite ; aucune animation infinie ni minuteur en boucle.
import QtQuick
import QtQuick.Effects
import QtQuick.Window
import QtQuick.Shapes
import qs.components
import qs.services
import qs.config

Window {
    id: root

    objectName: "tutorial"
    title: "Winlestia · " + qsTr("Visite guidée")
    transientParent: null
    color: Colours.palette.m3surface
    flags: Qt.Tool | Qt.FramelessWindowHint | Qt.NoDropShadowWindowHint
    // Écran figé à l'ouverture : le curseur peut aller ailleurs sans emmener la visite.
    x: Bridge.tutorialRect.x
    y: Bridge.tutorialRect.y
    width: Bridge.tutorialRect.width
    height: Bridge.tutorialRect.height
    visible: !aside

    // Surfaces réelles observées (fournies par Main.qml).
    property var panel: null
    property var dock: null
    property var social: null
    property var bookmarks: null
    property var overview: null

    signal closeRequested

    property string stepId: "welcome"
    property bool won: false
    property bool tried: false
    property bool helpReady: false
    property bool dockVariant: false
    property bool overviewSeen: false
    // Ce que l'étape en cours maintient ouvert : "panel", "dock", "bookmarks", "social" ou rien.
    property string held: ""
    property int baseTab: 0
    property string baseQuery: ""
    property bool ended: false
    property bool away: false
    // Effacée le temps d'essayer une fonction ou de régler : la visite continue, la pastille la ramène sur la même fiche.
    // Reprise automatique (après verrou ou plein écran) : la pastille d'abord, sans prendre le focus.
    property bool aside: Bridge.tutorialQuiet()
    property bool regain: false

    readonly property bool calm: Appearance.reducedMotion || Appearance.reducedEffects
    readonly property real motion: Bridge.settings.motionScale ?? 1
    readonly property bool warm: !!(panel && panel.warmRunning)
    property bool appActive: Qt.application.state === Qt.ApplicationActive

    // --- Étapes : une fonction désactivée dans les réglages retire la sienne ------------------------------------------------
    property var choices: []
    readonly property var steps: {
        const list = ["welcome"];
        if (Bridge.dockVisible ?? true)
            list.push("dock");
        list.push("dashboard");
        const blocked = Bridge.tutorialBlockedSides;
        if ((Bridge.bookmarksRailVisible ?? true) && blocked.indexOf("left") < 0)
            list.push("bookmarks");
        if ((Bridge.socialRailVisible ?? true) && blocked.indexOf("right") < 0)
            list.push("social");
        list.push("search", "windows");
        // Diaporama, Spotlight ou fond animé : appliquer une image les remplacerait sans retour possible.
        if (choices.length > 0 && ((Bridge.wallpaperInfo || {}).provider ?? "Windows") === "Windows")
            list.push("wallpaper");
        list.push("end");
        return list;
    }
    readonly property var allSteps: ["welcome", "dock", "dashboard", "bookmarks", "social", "search", "windows", "wallpaper", "end"]
    function group(id: string): string {
        return id === "social" ? "bookmarks" : id;
    }
    readonly property var dots: {
        const out = [];
        for (const id of steps)
            if (id !== "welcome" && id !== "end" && out.indexOf(group(id)) < 0)
                out.push(group(id));
        return out;
    }
    readonly property bool gesture: ["dock", "dashboard", "bookmarks", "social", "search", "windows"].indexOf(stepId) >= 0
    readonly property string edge: stepId === "dock" ? "b" : stepId === "dashboard" ? "t" : stepId === "bookmarks" ? "l"
        : stepId === "social" ? "r" : ""

    // --- Raccourcis réels ----------------------------------------------------------------------------------------------------
    function combo(id: string): string {
        const list = Bridge.settings.shortcuts ?? [];
        for (let i = 0; i < list.length; i++)
            if (list[i].id === id)
                return list[i].active === false ? "" : (list[i].combo ?? "");
        return "";
    }
    readonly property string winKey: Bridge.settings.winKeyTarget ?? "palette"
    readonly property string searchCombo: winKey === "palette" ? "Win" : combo("palette")
    readonly property string dashboardCombo: winKey === "dashboard" ? "Win" : combo("dashboard")
    readonly property var keyNames: {
        const text = stepId === "search" ? searchCombo : stepId === "windows" ? combo("overview") : "";
        return text === "" ? [] : text.split("+");
    }

    // --- Textes --------------------------------------------------------------------------------------------------------------
    readonly property var texts: ({
            "welcome": [qsTr("Bienvenue dans Winlestia"), "", qsTr("Quelques gestes pour prendre la main.")],
            "dock": [dockVariant ? qsTr("Voici ton dock") : qsTr("Descends ta souris tout en bas"), qsTr("Ton dock"),
                dockVariant ? qsTr("Tes applications et tes réglages rapides.")
                    : qsTr("Tes applications et tes réglages rapides, cachés tant que tu n’en as pas besoin.")],
            "dashboard": [qsTr("Monte tout en haut, au centre"), qsTr("Ton tableau de bord"),
                qsTr("Ton calendrier, ta musique et l’état de ton PC.")],
            "bookmarks": [qsTr("Va tout à gauche"), qsTr("Tes favoris"), qsTr("Tes sites, à portée de main.")],
            "social": [qsTr("Va tout à droite"), qsTr("Tes messages"), qsTr("Tes notifications et tes messageries, au même endroit.")],
            "search": [keyNames.length > 1 ? qsTr("Appuie sur ces touches") : keyNames.length === 1 ? qsTr("Appuie sur cette touche")
                    : qsTr("Ouvre la recherche"), qsTr("La recherche"), qsTr("Une application, un réglage : tape son nom.")],
            "windows": [keyNames.length > 0 ? qsTr("Appuie sur ces touches") : qsTr("Ouvre la vue des fenêtres"), qsTr("Tes fenêtres"),
                qsTr("Toutes tes fenêtres d’un coup d’œil.")],
            "wallpaper": [qsTr("Choisis ton ambiance"), "", qsTr("Tout Winlestia prend ses couleurs.")],
            "end": [qsTr("C’est à toi"), "", ""]
        })
    readonly property string headline: won ? (texts[stepId]?.[1] ?? "") : (texts[stepId]?.[0] ?? "")
    readonly property string explanation: stepId === "welcome" || stepId === "wallpaper" || won ? (texts[stepId]?.[2] ?? "") : ""
    // Avant le geste : ce qu'on va trouver.
    readonly property string hint: {
        if (won)
            return "";
        switch (stepId) {
        case "dock":
            return dockVariant ? qsTr("Passe la souris dessus.") : qsTr("Ton dock s’y cache.");
        case "dashboard":
            return dashboardCombo !== "" ? qsTr("Ou appuie sur %1.").arg(dashboardCombo) : "";
        case "bookmarks":
            return qsTr("Tes sites favoris t’attendent là.");
        case "social":
            return qsTr("Tes messages et tes réseaux sont là.");
        case "search":
            return qsTr("Applications, réglages, sites : tout se cherche d’ici.");
        case "windows":
            return qsTr("Pour voir tout ce qui est ouvert.");
        }
        return "";
    }
    readonly property string tryText: !won ? "" : stepId === "dock" ? qsTr("clic droit sur une icône")
        : stepId === "dashboard" ? qsTr("ouvre un autre onglet") : stepId === "search" ? qsTr("tape le nom d’une application") : ""

    // --- Détection de l'état réel (jamais pendant le rendu à blanc) -----------------------------------------------------------
    readonly property bool detected: {
        if (warm || aside)
            return false;
        switch (stepId) {
        case "dock":
            return !!(dock && dock.visible && dock.shown && (!dockVariant || dock.pointerInside));
        case "dashboard":
            return !!(panel && panel.pageMode === "dashboard" && (panel.peek || panel.panelOpen));
        case "bookmarks":
            return !!(bookmarks && bookmarks.shown);
        case "social":
            return !!(social && social.shown);
        case "search":
            return !!(panel && panel.extraOpen && panel.pageMode === "palette");
        case "windows":
            return !!(overview && overview.active);
        }
        return false;
    }
    readonly property bool trying: {
        if (!won || warm)
            return false;
        if (stepId === "dock")
            return !!(dock && dock.menuOpen);
        if (stepId === "dashboard")
            return !!(panel && panel.panelOpen && panel.pageMode === "dashboard" && panel.dashboardTab !== baseTab);
        if (stepId === "search") {
            const query = String(Bridge.paletteQuery ?? "");
            return !!(panel && panel.extraOpen && panel.pageMode === "palette" && query.trim() !== "" && query !== baseQuery);
        }
        return false;
    }
    onDetectedChanged: Qt.callLater(root.check)
    onAsideChanged: Qt.callLater(root.check)
    onTryingChanged: if (trying)
        tried = true
    function check(): void {
        if (ended || won)
            return;
        if (stepId === "windows") {
            // La vue des fenêtres recouvre tout : la coche s'affiche à sa fermeture.
            if (detected)
                overviewSeen = true;
            else if (overviewSeen)
                win();
        } else if (detected)
            win();
    }

    // --- Parcours ------------------------------------------------------------------------------------------------------------
    function hold(name: string): void {
        held = name;
        Bridge.holdEdge(name, true);
    }
    function release(): void {
        if (held === "panel") {
            Bridge.holdEdge("panel", false);
            Bridge.closePanel();
        } else if (held !== "")
            Bridge.holdEdge(held, false);
        held = "";
        if (stepId === "windows" && overview && overview.active)
            overview.active = false;
    }
    function win(): void {
        if (won || ended || !gesture || warm)
            return;
        won = true;
        helpTimer.stop();
        if (stepId === "dock" || stepId === "bookmarks" || stepId === "social")
            hold(stepId);
        else if (stepId === "dashboard") {
            hold("panel");
            // Simple aperçu du bord : on déploie le panneau pour que l'explication porte sur ce qu'on voit.
            if (panel && !panel.panelOpen)
                Bridge.openTab(panel.dashboardTab);
            baseTab = panel ? panel.dashboardTab : 0;
        } else if (stepId === "search") {
            hold("panel");
            baseQuery = String(Bridge.paletteQuery ?? "");
        }
        keys.forceActiveFocus();
    }
    function showMe(): void {
        switch (stepId) {
        case "dock":
        case "bookmarks":
        case "social":
            hold(stepId);
            if (stepId === "dock" && dockVariant)
                win();
            break;
        case "dashboard":
            hold("panel");
            Bridge.openTab(0);
            break;
        case "search":
            hold("panel");
            Bridge.navigate("palette");
            break;
        case "windows":
            Bridge.shellEvent("overview");
            break;
        }
    }
    function go(id: string): void {
        release();
        helpTimer.stop();
        won = false;
        tried = false;
        helpReady = false;
        overviewSeen = false;
        picked = -1;
        regain = false;
        if (id === "wallpaper") {
            applied = "";
            origin = Bridge.tutorialWallpaperOrigin();
        }
        dockVariant = id === "dock" && !!(dock && dock.visible && dock.shown);
        stepId = id;
        Bridge.setTutorialStep(id);
        if (gesture) {
            // Sans raccourci actif, « Montre-moi » est le seul moyen : proposé tout de suite.
            if (id === "windows" && keyNames.length === 0)
                helpReady = true;
            else
                helpTimer.restart();
        }
        intro.restart();
        keys.forceActiveFocus();
        Qt.callLater(root.check);
    }
    function next(): void {
        const at = allSteps.indexOf(stepId);
        for (let i = at + 1; i < allSteps.length; i++)
            if (steps.indexOf(allSteps[i]) >= 0) {
                go(allSteps[i]);
                return;
            }
        finish(true);
    }
    onStepsChanged: if (!ended && steps.indexOf(stepId) < 0)
        next()
    function primary(): void {
        if (stepId === "welcome" || won) {
            // Fermer le panneau peut rendre la main à une autre application : on la reprend, une fois, après ce clic.
            const back = appActive && held === "panel";
            next();
            if (back && !ended) {
                regain = true;
                Qt.callLater(root.takeBack);
            }
        }
        else if (stepId === "wallpaper")
            useWallpaper();
        else if (stepId === "end")
            finish(true);
        else if (helpReady)
            showMe();
    }
    function takeBack(): void {
        if (!regain || ended || (panel && panel.visible))
            return;
        regain = false;
        awayTimer.stop();
        away = false;
        Bridge.activateTutorial(root);
        keys.forceActiveFocus();
    }
    Connections {
        target: root.panel
        ignoreUnknownSignals: true

        function onVisibleChanged() {
            root.takeBack();
        }
    }
    function later(): void {
        if (ended)
            return;
        cleanup();
        Bridge.postponeTutorial();
        closeRequested();
    }
    // Fin ou interruption : relâche tout ce que l'étape maintenait.
    function cleanup(): void {
        if (ended)
            return;
        ended = true;
        helpTimer.stop();
        awayTimer.stop();
        away = false;
        release();
    }
    function finish(completed: bool): void {
        if (ended)
            return;
        cleanup();
        Bridge.finishTutorial(completed);
        closeRequested();
    }

    // --- Ambiance : rien n'est appliqué au simple clic sur une vignette -----------------------------------------------------
    property int picked: -1
    property string applied: ""
    property string currentChoice: ""
    // Fond d'origine, relevé avant le premier changement ; vide : impossible à remettre, « Garder le mien » disparaît alors.
    property string origin: ""
    readonly property string wanted: picked >= 0 ? (choices[picked]?.path ?? "") : origin
    readonly property bool mustApply: picked >= 0 ? wanted !== applied : applied !== "" && origin !== "" && applied !== origin
    property var thumbs: ({})
    function norm(value): string {
        return String(value || "").toLowerCase().split("\\").join("/").replace("file:///", "");
    }
    readonly property string currentWallpaper: String((Bridge.wallpaperInfo || {}).source ?? "")
    function loadChoices(): void {
        // Le fond en cours est parfois donné par son seul nom de fichier (fond animé) : comparaison sur la fin du chemin.
        const current = norm(currentWallpaper);
        const list = [];
        let mine = "";
        for (const w of Bridge.wallpaperChoices("") ?? []) {
            if (current !== "" && ("/" + norm(w.path)).endsWith("/" + current.split("/").pop()))
                mine = w.path;
            else if (list.length < 4)
                list.push(w);
        }
        choices = list;
        currentChoice = mine;
        if (list.length > 0)
            Bridge.requestWallpaperThumbs(list.map(w => w.path).concat(mine === "" ? [] : [mine]));
    }
    function useWallpaper(): void {
        if (!mustApply) {
            next();
            return;
        }
        applied = wanted;
        Bridge.setWallpaper(applied);
    }

    Connections {
        target: Bridge
        ignoreUnknownSignals: true

        function onWallpapersReady() {
            if (root.stepId !== "wallpaper")
                root.loadChoices();
        }
        function onWallpaperThumbReady(path, url) {
            const all = Object.assign({}, root.thumbs);
            all[path] = url;
            root.thumbs = all;
        }
    }

    // --- Application étrangère au premier plan : pastille « Reprendre la visite » --------------------------------------------
    function comeBack(): void {
        away = false;
        aside = false;
        root.showNormal();
        root.raise();
        Bridge.activateTutorial(root);
        keys.forceActiveFocus();
    }
    onAppActiveChanged: {
        if (appActive) {
            awayTimer.stop();
            away = false;
        } else if (!ended)
            awayTimer.restart();
    }
    Timer {
        id: awayTimer

        interval: 400
        repeat: false
        onTriggered: root.away = !root.appActive && !root.active
    }
    onActiveChanged: if (active) {
        away = false;
        awayTimer.stop();
    }

    Window {
        id: pill

        objectName: "tutorialPill"
        transientParent: null
        flags: Qt.Tool | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.WindowDoesNotAcceptFocus | Qt.NoDropShadowWindowHint
        color: "transparent"
        x: Bridge.tutorialRect.x + Bridge.tutorialRect.width - width - 24
        y: Bridge.tutorialRect.y + 24
        width: pillRow.implicitWidth
        height: pillRow.implicitHeight
        visible: (root.away || root.aside) && !root.ended
        // La pastille ne doit pas figurer sur une capture d'écran.
        onVisibleChanged: if (visible)
            Bridge.excludeFromCapture(pill)

        Row {
            id: pillRow

            spacing: 8

            Btn {
                z_: root.s
                objectName: "tutorialResume"
                text: qsTr("Reprendre la visite")
                prominent: true
                onClicked: root.comeBack()
            }
            Btn {
                z_: root.s
                objectName: "tutorialQuit"
                text: "✕"
                name: qsTr("Quitter la visite")
                onClicked: root.finish(false)
            }
        }
    }

    Timer {
        id: helpTimer

        interval: 6000
        repeat: false
        onTriggered: root.helpReady = true
    }

    // Alt+F4 équivaut à Passer. L'application qui se ferme laisse fermer sans rien enregistrer.
    onClosing: close => {
        if (Bridge.altPressed()) {
            close.accepted = false;
            finish(false);
        }
    }
    Component.onCompleted: {
        loadChoices();
        if (choices.length === 0)
            Bridge.refreshWallpapers();
        let resume = Bridge.tutorialResumeStep();
        if (allSteps.indexOf(resume) < 0)
            resume = "welcome";
        // Étape retirée entre-temps (réglage modifié, catalogue pas encore relu) : la suivante.
        if (steps.indexOf(resume) < 0 && resume !== "wallpaper")
            for (let i = allSteps.indexOf(resume); i < allSteps.length; i++)
                if (steps.indexOf(allSteps[i]) >= 0) {
                    resume = allSteps[i];
                    break;
                }
        go(steps.indexOf(resume) >= 0 ? resume : "end");
        // Une seule demande d'activation, à l'ouverture ; aucune à une reprise automatique.
        if (aside)
            return;
        Bridge.activateTutorial(root);
        if (!appActive)
            awayTimer.restart();
    }
    Component.onDestruction: cleanup()

    // --- Placement : le texte reste hors des vraies surfaces ouvertes ---------------------------------------------------------
    function here(px: real, py: real): bool {
        return px >= x && px < x + width && py >= y && py < y + height;
    }
    readonly property var panelRect: {
        const p = panel;
        if (!p || !p.visible || p.warmRunning || !here(p.x + p.width / 2, p.y + 1))
            return null;
        const w = Number(p.panelWidth || p.width), h = Number(p.panelHeight || p.height);
        return h > 1 ? Qt.rect(p.x + (p.width - w) / 2 - root.x, p.y - root.y, w, h) : null;
    }
    readonly property real leftInset: bookmarks && bookmarks.visible && here(bookmarks.x + 1, bookmarks.y + 1)
        ? Math.max(0, bookmarks.x + bookmarks.bumpWidth - root.x) : 0
    readonly property real rightInset: social && social.visible && here(social.x + social.width - 1, social.y + 1)
        ? Math.max(0, root.x + root.width - (social.x + social.width - social.bumpWidth)) : 0
    readonly property real bottomInset: dock && dock.visible && here(dock.x + dock.width / 2, dock.y + 1)
        ? Math.max(0, root.y + root.height - dock.y) : 0
    readonly property bool obstructed: !!panelRect || leftInset > 0 || rightInset > 0 || bottomInset > 0
    // Points et « Passer » : en haut à droite, ou en bas à droite si le panneau y passe.
    readonly property bool topTaken: !!panelRect && panelRect.x + panelRect.width > root.width - rightInset - topBar.width - 32 * s
        && panelRect.y < 22 * s + topBar.height
    readonly property var region: {
        const margin = 12, head = Math.round(70 * s);
        const left = leftInset + margin, right = root.width - rightInset - margin;
        const top = topTaken ? margin : head;
        const bottom = root.height - bottomInset - (topTaken ? head : margin);
        const box = (x, y, w, h) => Qt.rect(x, y, Math.max(1, w), Math.max(1, h));
        const p = panelRect;
        if (!p)
            return box(left, top, right - left, bottom - top);
        const score = r => Math.min(1, r.width / 360, r.height / 300);
        const under = p.y + p.height + margin;
        const below = box(left, under, right - left, bottom - under);
        if (score(below) >= 1)
            return below;
        const before = box(left, top, p.x - margin - left, bottom - top);
        const after = box(p.x + p.width + margin, top, right - p.x - p.width - margin, bottom - top);
        const side = after.width >= before.width ? after : before;
        return score(side) > score(below) ? side : below;
    }
    readonly property bool compact: region.height < (won ? 320 : 400) || root.height < 640
    // Échelle unique, en vraies tailles : suit l'écran, puis la place laissée par les panneaux.
    readonly property real s: Math.max(0.85, Math.min(1.8, Math.min(width / 1280, height / 720)))
    readonly property real k: Math.min(s, Math.max(0.8, region.height / (won ? (compact ? 290 : 360) : (compact ? 340 : 470))),
        Math.max(0.8, region.width / (compact ? 380 : 540)))
    function px(value: real): int {
        return Math.round(value * k);
    }

    // --- Décor ----------------------------------------------------------------------------------------------------------------
    component Glow: Shape {
        id: glow

        property color tint
        property real w
        property real h

        width: 400
        height: 400
        transform: Scale {
            xScale: glow.w / 400
            yScale: glow.h / 400
        }

        ShapePath {
            strokeColor: "transparent"
            fillGradient: RadialGradient {
                centerX: 200
                centerY: 200
                focalX: 200
                focalY: 200
                centerRadius: 200

                GradientStop {
                    position: 0
                    color: glow.tint
                }
                GradientStop {
                    position: 0.5
                    color: Qt.alpha(glow.tint, glow.tint.a * 0.7)
                }
                GradientStop {
                    position: 1
                    color: Qt.alpha(glow.tint, 0)
                }
            }

            PathAngleArc {
                centerX: 200
                centerY: 200
                radiusX: 200
                radiusY: 200
                startAngle: 0
                sweepAngle: 360
            }
        }
    }

    Glow {
        x: -0.18 * root.width
        y: 0.32 * root.height
        w: 0.82 * root.width
        h: 0.74 * root.height
        tint: Qt.alpha(Colours.palette.m3primaryContainer, 0.85)
    }
    Glow {
        x: 0.36 * root.width
        y: -0.22 * root.height
        w: 0.74 * root.width
        h: 0.7 * root.height
        tint: Qt.alpha(Colours.palette.m3tertiary, 0.22)
    }
    Glow {
        x: 0.44 * root.width
        y: 0.6 * root.height
        w: 0.58 * root.width
        h: 0.6 * root.height
        tint: Qt.alpha(Colours.palette.m3secondaryContainer, 0.7)
    }

    // Bord à toucher : une seule lueur centrée sur le bord, qui s'éteint vers l'intérieur et aux extrémités.
    Glow {
        readonly property bool flat: root.edge === "b" || root.edge === "t"
        readonly property real length: flat ? Math.min(root.width * 0.64, 1100 * root.s) : root.height * 0.7
        readonly property real thick: 76 * root.s

        visible: root.edge !== "" && !root.won && !root.dockVariant
        w: flat ? length : 2 * thick
        h: flat ? 2 * thick : length
        x: flat ? (root.width - w) / 2 : (root.edge === "l" ? 0 : root.width) - thick
        y: flat ? (root.edge === "t" ? 0 : root.height) - thick : (root.height - h) / 2
        tint: Qt.alpha(Colours.palette.m3primary, 0.72)
    }

    // --- Éléments ----------------------------------------------------------------------------------------------------------------
    component Btn: Rectangle {
        id: btn

        property string text
        property string name: text
        property bool prominent: false
        property real z_: root.k
        signal clicked

        implicitWidth: label.implicitWidth + Math.round((prominent ? 60 : 48) * z_)
        implicitHeight: Math.round(50 * z_)
        width: implicitWidth
        height: implicitHeight
        radius: area.containsMouse && prominent ? 18 * z_ : height / 2
        color: prominent ? Colours.palette.m3primary
            : area.containsMouse ? Colours.palette.m3surfaceContainerHigh : Colours.palette.m3surfaceContainer
        border.width: activeFocus ? 2 : 0
        border.color: prominent ? Colours.palette.m3onSurface : Colours.palette.m3primary
        activeFocusOnTab: true
        Accessible.role: Accessible.Button
        Accessible.name: name
        Accessible.onPressAction: clicked()
        Keys.onReturnPressed: clicked()
        Keys.onEnterPressed: clicked()
        Keys.onSpacePressed: clicked()

        StyledText {
            id: label

            anchors.centerIn: parent
            text: btn.text
            font.pointSize: Math.round(17 * btn.z_) * 0.75
            font.weight: btn.prominent ? Font.DemiBold : Font.Normal
            color: btn.prominent ? Colours.palette.m3onPrimary : Colours.palette.m3onSurface
        }
        MouseArea {
            id: area

            anchors.fill: parent
            hoverEnabled: true
            cursorShape: Qt.PointingHandCursor
            onClicked: btn.clicked()
        }
    }

    // Vignette de fond d'écran (sélection seulement).
    component Tile: Item {
        id: tile

        property string source
        property string name
        property string caption
        property bool selected: false
        signal clicked

        width: Math.max(72, Math.min(root.px(190), (content.width - 4 * tiles.spacing) / 5))
        height: width * 9 / 16 + root.px(28)
        activeFocusOnTab: true
        Accessible.role: Accessible.RadioButton
        Accessible.name: name
        Accessible.checked: selected
        Accessible.onPressAction: clicked()
        Keys.onReturnPressed: clicked()
        Keys.onEnterPressed: clicked()
        Keys.onSpacePressed: clicked()

        Rectangle {
            width: parent.width
            height: parent.width * 9 / 16
            radius: 20 * root.k
            color: Colours.palette.m3surfaceContainerHigh
            border.width: tile.selected || tile.activeFocus ? root.px(4) : 0
            border.color: tile.selected ? Colours.palette.m3primary : Colours.palette.m3onSurface

            StyledClippingRect {
                anchors.fill: parent
                anchors.margins: root.px(5)
                radius: 15 * root.k
                color: "transparent"

                Image {
                    anchors.fill: parent
                    source: tile.source
                    sourceSize.width: 480
                    fillMode: Image.PreserveAspectCrop
                    asynchronous: true
                }
            }
        }
        // Sélection : contour et coche.
        Rectangle {
            visible: tile.selected
            anchors.right: parent.right
            anchors.top: parent.top
            anchors.margins: root.px(8)
            width: root.px(28)
            height: width
            radius: width / 2
            color: Colours.palette.m3primary

            MaterialIcon {
                anchors.centerIn: parent
                text: "check"
                color: Colours.palette.m3onPrimary
                font.pointSize: 13 * root.k
            }
        }
        StyledText {
            anchors.bottom: parent.bottom
            width: parent.width
            horizontalAlignment: Text.AlignHCenter
            elide: Text.ElideRight
            text: tile.caption
            font.pointSize: root.px(14) * 0.75
            font.weight: tile.selected ? Font.DemiBold : Font.Normal
        }
        MouseArea {
            anchors.fill: parent
            cursorShape: Qt.PointingHandCursor
            onClicked: tile.clicked()
        }
    }

    Item {
        id: keys

        anchors.fill: parent
        focus: true
        Keys.onPressed: event => {
            event.accepted = true;
            if (event.key === Qt.Key_Escape)
                root.finish(false);
            else if (event.key === Qt.Key_Return || event.key === Qt.Key_Enter)
                root.primary();
            else
                event.accepted = false;
        }

        // Page finale, fournie par TutorialDiscover.qml et logée hors des surfaces ouvertes.
        Loader {
            id: discover

            objectName: "tutorialDiscoverLoader"
            x: root.obstructed ? root.region.x : 0
            y: root.obstructed ? root.region.y : 0
            width: root.obstructed ? root.region.width : root.width
            height: root.obstructed ? root.region.height : root.height
            active: root.stepId === "end"
            source: active ? Qt.resolvedUrl("TutorialDiscover.qml") : ""
        }
        Binding {
            target: discover.item
            when: !!discover.item
            property: "compact"
            value: root.height < 640
        }
        Connections {
            target: discover.item
            ignoreUnknownSignals: true

            function onFinished() {
                root.finish(true);
            }
            function onLaunched() {
                root.aside = true;
            }
            function onReplay() {
                root.go("welcome");
            }
            function onSettingsRequested(section) {
                Bridge.action("settings", {
                    section: section
                });
                root.aside = true;
            }
        }

        Item {
            id: block

            objectName: "tutorialBlock"
            readonly property real centerY: root.obstructed ? root.region.y + root.region.height / 2
                : Math.max(root.region.y + height * scale / 2, root.height / 2)

            visible: root.stepId !== "end" || discover.status === Loader.Error
            width: Math.min(root.px(root.stepId === "wallpaper" ? 1040 : 960), root.region.width)
            height: content.implicitHeight
            x: root.region.x + (root.region.width - width) / 2
            y: centerY - height / 2
            scale: Math.min(1, root.region.height / Math.max(1, height))

            Column {
                id: content

                width: parent.width
                spacing: root.px(root.compact ? 10 : 18)

                ParallelAnimation {
                    id: intro

                    NumberAnimation {
                        target: content
                        property: "opacity"
                        from: 0
                        to: 1
                        duration: root.calm ? 1 : Appearance.anim.durations.normal * root.motion
                    }
                    NumberAnimation {
                        target: content
                        property: "y"
                        from: root.calm ? 0 : 16
                        to: 0
                        duration: root.calm ? 1 : Appearance.anim.durations.normal * root.motion
                        easing.type: Easing.BezierSpline
                        easing.bezierCurve: Appearance.anim.curves.expressiveEffects
                    }
                }

                Image {
                    anchors.horizontalCenter: parent.horizontalCenter
                    visible: root.stepId === "welcome"
                    width: root.px(root.compact ? 100 : 170)
                    height: width
                    source: visible ? Bridge.localUrl(Bridge.assetRoot + "/winlestia-mark.png") : ""
                    sourceSize.width: 380
                    fillMode: Image.PreserveAspectFit
                    // Le logo est blanc : sur fond clair il prend la couleur du texte.
                    layer.enabled: Colours.light
                    layer.effect: MultiEffect {
                        colorization: 1
                        colorizationColor: Colours.palette.m3onSurface
                    }
                }

                Rectangle {
                    objectName: "tutorialCheck"
                    anchors.horizontalCenter: parent.horizontalCenter
                    visible: root.won
                    width: root.px(root.compact ? 52 : 76)
                    height: width
                    radius: width / 2
                    color: Colours.palette.m3primary

                    MaterialIcon {
                        anchors.centerIn: parent
                        text: "check"
                        color: Colours.palette.m3onPrimary
                        font.pointSize: (root.compact ? 21 : 30) * root.k
                    }
                }

                // Geste dessiné : quatre passages puis arrêt sur la position finale.
                Rectangle {
                    id: screen

                    property real t: 0.7
                    // Avancée du pointeur (0 à 1), puis de la surface qui sort du bord.
                    readonly property real move: t < 0.15 ? 0 : t < 0.5 ? (t - 0.15) / 0.35 : t < 0.85 ? 1 : (1 - t) / 0.15
                    readonly property real shown: t < 0.48 ? 0 : t < 0.58 ? (t - 0.48) / 0.1 : t < 0.88 ? 1 : (1 - t) / 0.12
                    readonly property real unit: width / 190

                    anchors.horizontalCenter: parent.horizontalCenter
                    visible: root.edge !== "" && !root.won
                    width: root.px(root.compact ? 150 : 190)
                    height: root.px(root.compact ? 88 : 112)
                    radius: 18 * root.k
                    color: Qt.alpha(Colours.palette.m3surfaceContainer, 0.55)
                    border.width: root.px(3)
                    border.color: Colours.palette.m3onSurface
                    clip: true
                    onVisibleChanged: play()
                    Component.onCompleted: play()
                    function play(): void {
                        sweep.stop();
                        t = 0.7;
                        if (visible && !root.calm)
                            sweep.start();
                    }
                    Connections {
                        target: root
                        function onStepIdChanged() {
                            Qt.callLater(screen.play);
                        }
                    }

                    NumberAnimation {
                        id: sweep

                        target: screen
                        property: "t"
                        from: 0
                        to: 1
                        duration: Appearance.anim.durations.extraLarge * 2.4 * root.motion
                        loops: 4
                        onFinished: screen.t = 0.7
                    }

                    Rectangle {
                        readonly property bool flat: root.edge === "b" || root.edge === "t"

                        width: flat ? screen.width * (root.edge === "b" ? 0.44 : 0.56) : screen.unit * (root.edge === "l" ? 16 : 34)
                        height: flat ? screen.unit * (root.edge === "b" ? 15 : 26) : screen.height * 0.56
                        x: flat ? (screen.width - width) / 2 : root.edge === "l" ? -(1 - screen.shown) * width
                            : screen.width - screen.shown * width
                        y: !flat ? (screen.height - height) / 2 : root.edge === "t" ? -(1 - screen.shown) * height
                            : screen.height - screen.shown * height
                        radius: 6 * screen.unit
                        color: Colours.palette.m3primary
                    }
                    MaterialIcon {
                        x: screen.width / 2 - 10 * screen.unit + screen.move * screen.unit
                            * (root.edge === "l" ? -76 : root.edge === "r" ? 72 : 0)
                        y: screen.height / 2 - 14 * screen.unit + screen.move * screen.unit
                            * (root.edge === "b" ? 42 : root.edge === "t" ? -38 : 0)
                        text: "arrow_selector_tool"
                        font.pointSize: Math.max(1, 24 * screen.unit)
                    }
                }

                Row {
                    objectName: "tutorialKeys"
                    anchors.horizontalCenter: parent.horizontalCenter
                    visible: root.keyNames.length > 0 && !root.won
                    spacing: root.px(14)

                    Repeater {
                        model: root.keyNames

                        Row {
                            id: cap

                            required property string modelData
                            required property int index
                            spacing: root.px(14)

                            StyledText {
                                anchors.verticalCenter: parent.verticalCenter
                                visible: cap.index > 0
                                text: "+"
                                font.pointSize: root.px(26) * 0.75
                            }
                            Rectangle {
                                width: Math.max(root.px(root.compact ? 66 : 92), keyText.implicitWidth + root.px(40))
                                height: root.px(root.compact ? 56 : 80)
                                radius: 20 * root.k
                                color: Colours.palette.m3surfaceContainerHigh

                                StyledText {
                                    id: keyText

                                    anchors.centerIn: parent
                                    text: cap.modelData === "Win" || cap.modelData === "Ctrl" || cap.modelData === "Alt" ? cap.modelData
                                        : qsTr(cap.modelData)
                                    font.pointSize: root.px(root.compact ? 20 : 25) * 0.75
                                    font.weight: Font.DemiBold
                                }
                            }
                        }
                    }
                }

                StyledText {
                    objectName: "tutorialTitle"
                    width: parent.width
                    horizontalAlignment: Text.AlignHCenter
                    wrapMode: Text.WordWrap
                    text: root.headline
                    font.pointSize: root.px(root.compact ? 34 : 56) * 0.75
                    font.weight: Font.ExtraBold
                }
                StyledText {
                    objectName: "tutorialBody"
                    anchors.horizontalCenter: parent.horizontalCenter
                    width: Math.min(parent.width, root.px(740))
                    visible: text !== ""
                    horizontalAlignment: Text.AlignHCenter
                    wrapMode: Text.WordWrap
                    text: root.explanation || root.hint
                    font.pointSize: root.px(root.compact ? 17 : 20) * 0.75
                    opacity: 0.86
                }

                Rectangle {
                    objectName: "tutorialTry"
                    anchors.horizontalCenter: parent.horizontalCenter
                    visible: root.tryText !== ""
                    width: Math.min(parent.width, tryRow.implicitWidth + root.px(32))
                    height: tryRow.implicitHeight + root.px(16)
                    radius: Math.min(height / 2, 20 * root.k)
                    color: Qt.alpha(Colours.palette.m3surfaceContainerHigh, 0.8)

                    Row {
                        id: tryRow

                        anchors.centerIn: parent
                        spacing: root.px(8)

                        MaterialIcon {
                            font.pointSize: 13 * root.k
                            text: root.tried ? "check_circle" : "radio_button_unchecked"
                            color: Colours.palette.m3primary
                        }
                        StyledText {
                            width: Math.min(implicitWidth, content.width - root.px(72))
                            wrapMode: Text.WordWrap
                            text: qsTr("À toi : %1").arg(root.tryText)
                            font.pointSize: root.px(16) * 0.75
                        }
                    }
                }

                Flow {
                    id: tiles

                    anchors.horizontalCenter: parent.horizontalCenter
                    visible: root.stepId === "wallpaper"
                    width: Math.min(parent.width, (root.choices.length + 1) * (keep.width + spacing))
                    spacing: root.px(12)

                    Tile {
                        id: keep

                        objectName: "tutorialKeep"
                        source: root.thumbs[root.currentChoice] ?? ""
                        name: qsTr("Garder le mien")
                        caption: name
                        // Fond d'origine impossible à remettre : la tuile ne promet rien une fois un autre appliqué.
                        visible: root.applied === "" || root.origin !== ""
                        selected: root.picked < 0
                        onClicked: root.picked = -1
                    }
                    Repeater {
                        model: root.choices

                        Tile {
                            required property var modelData
                            required property int index

                            objectName: "tutorialWallpaper" + index
                            source: root.thumbs[modelData.path] ?? ""
                            name: modelData.name ?? ""
                            caption: name
                            selected: root.picked === index
                            onClicked: root.picked = index
                        }
                    }
                }

                Flow {
                    anchors.horizontalCenter: parent.horizontalCenter
                    width: Math.min(parent.width, actions.implicitWidth)
                    visible: !root.gesture || root.won

                    Row {
                        id: actions

                        topPadding: root.px(root.compact ? 2 : 10)
                        spacing: root.px(12)

                        Btn {
                            id: primaryButton

                            objectName: "tutorialPrimary"
                            prominent: true
                            visible: !root.gesture || root.won
                            text: root.stepId === "welcome" ? qsTr("On essaie") : root.stepId === "end" ? qsTr("Terminer")
                                : root.stepId === "wallpaper" && root.mustApply
                                ? qsTr("Utiliser ce fond") : qsTr("Suivant")
                            onClicked: root.primary()
                        }
                        Btn {
                            objectName: "tutorialLater"
                            visible: root.stepId === "welcome"
                            text: qsTr("Plus tard")
                            onClicked: root.later()
                        }
                    }
                }

                // Hauteur réservée : l'arrivée de « Montre-moi » ne déplace rien.
                Item {
                    anchors.horizontalCenter: parent.horizontalCenter
                    visible: root.gesture && !root.won
                    width: help.width
                    height: help.height

                    Btn {
                        id: help

                        objectName: "tutorialShowMe"
                        visible: root.helpReady
                        text: qsTr("Montre-moi")
                        onClicked: root.showMe()
                    }
                }
            }
        }

        Row {
            id: topBar

            objectName: "tutorialTopBar"
            visible: root.stepId !== "welcome" && root.stepId !== "end"
            x: root.width - root.rightInset - width - 24 * root.s
            y: root.topTaken ? root.height - root.bottomInset - height - 22 * root.s : 22 * root.s
            spacing: 16 * root.s

            Row {
                anchors.verticalCenter: parent.verticalCenter
                spacing: 7 * root.s

                Repeater {
                    model: root.dots

                    Rectangle {
                        required property string modelData
                        required property int index
                        readonly property int now: root.dots.indexOf(root.group(root.stepId))

                        width: (index === now ? 30 : 9) * root.s
                        height: 9 * root.s
                        radius: height / 2
                        color: index <= now ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3onSurface, 0.32)
                    }
                }
            }
            Btn {
                objectName: "tutorialSkip"
                z_: root.s * 0.9
                text: qsTr("Passer")
                onClicked: root.finish(false)
            }
        }
    }
}
