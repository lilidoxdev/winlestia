pragma ComponentBehavior: Bound

import qs.components
import qs.components.controls
import qs.services
import qs.config
import Quickshell
import Quickshell.Widgets
import QtQuick
import QtQuick.Controls

Item {
    id: root

    signal tabPressed(int index)

    // Vrai pour la bande repliée (peek) de Main.qml ; faux pour les onglets du panneau déplié.
    property bool strip: false
    required property real nonAnimWidth
    required property PersistentProperties state
    property real separatorOverhang: 0
    readonly property alias count: bar.count
    // ~260 ms ; suit l'échelle des animations (effets allégés = quasi instantané).
    readonly property int switchDuration: Appearance.anim.durations.expressiveEffects

    implicitHeight: bar.implicitHeight + indicator.implicitHeight + indicator.anchors.topMargin + separator.implicitHeight

    TabBar {
        id: bar

        anchors.left: parent.left
        anchors.right: parent.right
        anchors.top: parent.top

        currentIndex: root.state.currentTab
        background: null

        onCurrentIndexChanged: root.state.currentTab = currentIndex

        Tab {
            iconName: "dashboard"
            text: qsTr("Dashboard")
        }

        Tab {
            iconName: "queue_music"
            text: qsTr("Media")
        }

        Tab {
            iconName: "speed"
            text: qsTr("Performance")
        }

        Tab {
            iconName: "workspaces"
            text: qsTr("Workspaces")
        }

        // Tab {
        //     iconName: "workspaces"
        //     text: qsTr("Workspaces")
        // }
    }

    Item {
        id: indicator

        anchors.top: bar.bottom
        anchors.topMargin: Config.dashboard.sizes.tabIndicatorSpacing

        implicitWidth: bar.currentItem.implicitWidth
        implicitHeight: Config.dashboard.sizes.tabIndicatorHeight

        x: {
            const tab = bar.currentItem;
            const width = (root.nonAnimWidth - bar.spacing * (bar.count - 1)) / bar.count;
            return width * tab.TabBar.index + (width - tab.implicitWidth) / 2;
        }

        clip: true

        StyledRect {
            anchors.top: parent.top
            anchors.left: parent.left
            anchors.right: parent.right
            implicitHeight: parent.implicitHeight * 2

            color: Colours.palette.m3primary
            radius: Appearance.rounding.full
        }

        // Glissement interruptible : chaque nouvelle cible reprend depuis la position courante (la dernière gagne).
        Behavior on x {
            Anim {
                duration: root.switchDuration
                easing.type: Easing.BezierSpline
                easing.bezierCurve: Appearance.anim.curves.standardDecel
            }
        }

        Behavior on implicitWidth {
            Anim {
                duration: root.switchDuration
                easing.type: Easing.BezierSpline
                easing.bezierCurve: Appearance.anim.curves.standardDecel
            }
        }
    }

    StyledRect {
        id: separator

        anchors.top: indicator.bottom
        anchors.left: parent.left
        anchors.right: parent.right
        // Le trait court jusqu'au bord du tableau de bord, sous la roue des réglages.
        anchors.rightMargin: -root.separatorOverhang

        implicitHeight: 1
        color: Colours.palette.m3outlineVariant
    }

    component Tab: TabButton {
        id: tab

        required property string iconName
        readonly property bool current: TabBar.tabBar.currentItem === this

        background: null

        contentItem: CustomMouseArea {
            id: mouse

            implicitWidth: Math.max(icon.width, label.width)
            implicitHeight: icon.height + label.height

            cursorShape: Qt.PointingHandCursor

            // Survol : bascule après un court délai d'intention (balayage en diagonale sans clignoter chaque page).
            // Timer à usage unique, inactif hors survol ; le clic reste immédiat.
            Timer {
                id: hoverIntent

                interval: 50
                // Bande repliée : n'importe quel onglet (même le courant) déplie. Panneau déplié : seulement un autre onglet.
                onTriggered: if (Bridge.panelAnimating !== true && (root.strip || root.state.currentTab !== tab.TabBar.index)) {
                    root.state.currentTab = tab.TabBar.index;
                    Bridge.openTab(tab.TabBar.index);
                }
            }

            // Bande repliée : curseur sur un onglet à la fin de l'animation suffit, sans mouvement.
            // Panneau déplié : le survol seul (contenu qui glisse sous un curseur immobile) ne déclenche rien ;
            // un vrai mouvement est requis, y compris s'il a eu lieu pendant l'animation.
            Connections {
                target: Bridge

                function onPanelAnimatingChanged(): void {
                    if (Bridge.panelAnimating === true || !hoverHandler.hovered || hoverIntent.running
                        || !(Bridge.settings.hoverTabs ?? true))
                        return;
                    if (root.strip || (hoverHandler.moved && root.state.currentTab !== tab.TabBar.index))
                        hoverIntent.start();
                }
            }

            HoverHandler {
                id: hoverHandler

                property point origin
                property bool moved: false

                enabled: Bridge.settings.hoverTabs ?? true
                onHoveredChanged: {
                    origin = point.position;
                    moved = false;
                    hoverIntent.stop();
                    if (hovered && root.strip && Bridge.panelAnimating !== true)
                        hoverIntent.start();
                }
                onPointChanged: {
                    if (!hovered || moved)
                        return;
                    const dx = point.position.x - origin.x;
                    const dy = point.position.y - origin.y;
                    if (dx * dx + dy * dy <= 4)
                        return;
                    moved = true;
                    if (!hoverIntent.running && Bridge.panelAnimating !== true
                        && (root.strip || root.state.currentTab !== tab.TabBar.index))
                        hoverIntent.start();
                }
            }

            onPressed: event => {
                root.state.currentTab = tab.TabBar.index;
                Bridge.openTab(tab.TabBar.index);

                const stateY = stateWrapper.y;
                rippleAnim.x = event.x;
                rippleAnim.y = event.y - stateY;

                const dist = (ox, oy) => ox * ox + oy * oy;
                rippleAnim.radius = Math.sqrt(Math.max(dist(event.x, event.y + stateY), dist(event.x, stateWrapper.height - event.y),
                    dist(width - event.x, event.y + stateY), dist(width - event.x, stateWrapper.height - event.y)));

                rippleAnim.restart();
            }

            function onWheel(event: WheelEvent): void {
                if (event.angleDelta.y < 0)
                    root.state.currentTab = Math.min(root.state.currentTab + 1, bar.count - 1);
                else if (event.angleDelta.y > 0)
                    root.state.currentTab = Math.max(root.state.currentTab - 1, 0);
            }

            SequentialAnimation {
                id: rippleAnim

                property real x
                property real y
                property real radius

                PropertyAction {
                    target: ripple
                    property: "x"
                    value: rippleAnim.x
                }
                PropertyAction {
                    target: ripple
                    property: "y"
                    value: rippleAnim.y
                }
                PropertyAction {
                    target: ripple
                    property: "opacity"
                    value: 0.08
                }
                Anim {
                    target: ripple
                    properties: "implicitWidth,implicitHeight"
                    from: 0
                    to: rippleAnim.radius * 2
                    duration: Appearance.anim.durations.normal
                    easing.bezierCurve: Appearance.anim.curves.standardDecel
                }
                Anim {
                    target: ripple
                    property: "opacity"
                    to: 0
                    duration: Appearance.anim.durations.normal
                    easing.type: Easing.BezierSpline
                    easing.bezierCurve: Appearance.anim.curves.standard
                }
            }

            Item {
                id: stateWrapper

                anchors.left: parent.left
                anchors.right: parent.right
                anchors.verticalCenter: parent.verticalCenter
                implicitHeight: parent.height + Config.dashboard.sizes.tabIndicatorSpacing * 2

                clip: true

                StyledRect {
                    id: stateLayer

                    anchors.fill: parent

                    color: tab.current ? Colours.palette.m3primary : Colours.palette.m3onSurface
                    opacity: mouse.pressed ? 0.1 : tab.hovered ? 0.08 : 0

                    Behavior on opacity {
                        Anim {}
                    }
                }

                StyledRect {
                    id: ripple

                    radius: Appearance.rounding.full
                    color: tab.current ? Colours.palette.m3primary : Colours.palette.m3onSurface
                    opacity: 0

                    transform: Translate {
                        x: -ripple.width / 2
                        y: -ripple.height / 2
                    }
                }
            }

            MaterialIcon {
                id: icon

                anchors.horizontalCenter: parent.horizontalCenter
                anchors.bottom: label.top

                text: tab.iconName
                color: Bridge.themeMode === "auto" ? Qt.alpha(Colours.palette.m3primary,
                    tab.current ? 1 : .78) : tab.current ? Colours.palette.m3primary : Colours.palette.m3onSurfaceVariant
                fill: tab.current ? 1 : 0
                font.pointSize: Appearance.font.size.large

                Behavior on fill {
                    Anim {}
                }
            }

            StyledText {
                id: label

                anchors.horizontalCenter: parent.horizontalCenter
                anchors.bottom: parent.bottom

                text: tab.text
                color: tab.current ? Colours.palette.m3primary : Colours.palette.m3onSurfaceVariant
            }
        }
    }
}
