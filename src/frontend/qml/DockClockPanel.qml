// Date et heure de Windows depuis l'horloge du dock : petite fenêtre indépendante au-dessus de l'horloge (mécanique de DockMenu).
import QtQuick
import QtQuick.Window
import QtQuick.Templates as T
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.services
import qs.config
import qs.modules.dashboard.dash as Dash

Window {
    id: panel
    title: "Winlestia · Date et heure"
    transientParent: null
    flags: Qt.Tool | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint
    color: "transparent"
    width: Math.max(380, Appearance.px(400))
    height: Math.min(maxWindowHeight, body.implicitHeight + 2 * pad)
    readonly property int maxWindowHeight: Bridge.screenHeight - Appearance.px(96)
    // Coins imbriqués : rayon intérieur = rayon extérieur − marge.
    readonly property int outerRadius: Appearance.rounding.large
    readonly property int pad: Appearance.px(8)
    readonly property int innerRadius: Math.max(0, outerRadius - pad)
    property real reveal: 1
    property real anchorX: 0
    property real anchorY: 0

    // Saisie : tant que rien n'est modifié, les champs suivent l'heure réelle ; une partie modifiée se fige, l'autre continue.
    property bool timeEdited: false
    property bool dateEdited: false
    property int editHour: 0
    property int editMinute: 0
    property date editDate: new Date()
    readonly property bool edited: timeEdited || dateEdited
    readonly property int hour: timeEdited ? editHour : Time.date.getHours()
    readonly property int minute: timeEdited ? editMinute : Time.date.getMinutes()
    readonly property date shownDate: dateEdited ? editDate : Time.date

    // État du moteur (settings.clock) ; « seq » avance à chaque demande terminée.
    readonly property var clockState: Bridge.settings.clock ?? ({})
    property string pending: "" // "set" ou "auto"
    property bool wantedAuto: false
    property int sentSeq: 0
    property string outcome: ""
    readonly property bool busy: pending !== "" || !!clockState.busy
    // Dernière fermeture automatique : le clic sur l'horloge qui l'a provoquée ne doit pas rouvrir.
    property double closedAt: 0

    function openAt(px, py) {
        anchorX = px;
        anchorY = py;
        // Une demande jamais partie (moteur absent) ne bloque pas le panneau à la réouverture.
        if (!clockState.busy)
            pending = "";
        if (!busy) {
            reset();
            outcome = "";
        }
        Bridge.action("clockRefresh", {});
        // Un seul panneau flottant à la fois.
        if (Bridge.window?.panelOpen)
            Bridge.closePanel();
        position();
        visible = true;
        if (!Appearance.reducedEffects)
            openAnim.restart();
        requestActivate();
        body.forceActiveFocus();
    }
    function position() {
        x = Math.max(Bridge.screenX + 8, Math.min(anchorX - width / 2, Bridge.screenX + Bridge.screenWidth - width - 8));
        y = Math.max(Bridge.screenY + 8, anchorY - height - 8);
    }
    function dismiss() {
        closedAt = Date.now();
        visible = false;
    }
    function reset() {
        timeEdited = false;
        dateEdited = false;
        hourField.typed = "";
        minuteField.typed = "";
        calendarState.currentDate = new Date();
    }
    function setTime(h, m) {
        if (busy)
            return;
        outcome = "";
        editHour = h;
        editMinute = m;
        timeEdited = true;
    }
    function pickDate(day) {
        if (busy || day.getFullYear() < 2000 || day.getFullYear() > 2099)
            return;
        outcome = "";
        editDate = day;
        dateEdited = true;
        calendarState.currentDate = day;
    }
    function apply() {
        if (busy || !edited)
            return;
        const now = new Date();
        const day = dateEdited ? editDate : now;
        send("set");
        Bridge.action("clockSet", {
            year: day.getFullYear(),
            month: day.getMonth() + 1,
            day: day.getDate(),
            hour: timeEdited ? editHour : now.getHours(),
            minute: timeEdited ? editMinute : now.getMinutes(),
            second: timeEdited ? 0 : now.getSeconds(),
            keepOffset: !timeEdited
        });
    }
    function setAuto(on) {
        if (busy)
            return;
        wantedAuto = on;
        send("auto");
        Bridge.action("clockAuto", {
            on: on
        });
    }
    function send(kind) {
        outcome = "";
        sentSeq = clockState.seq ?? 0;
        pending = kind;
    }
    onClockStateChanged: {
        // Réponse tardive à une demande restée « inconnue ».
        if (pending === "" && outcome === "unknown" && (clockState.seq ?? 0) > sentSeq + 1 && clockState.result !== "unknown") {
            outcome = clockState.result === "ok" ? "" : clockState.result;
            if (outcome === "")
                Time.refresh();
        }
        if (pending === "" || (clockState.seq ?? 0) <= sentSeq)
            return;
        const kind = pending;
        pending = "";
        if (clockState.result === "ok") {
            // L'horloge de Windows a sauté : le minuteur « à la minute » ne le voit pas tout seul.
            Time.refresh();
            reset();
            if (kind === "set")
                visible = false;
        } else
            outcome = clockState.result ?? "failed";
        if (visible) {
            wasActive = false;
            requestActivate();
        }
    }

    // Le panneau du haut qui s'ouvre ferme celui-ci au lieu de s'y superposer.
    Connections {
        target: Bridge.window
        enabled: panel.visible
        function onPanelOpenChanged() {
            if (Bridge.window?.panelOpen && !panel.busy)
                panel.visible = false;
        }
    }
    onHeightChanged: if (visible)
        position()
    onWidthChanged: if (visible)
        position()
    // L'invite UAC vole le focus : pendant une demande, le panneau reste ouvert pour afficher l'issue.
    property bool wasActive: false
    onActiveChanged: {
        if (active)
            wasActive = true;
        else if (visible && wasActive && !busy) {
            wasActive = false;
            dismiss();
        }
    }
    onVisibleChanged: if (!visible) {
        wasActive = false;
        if (!busy)
            outcome = "";
    }
    Timer {
        objectName: "clockOutsideTimer"
        interval: 100
        repeat: true
        running: panel.visible && !panel.busy
        onTriggered: if (Bridge.menuOutsideClick(panel.x, panel.y, panel.width, panel.height))
            panel.dismiss()
    }
    Shortcut {
        sequence: "Escape"
        enabled: panel.visible
        onActivated: panel.visible = false
    }
    NumberAnimation {
        id: openAnim
        target: panel
        property: "reveal"
        from: 0
        to: 1
        duration: Appearance.anim.durations.expressiveFastEffects
        easing.type: Easing.BezierSpline
        easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
    }
    QtObject {
        id: calendarState
        property date currentDate: new Date()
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
    // Un des deux grands champs : molette, chevrons, flèches haut / bas, saisie des chiffres.
    component TimeField: Column {
        id: field
        property int value
        property int maximum
        property string label
        property string typed: ""
        property Item following
        property real wheelRest: 0
        property alias box: box
        signal changed(int value)
        function step(delta) {
            typed = "";
            changed((value + delta + maximum + 1) % (maximum + 1));
        }
        // Deux chiffres au plus ; dès que la suite est impossible, on passe au champ suivant.
        function type(digit) {
            let next = typed === "" ? digit : Number(typed) * 10 + digit;
            if (next > maximum)
                next = digit;
            const done = typed !== "" || next * 10 > maximum;
            typed = done ? "" : String(next);
            changed(next);
            if (done)
                following?.forceActiveFocus(Qt.TabFocusReason);
        }
        spacing: Appearance.px(2)
        IconButton {
            anchors.horizontalCenter: parent.horizontalCenter
            type: IconButton.Text
            icon: "keyboard_arrow_up"
            accessibleName: qsTr("Augmenter") + " : " + field.label
            disabled: panel.busy
            onClicked: field.step(1)
        }
        StyledRect {
            id: box
            width: Appearance.px(112)
            height: digits.implicitHeight + Appearance.padding.smaller
            radius: panel.innerRadius
            color: activeFocus ? Qt.alpha(Colours.palette.m3primary, .16) : Qt.alpha(Colours.palette.m3onSurface, .07)
            activeFocusOnTab: !panel.busy
            Accessible.role: Accessible.SpinBox
            Accessible.name: field.label + " : " + digits.text
            Accessible.onIncreaseAction: field.step(1)
            Accessible.onDecreaseAction: field.step(-1)
            onActiveFocusChanged: if (!activeFocus)
                field.typed = ""
            Keys.onPressed: event => {
                if (event.key === Qt.Key_Up || event.key === Qt.Key_Down)
                    field.step(event.key === Qt.Key_Up ? 1 : -1);
                else if (event.key >= Qt.Key_0 && event.key <= Qt.Key_9)
                    field.type(event.key - Qt.Key_0);
                else
                    return;
                event.accepted = true;
            }
            FocusRing {
                target: box
            }
            StateLayer {
                disabled: panel.busy
                function onClicked() {
                    box.forceActiveFocus(Qt.MouseFocusReason);
                }
                onWheel: wheel => {
                    field.wheelRest += wheel.angleDelta.y;
                    const steps = Math.trunc(field.wheelRest / 120);
                    if (steps !== 0) {
                        field.wheelRest -= steps * 120;
                        field.step(steps);
                    }
                }
            }
            StyledText {
                id: digits
                anchors.centerIn: parent
                text: String(field.value).padStart(2, "0")
                font.family: Appearance.font.family.clock
                font.pointSize: Appearance.font.size.extraLarge * 1.7
                font.weight: 600
                color: panel.timeEdited ? Colours.palette.m3primary : Colours.palette.m3onSurface
            }
        }
        IconButton {
            anchors.horizontalCenter: parent.horizontalCenter
            type: IconButton.Text
            icon: "keyboard_arrow_down"
            accessibleName: qsTr("Diminuer") + " : " + field.label
            disabled: panel.busy
            onClicked: field.step(-1)
        }
    }

    Item {
        id: surface
        anchors.fill: parent
        opacity: panel.reveal
        transform: Scale {
            origin.x: Math.max(0, Math.min(panel.width, panel.anchorX - panel.x))
            origin.y: panel.height
            xScale: .94 + .06 * panel.reveal
            yScale: xScale
        }
        GlassSurface {
            objectName: "clockBackground"
            anchors.fill: parent
            radius: panel.outerRadius
            level: "menu"
        }
        Flickable {
            id: scroller
            anchors.fill: parent
            anchors.margins: panel.pad
            clip: true
            contentWidth: width
            contentHeight: body.implicitHeight
            boundsBehavior: Flickable.StopAtBounds
            interactive: contentHeight > height
            T.ScrollBar.vertical: T.ScrollBar {
                id: thinBar
                parent: surface
                x: surface.width - width - 2
                y: panel.outerRadius
                height: surface.height - 2 * panel.outerRadius
                implicitWidth: 4
                minimumSize: .1
                visible: size < 1
                contentItem: Rectangle {
                    implicitWidth: 4
                    radius: 2
                    color: Qt.alpha(Colours.palette.m3onSurfaceVariant, thinBar.pressed || thinBar.hovered ? .8 : .45)
                }
            }
            Column {
                id: body
                width: scroller.width
                spacing: Appearance.px(2)
                focus: true
                // Entrée applique (les boutons et l'interrupteur consomment la leur).
                Keys.onPressed: event => {
                    if (event.key !== Qt.Key_Return && event.key !== Qt.Key_Enter)
                        return;
                    panel.apply();
                    event.accepted = true;
                }
                Row {
                    anchors.horizontalCenter: parent.horizontalCenter
                    topPadding: Appearance.padding.smaller
                    spacing: Appearance.spacing.small
                    TimeField {
                        id: hourField
                        objectName: "clockHour"
                        box.objectName: "clockHourBox"
                        label: qsTr("Heures")
                        value: panel.hour
                        maximum: 23
                        following: minuteField.box
                        onChanged: value => panel.setTime(value, panel.minute)
                    }
                    StyledText {
                        anchors.verticalCenter: parent.verticalCenter
                        anchors.verticalCenterOffset: Appearance.padding.smaller / 2
                        text: ":"
                        font.family: Appearance.font.family.clock
                        font.pointSize: Appearance.font.size.extraLarge * 1.4
                        font.weight: 600
                        color: Colours.palette.m3primary
                    }
                    TimeField {
                        id: minuteField
                        objectName: "clockMinute"
                        box.objectName: "clockMinuteBox"
                        label: qsTr("Minutes")
                        value: panel.minute
                        maximum: 59
                        onChanged: value => panel.setTime(panel.hour, value)
                    }
                }
                StyledText {
                    objectName: "clockDate"
                    width: parent.width
                    horizontalAlignment: Text.AlignHCenter
                    topPadding: Appearance.padding.small
                    text: {
                        const s = Time.formatDate(panel.shownDate, "dddd d MMMM yyyy");
                        return s.charAt(0).toUpperCase() + s.slice(1);
                    }
                    font.pointSize: Appearance.font.size.normal
                    font.weight: Font.Medium
                    color: panel.dateEdited ? Colours.palette.m3primary : Colours.palette.m3onSurfaceVariant
                    elide: Text.ElideRight
                }
                Dash.Calendar {
                    objectName: "clockCalendar"
                    state: calendarState
                    picking: true
                    selected: panel.shownDate
                    enabled: !panel.busy
                    onPicked: day => panel.pickDate(day)
                }
                Line {
                    width: parent.width
                }
                RowLayout {
                    x: Appearance.padding.normal
                    width: parent.width - 2 * x
                    height: Appearance.px(42)
                    spacing: Appearance.spacing.normal
                    MaterialIcon {
                        text: "sync"
                        font.pointSize: Appearance.font.size.large
                        color: Colours.palette.m3onSurfaceVariant
                    }
                    StyledText {
                        Layout.fillWidth: true
                        text: qsTr("Heure automatique")
                        font.pointSize: Appearance.font.size.small
                        elide: Text.ElideRight
                    }
                    StyledSwitch {
                        id: autoSwitch
                        objectName: "clockAutoSwitch"
                        accessibleName: qsTr("Heure automatique")
                        enabled: !panel.busy
                        checked: panel.pending === "auto" ? panel.wantedAuto : !!panel.clockState.auto
                        onClicked: {
                            const on = checked;
                            checked = Qt.binding(() => panel.pending === "auto" ? panel.wantedAuto : !!panel.clockState.auto);
                            panel.setAuto(on);
                        }
                    }
                }
                StyledText {
                    objectName: "clockStatus"
                    visible: text !== ""
                    x: Appearance.padding.normal
                    width: parent.width - 2 * x
                    bottomPadding: Appearance.padding.small
                    wrapMode: Text.WordWrap
                    text: panel.busy ? qsTr("En attente de Windows…")
                        : panel.outcome === "declined" ? qsTr("Autorisation refusée, l'heure n'a pas changé.")
                        : panel.outcome === "unknown" ? qsTr("Résultat inconnu : Windows n'a pas encore répondu.")
                        : panel.outcome !== "" ? qsTr("Windows n'a pas pu changer l'heure.") : ""
                    font.pointSize: Appearance.font.size.small
                    color: panel.busy ? Colours.palette.m3onSurfaceVariant : Colours.palette.m3error
                    Accessible.role: Accessible.AlertMessage
                    Accessible.name: text
                }
                Line {
                    width: parent.width
                }
                RowLayout {
                    // Retrait : le bouton plein et son contour de focus ne touchent pas le bord découpé.
                    x: Appearance.px(4)
                    width: parent.width - 2 * x
                    height: implicitHeight + Appearance.padding.small
                    spacing: Appearance.spacing.small
                    TextButton {
                        objectName: "clockSettings"
                        type: TextButton.Text
                        text: qsTr("Paramètres Windows")
                        font.pointSize: Appearance.font.size.small
                        onClicked: {
                            Bridge.action("clockSettings", {});
                            panel.visible = false;
                        }
                    }
                    Item {
                        Layout.fillWidth: true
                    }
                    TextButton {
                        objectName: "clockCancel"
                        type: TextButton.Text
                        text: qsTr("Annuler")
                        font.pointSize: Appearance.font.size.small
                        enabled: panel.edited && !panel.busy
                        opacity: enabled ? 1 : .4
                        onClicked: {
                            panel.outcome = "";
                            panel.reset();
                        }
                    }
                    TextButton {
                        objectName: "clockApply"
                        text: qsTr("Appliquer")
                        font.pointSize: Appearance.font.size.small
                        enabled: panel.edited && !panel.busy
                        opacity: enabled ? 1 : .4
                        onClicked: panel.apply()
                    }
                }
            }
        }
    }
}
