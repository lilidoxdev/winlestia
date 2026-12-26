import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import ".."
import "../.."

// Fenêtre racine des réglages 2.5 : navigation à gauche, page à droite. ShellPreferences l’affiche dans le panneau (embedded).
// Elle tient le contrat d’hôte des dialogues existants et mène les liens profonds jusqu’à la rangée.
FocusScope {
    id: root

    property string current: "accueil"
    // Dans le panneau : la surface et le verre sont ceux de l’hôte, on n’en peint pas un second.
    property bool embedded: false
    // Destination en attente de mise en page : {rows, adv, instance}, ou null.
    property var pending: null
    // Apparence d’avant le premier style appliqué depuis l’accueil ; survit au changement de page.
    property var styleBefore: null
    property int tries: 0
    property int steady: 0
    property real settledHeight: -1
    property real settledY: -1
    readonly property alias page: loader.item
    readonly property var files: ({
            accueil: "PageAccueil.qml",
            apparence: "PageApparence.qml",
            dock: "PageDock.qml",
            panneaux: "PagePanneaux.qml",
            ia: "PageIA.qml",
            bureau: "PageBureau.qml",
            fenetres: "PageFenetres.qml",
            raccourcis: "PageRaccourcis.qml",
            son: "PageSon.qml",
            notifications: "PageNotifications.qml",
            telephone: "PageTelephone.qml",
            verrouillage: "PageVerrouillage.qml",
            systeme: "PageSysteme.qml"
        })
    signal closeRequested

    function go(id: string): void {
        if (files[id] === undefined)
            return;
        pending = null;
        current = id;
        loader.setSource(files[id], {
            host: root
        });
    }

    // Nom de page (ancien ou nouveau), de réglage, « sc:<id> » ou « net:<id> ». Un nom inconnu est ignoré.
    function openSection(name: string): void {
        const t = SettingsIndex.target(name);
        if (!t)
            return;
        if (current !== t.page || !page)
            go(t.page);
        if (t.open === "accounts")
            page.accounts = true;
        const instance = name === "winjets" ? (Bridge.winjets?.pendingSettings ?? "") : "";
        // Demande prise en charge : elle ne doit pas rouvrir les réglages de ce Winjet à la visite suivante.
        if (instance !== "")
            Bridge.winjets.clearPending();
        const rows = Array.isArray(t.row) ? t.row : t.row ? [t.row] : [];
        if (rows.length === 0 && instance === "") {
            pending = null;
            page.flick.contentY = 0;
            return;
        }
        pending = {rows: rows, adv: t.adv === true, instance: instance};
        tries = 0;
        steady = 0;
        settledHeight = -1;
    }

    function find(item: Item, test: var): Item {
        for (const child of item?.children ?? []) {
            if (test(child))
                return child;
            const found = find(child, test);
            if (found)
                return found;
        }
        return null;
    }

    function findRow(want: var): Item {
        const shown = c => c.visible && c.height > 0;
        if (want.instance !== "")
            return find(page, c => c.instanceId === want.instance && shown(c));
        for (const name of want.rows) {
            const row = find(page, c => c.objectName === name && shown(c));
            if (row)
                return row;
        }
        return null;
    }

    // Amène la rangée demandée à l’écran, le temps que la page finisse sa mise en page.
    function reveal(): void {
        const want = pending;
        if (!want || !page)
            return;
        const flick = page.flick;
        const row = findRow(want);
        if (!row && (want.adv || want.instance !== "")) {
            const head = find(page, c => c.objectName === "advancedToggle");
            if (head && !head.parent.open) {
                head.parent.open = true;
                // La mise en page de la zone ouverte arrive après : on repart d’une hauteur inconnue.
                settledHeight = -1;
                return;
            }
        }
        // La mise en page se termine en plusieurs temps : on suit la rangée jusqu’à trois mesures identiques.
        const y = row ? row.mapToItem(flick.contentItem, 0, 0).y : -1;
        const still = y > Appearance.px(24) && flick.contentHeight === settledHeight && y === settledY;
        steady = still ? steady + 1 : 0;
        settledHeight = flick.contentHeight;
        settledY = y;
        if (row)
            flick.contentY = Math.max(0, Math.min(y - Appearance.px(24), flick.contentHeight - flick.height));
        if (steady >= 3 || ++tries >= 25)
            pending = null;
    }

    function focusSearch(): void {
        nav.focusSearch();
    }

    function finishShortcutDialog(): void {
        dialog.item?.finish();
    }

    function close(): void {
        closeRequested();
    }

    function openCustomEditor(): void {
        if (!editor.item)
            editor.active = true;
        editor.item.openEditor();
    }

    function openDetectionGuide(): void {
        guide.active = true;
        guide.item.visible = true;
    }

    function openShortcutDialog(id: string, label: string): void {
        dialog.active = true;
        dialog.item.openFor(id, label);
    }

    implicitWidth: 1360
    implicitHeight: 880
    focus: true
    Component.onCompleted: if (!page)
        go(current)

    // Ne tourne que le temps d’amener une rangée à l’écran.
    Timer {
        interval: 40
        repeat: true
        running: root.pending !== null
        onTriggered: root.reveal()
    }

    Rectangle {
        anchors.fill: parent
        visible: !root.embedded
        color: Colours.surfaceColor
    }

    // Même matière que les panneaux de la coquille (inerte sans fond d'écran capturé, donc absente des rendus hors écran).
    GlassSurface {
        anchors.fill: parent
        visible: !root.embedded
        radius: 0
        level: "panel"
        edge: false
    }

    Nav {
        id: nav

        width: Math.min(Appearance.px(250), Math.max(190, root.width * 0.28))
        height: parent.height
        current: root.current
        onChosen: id => root.go(id)
        onResultChosen: id => root.openSection(id)
    }

    Loader {
        id: loader

        anchors.left: nav.right
        anchors.right: parent.right
        anchors.top: parent.top
        anchors.bottom: parent.bottom
        focus: true
    }

    // Créés à la première utilisation.
    Loader {
        id: editor

        active: false
        sourceComponent: CustomThemeEditor {}
    }
    Loader {
        id: guide

        active: false
        sourceComponent: DetectionGuide {}
    }
    Loader {
        id: dialog

        anchors.fill: parent
        active: false
        sourceComponent: SettingsShortcutDialog {
            onGotoShortcut: id => root.openSection("sc:" + id)
        }
    }
}
