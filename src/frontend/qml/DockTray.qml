// Zone de notification standard dans le dock : toutes les icônes de Bridge.trayIcons vivent dans le panneau ouvert par le déclencheur
// (miniatures, "+N", chevron) ; aucune icône n'est posée directement dans la barre. Aucune minuterie de sondage : tout suit l'état reçu.
import QtQuick
import QtQuick.Layouts
import QtQuick.Controls as C
import qs.components
import qs.components.controls
import qs.config
import qs.services

Item {
    id: root
    objectName: "dockTray"

    readonly property int cell: Appearance.px(38)
    // Déclencheur du panneau : jusqu'à 3 miniatures des icônes du panneau, "+N" au-delà, puis le chevron.
    property real k: 1  // échelle du dock
    readonly property int miniSize: Math.round(Appearance.px(18) * k)
    readonly property int miniStep: miniSize + Math.round(Appearance.px(5) * k)
    // Panneau horizontal : au plus 6 par rangée, puis 3 rangées maximum.
    readonly property int cols: Math.max(1, Math.min(overflow.length, Math.max(6, Math.ceil(overflow.length / 3))))
    readonly property int rows: Math.max(1, Math.ceil(overflow.length / cols))
    readonly property int glyphWidth: Math.round(Appearance.px(16) * k)
    readonly property int miniShown: Math.min(overflow.length, 3)
    readonly property int chevronWidth: Appearance.px(8) + miniSize + (miniShown - 1) * miniStep
        + (overflow.length > miniShown ? plusLabel.implicitWidth + Appearance.px(4) : 0) + Appearance.px(2) + glyphWidth
    readonly property var overflow: Array.from(Bridge.trayIcons ?? [])
    // Les Repeater ne suivent que les clés : une chaîne identique n'émet pas de changement, les délégués restent en place.
    readonly property string keySignature: JSON.stringify(overflow.map(i => i.key))
    readonly property var overflowKeys: JSON.parse(keySignature)
    // Icône du délégué `index` ; le rang parmi les clés égales évite d'en confondre deux. Vide si elle vient de disparaître.
    function iconAt(index) {
        const key = overflowKeys[index];
        const rank = overflowKeys.slice(0, index).filter(k => k === key).length;
        return overflow.filter(i => i.key === key)[rank] ?? ({});
    }
    readonly property real wanted: overflow.length > 0 ? chevronWidth : 0
    // Passé par le dock : pas d'animation de largeur avant la mise en place initiale (évite le saut au premier affichage).
    property bool settled: false
    property real w: wanted
    Behavior on w {
        enabled: root.settled && !Appearance.reducedEffects
        Anim {
            duration: Appearance.anim.durations.expressiveFastSpatial
            easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
        }
    }
    Layout.preferredWidth: w
    implicitHeight: Appearance.px(40)
    visible: w > 0.5
    clip: true

    // Panneau ouvert : le dock le compte comme un menu ouvert (il reste affiché).
    readonly property bool open: overflowPopup.visible
    // Menu natif d'une application en cours (clic droit) : le panneau reste ouvert et ne se ferme plus à la perte d'activation ; le
    // backend signale la fin du menu (Bridge.trayMenu.ends, événement MENUEND du crochet existant du dock) et le panneau se ferme alors.
    property bool menuPending: false
    // Confirmation d'arrêt en cours (clé de l'icône et nom affiché) : le panneau reste ouvert, Échap annule la confirmation seule.
    property string killKey: ""
    property string killName: ""
    readonly property int menuEnds: Bridge.trayMenu?.ends ?? 0
    onMenuEndsChanged: {
        if (menuPending) {
            menuPending = false;
            menuGuard.stop();
            overflowPopup.close();
        }
    }
    // Filet, un seul tir après un clic droit : si aucun menu ne s'est ouvert (application sans menu), le panneau redevient normal.
    Timer {
        id: menuGuard
        interval: 2500
        repeat: false
        onTriggered: if (!(Bridge.trayMenu?.active ?? false))
            root.menuPending = false
    }
    // Clic gauche / double : relayé après la fermeture du panneau (le démasquage de notre popup ne gêne pas l'application). Clic droit :
    // envoyé tout de suite, sans fermer ni activer quoi que ce soit côté shell, pour ne pas annuler le menu de l'application.
    property var pending: null
    function relay(key, kind, point) {
        if (kind === "right") {
            menuPending = true;
            menuGuard.restart();
            Bridge.action("trayClick", {
                key: key,
                kind: kind,
                x: point.x,
                y: point.y
            });
            return;
        }
        pending = {
            key: key,
            kind: kind,
            x: point.x,
            y: point.y
        };
        if (overflowPopup.visible)
            overflowPopup.close();
        else
            flush();
    }
    function flush() {
        const p = pending;
        pending = null;
        if (p)
            Bridge.action("trayClick", p);
    }

    Item {
        id: chevron
        objectName: "dockTrayOverflow"
        visible: root.overflow.length > 0
        anchors.right: parent.right
        anchors.verticalCenter: parent.verticalCenter
        implicitWidth: root.chevronWidth
        width: implicitWidth
        height: Math.round(Appearance.px(36) * root.k)
        Accessible.role: Accessible.Button
        Accessible.name: qsTr("Applications en arrière-plan")
        Accessible.onPressAction: toggle()
        activeFocusOnTab: visible
        function toggle() {
            overflowPopup.visible ? overflowPopup.close() : overflowPopup.open();
        }
        Keys.onReturnPressed: toggle()
        Keys.onEnterPressed: toggle()
        Keys.onSpacePressed: toggle()
        FocusRing {
            target: chevron
        }
        StateLayer {
            radius: Appearance.rounding.normal
            function onClicked() {
                chevron.toggle();
            }
        }
        // Miniatures côte à côte, à la taille des autres pictogrammes ; le reste vit dans le panneau ("+N").
        Item {
            id: stack
            x: Appearance.px(4)
            anchors.verticalCenter: parent.verticalCenter
            width: root.miniSize + (root.miniShown - 1) * root.miniStep
            height: root.miniSize
            Repeater {
                model: root.overflowKeys.slice(0, 3)
                Rectangle {
                    required property int index
                    readonly property var entry: root.iconAt(index)
                    readonly property int ring: 0
                    x: index * root.miniStep - ring
                    y: 0
                    z: 3 - index
                    width: root.miniSize + ring * 2
                    height: width
                    radius: Appearance.rounding.small
                    color: "transparent"
                    Image {
                        id: mini
                        anchors.centerIn: parent
                        width: root.miniSize
                        height: root.miniSize
                        sourceSize.width: Math.ceil(root.miniSize * Screen.devicePixelRatio)
                        sourceSize.height: Math.ceil(root.miniSize * Screen.devicePixelRatio)
                        source: (entry.icon ?? "") !== "" ? Bridge.localUrl(entry.icon) : ""
                        asynchronous: true
                        fillMode: Image.PreserveAspectFit
                    }
                    MaterialIcon {
                        anchors.centerIn: parent
                        visible: mini.status !== Image.Ready
                        text: "apps"
                        font.pointSize: Appearance.font.size.small
                        color: Colours.palette.m3onSurfaceVariant
                    }
                }
            }
        }
        StyledText {
            id: plusLabel
            visible: root.overflow.length > root.miniShown
            anchors.left: stack.right
            anchors.leftMargin: Appearance.px(4)
            anchors.verticalCenter: parent.verticalCenter
            text: "+" + (root.overflow.length - root.miniShown)
            font.pointSize: Appearance.font.size.small
            color: Colours.palette.m3onSurfaceVariant
        }
        MaterialIcon {
            id: chevronGlyph
            width: root.glyphWidth
            horizontalAlignment: Text.AlignHCenter
            anchors.right: parent.right
            anchors.verticalCenter: parent.verticalCenter
            text: "expand_less"
            font.pointSize: Appearance.font.size.small
            color: Colours.palette.m3onSurfaceVariant
            rotation: overflowPopup.visible ? 180 : 0
            Behavior on rotation {
                enabled: !Appearance.reducedEffects
                Anim {
                    duration: Appearance.anim.durations.small
                }
            }
        }
        HoverHandler {
            id: chevronHover
        }
        ShellToolTip {
            visible: chevronHover.hovered && !overflowPopup.visible
            delay: 400
            text: qsTr("Applications en arrière-plan")
        }
    }

    C.Popup {
        id: overflowPopup
        parent: chevron
        popupType: C.Popup.Window
        x: chevron.width - width + shiftX
        // Posé juste au-dessus du dock : on remonte de la distance entre le haut de la barre (dockClip) et le déclencheur.
        y: -height - Appearance.spacing.small - barGap
        padding: Appearance.padding.normal
        width: Math.max(root.cols * root.cell, root.killKey !== "" ? Appearance.px(200) : 0) + leftPadding + rightPadding
        height: Math.max(root.rows * root.cell, root.killKey !== "" ? confirmBox.implicitHeight : 0) + topPadding + bottomPadding
        focus: true
        closePolicy: root.killKey !== "" ? C.Popup.NoAutoClose : root.menuPending ? C.Popup.CloseOnEscape
            : (C.Popup.CloseOnEscape | C.Popup.CloseOnPressOutside)
        property real barGap: 0
        // Décalage horizontal qui garde le panneau dans l'écran (coordonnées globales logiques).
        property real shiftX: 0
        onAboutToShow: {
            let bar = root.parent;
            while (bar && bar.objectName !== "dockClip")
                bar = bar.parent;
            const left = chevron.mapToGlobal(0, 0).x + chevron.width - width;
            const lo = Screen.virtualX + Appearance.spacing.small;
            const hi = Screen.virtualX + Screen.width - width - Appearance.spacing.small;
            shiftX = Math.max(lo, Math.min(left, hi)) - left;
            barGap = bar ? Math.max(0, chevron.mapToItem(bar, 0, 0).y) : 0;
        }
        enter: Transition {
            enabled: !Appearance.reducedEffects
            Anim {
                property: "opacity"
                from: 0
                to: 1
                duration: Appearance.anim.durations.small
            }
        }
        exit: Transition {
            enabled: !Appearance.reducedEffects
            Anim {
                property: "opacity"
                to: 0
                duration: Appearance.anim.durations.small
            }
        }
        onClosed: {
            root.killKey = "";
            root.menuPending = false;
            menuGuard.stop();
            root.flush();
        }
        // Plus d'icône masquée alors que le popup est ouvert : il n'afficherait rien.
        Connections {
            target: root
            function onOverflowChanged() {
                if (root.overflow.length === 0)
                    overflowPopup.close();
            }
        }
        background: GlassSurface {
            radius: Appearance.rounding.large
            level: "menu"   // teinte la plus dense, sans ombre (coupée net au bord de la fenêtre)
            antialiasing: true
        }
        contentItem: Item {
            Flow {
                anchors.fill: parent
                spacing: Appearance.px(2)
                visible: root.killKey === ""
                // Rangée horizontale ; au-delà de 6 icônes, retour à la ligne sur 3 rangées au plus.
                Repeater {
                    model: root.overflowKeys
                    DockTrayIcon {
                        required property string modelData
                        required property int index
                        readonly property var entry: root.iconAt(index)
                        trayKey: modelData
                        tip: entry.tip ?? ""
                        label: entry.name ?? ""
                        file: entry.icon ?? ""
                        canKill: entry.canKill === true
                        onRelay: (kind, point) => root.relay(modelData, kind, point)
                        onKillRequested: {
                            root.killKey = modelData;
                            root.killName = entry.name || entry.tip || "";
                            confirmBox.forceActiveFocus();
                        }
                    }
                }
            }
            // Confirmation d'arrêt, dans le panneau.
            Column {
                id: confirmBox
                objectName: "dockTrayConfirm"
                visible: root.killKey !== ""
                anchors.left: parent.left
                anchors.right: parent.right
                anchors.verticalCenter: parent.verticalCenter
                spacing: Appearance.padding.normal
                Keys.onEscapePressed: root.killKey = ""
                StyledText {
                    width: parent.width
                    horizontalAlignment: Text.AlignHCenter
                    text: qsTr("Arrêter %1 ?").arg(root.killName)
                    font.pointSize: Appearance.font.size.normal
                    elide: Text.ElideRight
                }
                Row {
                    anchors.horizontalCenter: parent.horizontalCenter
                    spacing: Appearance.padding.small
                    IconTextButton {
                        objectName: "dockTrayKillYes"
                        text: qsTr("Oui")
                        onClicked: {
                            Bridge.action("trayKill", {
                                key: root.killKey
                            });
                            root.killKey = "";
                        }
                    }
                    IconTextButton {
                        objectName: "dockTrayKillNo"
                        text: qsTr("Non")
                        type: IconTextButton.Text
                        onClicked: root.killKey = ""
                    }
                }
            }
        }
    }
}
