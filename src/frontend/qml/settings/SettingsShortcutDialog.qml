// Enregistreur de raccourci. Fenêtre focalisée à part, au centre de l'écran : le tableau de bord est masqué tant qu'elle garde le
// clavier, comme l'ancien enregistreur.
// Un seul geste : la pastille « Enregistrer votre raccourci » lance l'écoute et se déploie en zone de saisie ; les touches tenues
// apparaissent en direct (touches de clavier reliées par « + ») ; quand TOUTES sont relâchées, la dernière combinaison tenue part au
// backend (Bridge.action("shortcut", {id, combo})) qui répond via Bridge.settings.shortcutStatus.
// Les touches arrivent du backend (événements « keycap:d:VK » / « keycap:u:VK » du hook clavier existant, qui avale aussi Win) : la
// fenêtre n'a pas toujours le focus clavier. Les événements Keys de QML ne servent que de secours (appuis et relâchements idempotents).
// Aucun modificateur n'est exigé : « P » seul, « Ctrl+1+2 » ou « Win+Alt+K » conviennent. Échap seul, relâché, annule. Un conflit
// avec une autre action est refusé (jamais d'échange silencieux) : une note discrète nomme l'action.
import QtQuick
import QtQuick.Window
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.services
import qs.config
import "."

Window {
    id: dlg

    // Demande à la page de défiler jusqu'à la ligne d'une action qui utilise déjà la combinaison.
    signal gotoShortcut(string id)

    property string shortcutId
    property string shortcutLabel
    property bool recording: false
    property bool saving: false
    property bool saved: false
    property bool failed: false
    // Note douce (combinaison incomplète) : pas une erreur, donc pas en rouge.
    property bool soft: false
    property string message
    property string conflictId
    property string conflictLabel
    property int baseNonce: 0
    // Touches actuellement enfoncées (identifiants stables : « ctrl », « k65 »...) et dernière combinaison tenue ensemble.
    property var pressed: ({})
    property var snapshot: []
    readonly property var status: Bridge.settings.shortcutStatus ?? null
    readonly property bool reduced: Appearance.reducedEffects
    readonly property bool listening: recording || saved
    readonly property string currentCombo: {
        for (const s of (Bridge.settings.shortcuts ?? []))
            if (s.id === shortcutId)
                return s.combo ?? "";
        return "";
    }
    readonly property var modOrder: ["win", "ctrl", "alt", "shift"]
    readonly property var modLabels: ({
            "win": "Win",
            "ctrl": "Ctrl",
            "alt": "Alt",
            "shift": "Maj"
        })
    readonly property var arrowIcons: ({
            "37": "arrow_back",
            "38": "arrow_upward",
            "39": "arrow_forward",
            "40": "arrow_downward"
        })

    function openFor(id: string, label: string): void {
        shortcutId = id;
        shortcutLabel = label;
        recording = false;
        saving = false;
        saved = false;
        clearFailure();
        clearKeys();
        baseNonce = (Bridge.settings.shortcutStatus ?? {}).nonce ?? 0;
        // Le backend met alors les raccourcis globaux en pause et relaie les touches (hook clavier, 20 s au plus par écoute).
        Bridge.recordShortcut(true, id);
        if (Bridge.window)
            Bridge.window.hide();
        visible = true;
        requestActivate();
        input.forceActiveFocus();
    }

    function finish(): void {
        if (!visible)
            return;
        visible = false;
        recording = false;
        Bridge.recordShortcut(false, shortcutId);
        if (Bridge.window)
            Bridge.window.show();
        Bridge.navigate("settings");
    }

    function start(): void {
        clearFailure();
        clearKeys();
        // Réarme l'écoute côté backend (le délai de 20 s repart).
        Bridge.recordShortcut(true, shortcutId);
        recording = true;
        input.forceActiveFocus();
    }

    function clearFailure(): void {
        failed = false;
        soft = false;
        message = "";
        conflictId = "";
        conflictLabel = "";
    }

    function clearKeys(): void {
        pressed = {};
        snapshot = [];
        caps.clear();
    }

    // Identifiant stable d'une touche : gauche et droite comptent pour la même.
    function capId(vk: int): string {
        if (vk === 0x10 || vk === 0xA0 || vk === 0xA1)
            return "shift";
        if (vk === 0x11 || vk === 0xA2 || vk === 0xA3)
            return "ctrl";
        if (vk === 0x12 || vk === 0xA4 || vk === 0xA5)
            return "alt";
        if (vk === 0x5B || vk === 0x5C)
            return "win";
        return "k" + vk;
    }

    function isMod(id: string): bool {
        return modOrder.indexOf(id) >= 0;
    }

    function vkOf(id: string): int {
        return parseInt(id.slice(1));
    }

    function vkLabel(vk: int): string {
        if ((vk >= 0x30 && vk <= 0x39) || (vk >= 0x41 && vk <= 0x5A))
            return String.fromCharCode(vk);
        if (vk >= 0x70 && vk <= 0x87)
            return "F" + (vk - 0x6F);
        if (vk === 0x20)
            return qsTr("Espace");
        if (vk === 0x1B)
            return qsTr("Échap");
        return qsTr(Bridge.vkName(vk));
    }

    function capLabel(id: string): string {
        return isMod(id) ? qsTr(modLabels[id]) : vkLabel(vkOf(id));
    }

    // Jeton envoyé au backend : même graphie que le catalogue, « 0xNN » pour les touches sans nom.
    function token(id: string): string {
        if (isMod(id))
            return modLabels[id];
        const vk = vkOf(id);
        if ((vk >= 0x30 && vk <= 0x39) || (vk >= 0x41 && vk <= 0x5A))
            return String.fromCharCode(vk);
        if (vk >= 0x70 && vk <= 0x87)
            return "F" + (vk - 0x6F);
        return "0x" + (vk < 16 ? "0" : "") + vk.toString(16).toUpperCase();
    }

    function rank(id: string): int {
        const i = modOrder.indexOf(id);
        return i >= 0 ? i : 10;
    }

    function capIndex(id: string): int {
        for (let i = 0; i < caps.count; i++)
            if (caps.get(i).capId === id)
                return i;
        return -1;
    }

    function addCap(id: string): void {
        let at = caps.count;
        for (let i = 0; i < caps.count; i++) {
            if (rank(caps.get(i).capId) > rank(id)) {
                at = i;
                break;
            }
        }
        caps.insert(at, {
            "capId": id,
            "label": capLabel(id),
            "icon": isMod(id) ? "" : (arrowIcons[vkOf(id)] ?? ""),
            "held": true,
            "gone": false,
            "lead": false
        });
    }

    // Rend le modèle fidèle à la combinaison en cours : les touches hors combinaison se replient, les relâchées s'estompent.
    function syncCaps(): void {
        for (const id of snapshot)
            if (capIndex(id) < 0)
                addCap(id);
        let lead = false;
        for (let i = 0; i < caps.count; i++) {
            const id = caps.get(i).capId;
            const inCombo = snapshot.indexOf(id) >= 0;
            caps.setProperty(i, "gone", !inCombo);
            caps.setProperty(i, "held", pressed[id] === true);
            caps.setProperty(i, "lead", inCombo && !lead);
            if (inCombo)
                lead = true;
        }
    }

    function press(vk: int): void {
        if (vk <= 0)
            return;
        // Hors écoute, Échap (avalé par le hook) ferme quand même la fenêtre.
        if (!recording && !saved && vk === 0x1B) {
            finish();
            return;
        }
        if (!recording || saving || saved)
            return;
        if (failed)
            clearFailure();
        const next = Object.assign({}, pressed);
        next[capId(vk)] = true;
        pressed = next;
        snapshot = Object.keys(next);
        syncCaps();
    }

    function release(vk: int): void {
        if (!recording || saving || saved || vk <= 0)
            return;
        const id = capId(vk);
        // Le hook et le secours Keys peuvent rapporter le même relâchement : seul le premier compte.
        if (pressed[id] !== true)
            return;
        const next = Object.assign({}, pressed);
        delete next[id];
        pressed = next;
        syncCaps();
        if (Object.keys(next).length === 0 && snapshot.length > 0)
            commit();
    }

    // Toutes les touches sont relâchées : la dernière combinaison tenue ensemble est validée.
    function commit(): void {
        const ids = snapshot;
        if (ids.length === 1 && ids[0] === "k27") {
            finish();
            return;
        }
        const mods = modOrder.filter(m => ids.indexOf(m) >= 0);
        const keys = ids.filter(i => !isMod(i));
        if (keys.length === 0) {
            failed = true;
            soft = true;
            message = qsTr("Ajoute une touche");
            return;
        }
        if (keys.length > 1 && mods.length === 0) {
            failed = true;
            soft = true;
            message = qsTr("Ajoute Ctrl, Alt, Maj ou Win");
            return;
        }
        saving = true;
        Bridge.action("shortcut", {
            id: shortcutId,
            combo: mods.map(m => modLabels[m]).concat(keys.map(token)).join("+")
        });
    }

    function celebrate(): void {
        saved = true;
        if (reduced)
            finish();
        else
            settle.restart();
    }

    function labelOf(id: string): string {
        const list = Bridge.settings.shortcuts ?? [];
        for (const s of list)
            if (s.id === id)
                return s.label;
        return id;
    }

    onStatusChanged: {
        if (!visible || !status || (status.nonce ?? 0) <= baseNonce || status.id !== shortcutId)
            return;
        baseNonce = status.nonce;
        saving = false;
        if (status.ok) {
            celebrate();
        } else {
            failed = true;
            soft = false;
            message = status.message ?? "";
            conflictId = status.conflictId ?? "";
            conflictLabel = conflictId !== "" ? labelOf(conflictId) : "";
            pressed = {};
        }
    }

    // Une fenêtre qui perd le clavier ne reçoit plus les relâchements : on repart d'un état vide plutôt que de garder des touches
    // fantômes (inutile quand le hook backend relaie les touches : il envoie lui-même les relâchements).
    onActiveChanged: {
        if (!active && visible && recording && !saving && !saved && Object.keys(pressed).length === 0) {
            snapshot = [];
            syncCaps();
        }
    }

    // Fermeture ou destruction : l'écoute backend s'arrête toujours (elle s'arrête aussi seule après 20 s).
    Component.onDestruction: {
        if (visible)
            Bridge.recordShortcut(false, shortcutId);
    }

    objectName: "shortcutRecorder"
    title: "Winlestia · Raccourci"
    transientParent: null
    color: "transparent"
    flags: Qt.Tool | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint
    width: 440
    height: card.implicitHeight + 24
    x: Bridge.screenX + (Bridge.screenWidth - width) / 2
    y: Bridge.screenY + (Bridge.screenHeight - height) / 2
    onClosing: event => {
        event.accepted = false;
        finish();
    }

    ListModel {
        id: caps
    }

    Connections {
        target: Bridge

        function onShellEvent(event: string): void {
            if (!dlg.visible)
                return;
            if (event === "shortcut-saved:" + dlg.shortcutId) {
                dlg.finish();
            } else if (event.startsWith("keycap:d:")) {
                dlg.press(parseInt(event.slice(9)));
            } else if (event.startsWith("keycap:u:")) {
                dlg.release(parseInt(event.slice(9)));
            } else if (event === "keycap:stop") {
                // Délai écoulé ou combinaison de secours : l'écoute est finie côté backend, retour à la pastille.
                if (dlg.recording && !dlg.saving && !dlg.saved) {
                    dlg.recording = false;
                    dlg.clearKeys();
                }
            }
        }
    }

    // Les touches se posent (échelle), puis une impulsion d'accent confirme l'enregistrement avant la fermeture.
    SequentialAnimation {
        id: settle

        NumberAnimation {
            target: pill
            property: "scale"
            to: 1.05
            duration: Appearance.anim.durations.small
            easing.type: Easing.BezierSpline
            easing.bezierCurve: Appearance.anim.curves.expressiveFastSpatial
        }

        NumberAnimation {
            target: pill
            property: "scale"
            to: 1
            duration: Appearance.anim.durations.normal
            easing.type: Easing.BezierSpline
            easing.bezierCurve: Appearance.anim.curves.standard
        }

        PauseAnimation {
            duration: Appearance.anim.durations.small
        }

        ScriptAction {
            script: dlg.finish()
        }
    }

    StyledRect {
        id: card

        anchors.fill: parent
        anchors.margins: 12
        implicitHeight: col.implicitHeight + Appearance.padding.larger * 2
        radius: Appearance.rounding.large
        color: Qt.alpha(Colours.surfaceBase, 0.98)
        border.width: 1
        border.color: Colours.palette.m3outlineVariant
        opacity: dlg.visible ? 1 : 0
        scale: dlg.visible || dlg.reduced ? 1 : 0.94

        Behavior on opacity {
            Anim {
                duration: Appearance.anim.durations.small
                easing.bezierCurve: Appearance.anim.curves.standardDecel
            }
        }

        Behavior on scale {
            Anim {
                duration: Appearance.anim.durations.small
                easing.bezierCurve: Appearance.anim.curves.standardDecel
            }
        }

        // Secours si la fenêtre a le clavier ; le plus souvent les touches arrivent par le hook du backend.
        Item {
            id: input

            objectName: "shortcutInput"
            focus: true

            Keys.onPressed: event => {
                event.accepted = true;
                if (event.isAutoRepeat)
                    return;
                if (!dlg.recording && !dlg.saved) {
                    if (event.key === Qt.Key_Escape)
                        dlg.finish();
                    return;
                }
                dlg.press(event.nativeVirtualKey);
            }
            Keys.onReleased: event => {
                event.accepted = true;
                if (!event.isAutoRepeat)
                    dlg.release(event.nativeVirtualKey);
            }
        }

        ColumnLayout {
            id: col

            anchors.fill: parent
            anchors.margins: Appearance.padding.larger
            spacing: Appearance.spacing.normal

            RowLayout {
                Layout.fillWidth: true
                spacing: Appearance.spacing.normal

                StyledText {
                    Layout.fillWidth: true
                    elide: Text.ElideRight
                    text: dlg.shortcutLabel
                    font.pointSize: Appearance.font.size.normal
                    color: Colours.palette.m3onSurfaceVariant
                }

                IconButton {
                    icon: "close"
                    type: IconButton.Text
                    onClicked: dlg.finish()
                }
            }

            // Raccourci actuel, au-dessus de la pastille ; il s'efface quand l'écoute commence.
            Item {
                Layout.fillWidth: true
                Layout.preferredHeight: Appearance.px(44)
                opacity: dlg.listening ? 0 : 1

                Behavior on opacity {
                    Anim {
                        duration: Appearance.anim.durations.small
                    }
                }

                SettingsKeyCaps {
                    anchors.centerIn: parent
                    combo: dlg.currentCombo
                }
            }

            // La pastille : bouton plein au repos, zone de saisie quand l'écoute commence.
            StyledRect {
                id: pill

                objectName: "shortcutStart"
                Layout.alignment: Qt.AlignHCenter
                Layout.preferredWidth: dlg.listening ? col.width : idle.implicitWidth + Appearance.padding.larger * 2
                Layout.preferredHeight: Appearance.px(64)
                radius: height / 2
                color: dlg.saved ? Qt.alpha(Colours.palette.m3primary, 0.2) : dlg.recording ? Colours.palette.m3surfaceContainerHigh
                    : Colours.palette.m3primary
                border.width: dlg.listening ? 2 : 0
                border.color: dlg.failed && !dlg.soft ? Colours.palette.m3error : dlg.saved ? Colours.palette.m3primary
                    : Qt.alpha(Colours.palette.m3primary, 0.55)

                Behavior on Layout.preferredWidth {
                    Anim {
                        duration: Appearance.anim.durations.expressiveDefaultSpatial
                        easing.bezierCurve: Appearance.anim.curves.expressiveDefaultSpatial
                    }
                }

                Behavior on color {
                    ColorAnimation {
                        duration: Appearance.anim.durations.small
                    }
                }

                Behavior on border.color {
                    ColorAnimation {
                        duration: Appearance.anim.durations.small
                    }
                }

                StateLayer {
                    color: Colours.palette.m3onPrimary
                    disabled: dlg.listening

                    function onClicked(): void {
                        dlg.start();
                    }
                }

                // Repos : icône et libellé.
                Row {
                    id: idle

                    anchors.centerIn: parent
                    spacing: Appearance.spacing.normal
                    opacity: dlg.listening ? 0 : 1

                    Behavior on opacity {
                        Anim {
                            duration: Appearance.anim.durations.small
                        }
                    }

                    MaterialIcon {
                        anchors.verticalCenter: parent.verticalCenter
                        text: "keyboard"
                        font.pointSize: Appearance.font.size.larger
                        color: Colours.palette.m3onPrimary
                    }

                    StyledText {
                        anchors.verticalCenter: parent.verticalCenter
                        text: qsTr("Enregistrer votre raccourci")
                        font.pointSize: Appearance.font.size.normal
                        font.weight: Font.Medium
                        color: Colours.palette.m3onPrimary
                    }
                }

                // Écoute : indicateur à gauche, touches au centre.
                Item {
                    anchors.fill: parent
                    opacity: dlg.listening ? 1 : 0
                    visible: opacity > 0

                    Behavior on opacity {
                        Anim {
                            duration: Appearance.anim.durations.small
                        }
                    }

                    Item {
                        id: indicator

                        anchors.left: parent.left
                        anchors.leftMargin: Appearance.padding.larger
                        anchors.verticalCenter: parent.verticalCenter
                        width: Appearance.px(24)
                        height: width

                        // Anneau qui respire : seulement pendant l'écoute.
                        Rectangle {
                            id: ring

                            anchors.centerIn: parent
                            width: Appearance.px(14)
                            height: width
                            radius: width / 2
                            color: "transparent"
                            border.width: 2
                            border.color: Colours.palette.m3primary
                            opacity: 0
                            visible: dlg.recording

                            ParallelAnimation {
                                running: !Appearance.reducedMotion && dlg.recording && dlg.visible && !dlg.reduced
                                loops: Animation.Infinite
                                onRunningChanged: if (!running) {
                                    ring.scale = 1;
                                    ring.opacity = 0;
                                }

                                NumberAnimation {
                                    target: ring
                                    property: "scale"
                                    from: 1
                                    to: 1.7
                                    duration: Appearance.anim.durations.large * 2
                                    easing.type: Easing.BezierSpline
                                    easing.bezierCurve: Appearance.anim.curves.standardDecel
                                }

                                NumberAnimation {
                                    target: ring
                                    property: "opacity"
                                    from: 0.7
                                    to: 0
                                    duration: Appearance.anim.durations.large * 2
                                    easing.type: Easing.BezierSpline
                                    easing.bezierCurve: Appearance.anim.curves.standardDecel
                                }
                            }
                        }

                        Rectangle {
                            anchors.centerIn: parent
                            width: Appearance.px(12)
                            height: width
                            radius: width / 2
                            color: Colours.palette.m3primary
                            scale: dlg.saved ? 0 : 1
                            opacity: dlg.saved ? 0 : 1

                            Behavior on scale {
                                Anim {
                                    duration: Appearance.anim.durations.small
                                }
                            }

                            Behavior on opacity {
                                Anim {
                                    duration: Appearance.anim.durations.small
                                }
                            }
                        }

                        MaterialIcon {
                            anchors.centerIn: parent
                            text: "check"
                            font.pointSize: Appearance.font.size.larger
                            color: Colours.palette.m3primary
                            scale: dlg.saved ? 1 : 0.4
                            opacity: dlg.saved ? 1 : 0

                            Behavior on scale {
                                Anim {
                                    duration: Appearance.anim.durations.small
                                    easing.bezierCurve: Appearance.anim.curves.expressiveFastSpatial
                                }
                            }

                            Behavior on opacity {
                                Anim {
                                    duration: Appearance.anim.durations.small
                                }
                            }
                        }
                    }

                    StyledText {
                        anchors.centerIn: parent
                        text: qsTr("Appuie sur les touches")
                        font.pointSize: Appearance.font.size.small
                        color: Colours.palette.m3outlineText
                        opacity: dlg.recording && dlg.snapshot.length === 0 ? 1 : 0

                        Behavior on opacity {
                            Anim {
                                duration: Appearance.anim.durations.small
                            }
                        }
                    }

                    Row {
                        id: capsRow

                        objectName: "shortcutCaps"
                        anchors.centerIn: parent
                        anchors.horizontalCenterOffset: Appearance.px(8)
                        spacing: 0

                        Repeater {
                            model: caps

                            Item {
                                id: slot

                                required property string capId
                                required property string label
                                required property string icon
                                required property bool held
                                required property bool gone
                                required property bool lead

                                // Entrée : la touche grossit et apparaît ; sortie : elle se replie.
                                property bool shown: false

                                Component.onCompleted: shown = true

                                implicitWidth: gone ? 0 : unit.implicitWidth + 4
                                implicitHeight: Appearance.px(38)
                                opacity: gone || !shown ? 0 : (held || dlg.saved) ? 1 : 0.55
                                scale: gone || !shown ? 0.6 : 1

                                Behavior on implicitWidth {
                                    Anim {
                                        duration: Appearance.anim.durations.small
                                        easing.bezierCurve: Appearance.anim.curves.expressiveFastSpatial
                                    }
                                }

                                Behavior on opacity {
                                    Anim {
                                        duration: Appearance.anim.durations.small
                                    }
                                }

                                Behavior on scale {
                                    Anim {
                                        duration: Appearance.anim.durations.small
                                        easing.bezierCurve: Appearance.anim.curves.expressiveFastSpatial
                                    }
                                }

                                Row {
                                    id: unit

                                    anchors.verticalCenter: parent.verticalCenter
                                    spacing: 4

                                    MaterialIcon {
                                        visible: !slot.lead
                                        anchors.verticalCenter: parent.verticalCenter
                                        text: "add"
                                        font.pointSize: Appearance.font.size.small
                                        color: Colours.palette.m3outline
                                    }

                                    StyledRect {
                                        implicitWidth: Math.max(Appearance.px(36),
                                            (slot.icon !== "" ? 0 : label.implicitWidth) + Appearance.padding.normal * 2)
                                        implicitHeight: Appearance.px(36)
                                        radius: Appearance.rounding.smaller
                                        color: dlg.saved ? Qt.alpha(Colours.palette.m3primary, 0.22)
                                            : Colours.palette.m3surfaceContainerHighest
                                        border.width: 1
                                        border.color: dlg.saved ? Colours.palette.m3primary : Colours.palette.m3outlineVariant

                                        Behavior on color {
                                            ColorAnimation {
                                                duration: Appearance.anim.durations.small
                                            }
                                        }

                                        Behavior on border.color {
                                            ColorAnimation {
                                                duration: Appearance.anim.durations.small
                                            }
                                        }

                                        MaterialIcon {
                                            anchors.centerIn: parent
                                            visible: slot.icon !== ""
                                            text: slot.icon
                                            font.pointSize: Appearance.font.size.larger
                                            color: Colours.palette.m3onSurface
                                        }

                                        StyledText {
                                            id: label

                                            anchors.centerIn: parent
                                            visible: slot.icon === ""
                                            text: slot.label
                                            font.pointSize: Appearance.font.size.normal
                                            font.weight: Font.Medium
                                            color: Colours.palette.m3onSurface
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            // Note discrète : combinaison déjà prise, refusée par Windows ou incomplète. Place réservée : la fenêtre ne saute pas.
            RowLayout {
                Layout.fillWidth: true
                Layout.preferredHeight: Appearance.px(32)
                opacity: dlg.failed ? 1 : 0
                spacing: Appearance.spacing.small

                Behavior on opacity {
                    Anim {
                        duration: Appearance.anim.durations.small
                    }
                }

                MaterialIcon {
                    text: dlg.soft ? "info" : "error"
                    font.pointSize: Appearance.font.size.larger
                    color: dlg.soft ? Colours.palette.m3onSurfaceVariant : Colours.palette.m3error
                }

                StyledText {
                    objectName: "shortcutMessage"
                    Layout.fillWidth: true
                    elide: Text.ElideRight
                    text: dlg.conflictId !== "" ? qsTr("Déjà utilisé par « %1 »").arg(dlg.conflictLabel) : qsTr(dlg.message)
                    font.pointSize: Appearance.font.size.small
                    color: dlg.soft ? Colours.palette.m3onSurfaceVariant : Colours.palette.m3error
                }

                TextButton {
                    visible: dlg.conflictId !== "" && dlg.failed
                    text: qsTr("Aller à « %1 »").arg(dlg.conflictLabel)
                    type: TextButton.Text
                    onClicked: {
                        const id = dlg.conflictId;
                        dlg.finish();
                        dlg.gotoShortcut(id);
                    }
                }
            }

            StyledText {
                Layout.alignment: Qt.AlignHCenter
                text: qsTr("Relâche tout pour valider · Échap seul pour annuler")
                font.pointSize: Appearance.font.size.smaller
                color: Colours.palette.m3outlineText
                opacity: dlg.recording && !dlg.failed ? 1 : 0

                Behavior on opacity {
                    Anim {
                        duration: Appearance.anim.durations.small
                    }
                }
            }
        }
    }
}
