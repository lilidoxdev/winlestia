// Zone de notification standard dans le dock (réglage standardTray) : icônes visibles de Bridge.trayIcons à l'échelle du dock,
// icônes masquées (NIS_HIDDEN) ou au-delà de maxVisible dans un popup de débordement. Aucune minuterie de sondage : tout suit l'état reçu.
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

    readonly property bool vertical: ["left", "right"].includes(Bridge.settings?.dockEdge ?? "left")
    readonly property int maxVisible: 6
    readonly property int cell: Appearance.px(38)
    readonly property int chevronWidth: Appearance.px(26)
    readonly property var all: (Bridge.settings?.standardTray ?? false) ? Array.from(Bridge.trayIcons ?? []) : []
    readonly property var primary: all.filter(i => !i.hidden).slice(0, maxVisible)
    readonly property var overflow: all.filter(i => i.hidden || root.primary.indexOf(i) < 0)
    readonly property real wanted: primary.length * cell + (overflow.length > 0 ? chevronWidth : 0)
    property real w: wanted
    Behavior on w {
        enabled: !Appearance.reducedEffects
        Anim {
            duration: Appearance.anim.durations.expressiveFastSpatial
            easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
        }
    }
    Layout.preferredWidth: vertical ? cell : w
    Layout.preferredHeight: vertical ? w : Appearance.px(40)
    implicitWidth: vertical ? cell : w
    implicitHeight: vertical ? w : Appearance.px(40)
    visible: w > 0.5
    clip: true

    ListModel {
        id: trayModel
    }
    // Modèle mis à jour en place (jamais recréé) pour que les transitions d'ajout et de retrait s'exécutent.
    function sync() {
        const keys = {};
        for (const icon of primary)
            keys[icon.key] = true;
        for (let n = trayModel.count - 1; n >= 0; n--)
            if (!keys[trayModel.get(n).trayKey])
                trayModel.remove(n);
        primary.forEach((icon, at) => {
            let found = -1;
            for (let j = at; j < trayModel.count; j++)
                if (trayModel.get(j).trayKey === icon.key) {
                    found = j;
                    break;
                }
            const row = {
                trayKey: icon.key,
                tip: icon.tip ?? "",
                label: icon.name ?? "",
                file: icon.icon ?? ""
            };
            if (found < 0) {
                trayModel.insert(Math.min(at, trayModel.count), row);
                return;
            }
            if (found !== at)
                trayModel.move(found, at, 1);
            for (const k in row)
                if (trayModel.get(at)[k] !== row[k])
                    trayModel.setProperty(at, k, row[k]);
        });
    }
    onPrimaryChanged: sync()
    Component.onCompleted: sync()

    ListView {
        id: list
        anchors.left: root.vertical ? undefined : parent.left
        anchors.top: root.vertical ? parent.top : undefined
        anchors.horizontalCenter: root.vertical ? parent.horizontalCenter : undefined
        anchors.verticalCenter: root.vertical ? undefined : parent.verticalCenter
        width: root.vertical ? Appearance.px(36) : root.primary.length * root.cell
        height: root.vertical ? root.primary.length * root.cell : Appearance.px(36)
        orientation: root.vertical ? ListView.Vertical : ListView.Horizontal
        spacing: root.cell - Appearance.px(36)
        interactive: false
        model: trayModel
        add: Transition {
            enabled: !Appearance.reducedEffects
            ParallelAnimation {
                Anim {
                    property: "opacity"
                    from: 0
                    to: 1
                    duration: Appearance.anim.durations.small
                }
                Anim {
                    property: "scale"
                    from: 0.6
                    to: 1
                    duration: Appearance.anim.durations.small
                }
            }
        }
        remove: Transition {
            enabled: !Appearance.reducedEffects
            ParallelAnimation {
                Anim {
                    property: "opacity"
                    to: 0
                    duration: Appearance.anim.durations.small
                }
                Anim {
                    property: "scale"
                    to: 0.6
                    duration: Appearance.anim.durations.small
                }
            }
        }
        displaced: Transition {
            enabled: !Appearance.reducedEffects
            Anim {
                property: root.vertical ? "y" : "x"
                duration: Appearance.anim.durations.expressiveFastEffects
                easing.bezierCurve: Appearance.anim.curves.standardDecel
            }
        }
        delegate: DockTrayIcon {
            required property string trayKey
            required property string tip
            required property string label
            required property string file
        }
    }

    IconButton {
        id: chevron
        objectName: "dockTrayOverflow"
        visible: root.overflow.length > 0
        anchors.right: root.vertical ? undefined : parent.right
        anchors.bottom: root.vertical ? parent.bottom : undefined
        anchors.horizontalCenter: root.vertical ? parent.horizontalCenter : undefined
        anchors.verticalCenter: root.vertical ? undefined : parent.verticalCenter
        implicitWidth: root.vertical ? Appearance.px(36) : root.chevronWidth
        implicitHeight: root.vertical ? root.chevronWidth : Appearance.px(36)
        icon: root.vertical ? "expand_more" : "expand_less"
        type: IconButton.Text
        rotation: overflowPopup.visible ? 180 : 0
        Accessible.name: qsTr("Icônes masquées")
        Behavior on rotation {
            enabled: !Appearance.reducedEffects
            Anim {
                duration: Appearance.anim.durations.small
            }
        }
        onClicked: overflowPopup.visible ? overflowPopup.close() : overflowPopup.open()
        HoverHandler {
            id: chevronHover
        }
        ShellToolTip {
            visible: chevronHover.hovered && !overflowPopup.visible
            delay: 400
            text: qsTr("Icônes masquées")
        }
    }

    C.Popup {
        id: overflowPopup
        parent: chevron
        popupType: C.Popup.Window
        x: root.vertical ? chevron.width + Appearance.spacing.small : chevron.width - width
        y: root.vertical ? chevron.height - height : -height - Appearance.spacing.small
        padding: Appearance.padding.small
        closePolicy: C.Popup.CloseOnEscape | C.Popup.CloseOnPressOutside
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
        // Une icône qui n'a pas pris le premier plan (ni menu ni fenêtre) laisserait le popup ouvert : une seule fermeture tardive.
        Timer {
            id: lateClose
            interval: 1500
            repeat: false
            onTriggered: overflowPopup.close()
        }
        // Plus d'icône masquée alors que le popup est ouvert : il n'afficherait rien.
        Connections {
            target: root
            function onOverflowChanged() {
                if (root.overflow.length === 0)
                    overflowPopup.close();
            }
        }
        background: Rectangle {
            color: Qt.alpha(Colours.palette.m3surfaceContainerHighest, .96)
            radius: Appearance.rounding.normal
            antialiasing: true
        }
        contentItem: Flow {
            spacing: Appearance.px(2)
            width: Math.min(root.overflow.length, 4) * root.cell
            Repeater {
                model: root.overflow
                DockTrayIcon {
                    required property var modelData
                    trayKey: modelData.key
                    tip: modelData.tip ?? ""
                    label: modelData.name ?? ""
                    file: modelData.icon ?? ""
                    onSent: lateClose.restart()
                }
            }
        }
    }
}
