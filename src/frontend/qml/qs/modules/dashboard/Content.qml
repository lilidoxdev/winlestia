pragma ComponentBehavior: Bound

import qs.components
import qs.components.filedialog
import qs.components.controls
import qs.config
import Quickshell
import Quickshell.Widgets
import QtQuick
import QtQuick.Layouts

Item {
    id: root

    required property PersistentProperties visibilities
    required property PersistentProperties state
    required property FileDialog facePicker
    readonly property real nonAnimWidth: view.implicitWidth + viewWrapper.anchors.margins * 2
    readonly property real nonAnimHeight: tabs.implicitHeight + tabs.anchors.topMargin + view.implicitHeight + viewWrapper.anchors.margins
        * 2

    // Largeur que l'hôte peut donner au tiroir (0 = sans contrainte). Les volets gardent leur mise en page naturelle et la
    // vue entière est mise à l'échelle uniformément, jamais sous minScale (en dessous, l'hôte cesse de rétrécir).
    property real availableWidth: 0
    // Hauteur que l'hôte peut donner au tiroir (0 = sans contrainte).
    property real availableHeight: 0
    readonly property real minScale: 0.7
    // Tout ce qui entoure les volets (onglets et marges) : indépendant de l'échelle, donc sans boucle de liaison.
    readonly property real chromeHeight: tabs.implicitHeight + tabs.anchors.topMargin + viewWrapper.anchors.margins * 2
    // La base d'échelle suit paneMaxWidth par un court glissement : un volet plus large mesuré tard adoucit l'échelle au lieu de la
    // faire sauter ;
    // les changements d'availableWidth dus au rail s'appliquent immédiatement.
    property real scaleBasis: paneMaxWidth
    Behavior on scaleBasis {
        enabled: !Appearance.reducedEffects
        Anim {
            duration: Appearance.anim.durations.small
        }
    }
    readonly property real viewScale: Math.max(minScale, Math.min(1,
        availableWidth > 0 ? (availableWidth - viewWrapper.anchors.margins * 2) / scaleBasis : 1,
        availableHeight > 0 ? (availableHeight - chromeHeight) / paneMaxHeight : 1))
    readonly property real minWidth: paneMaxWidth * minScale + viewWrapper.anchors.margins * 2
    // Largeur du tiroir hors échelle (indépendante de l'échelle : l'hôte calcule le recouvrement sans boucle de liaison).
    readonly property real naturalWidth: paneMaxWidth + viewWrapper.anchors.margins * 2

    // Cellule commune à tous les onglets : maximum des tailles ACTUELLES des volets (avec un minimum) ; elle peut redescendre.
    readonly property real paneMaxWidth: Math.max(Math.round(966 * Appearance.ui), dashPane.cachedWidth, mediaPane.cachedWidth,
        perfPane.cachedWidth, spacesPane.cachedWidth)
    readonly property real paneMaxHeight: Math.max(Math.round(450 * Appearance.ui), dashPane.cachedHeight, mediaPane.cachedHeight,
        perfPane.cachedHeight, spacesPane.cachedHeight)

    // Vrai pendant le glissement d'onglet ; Wrapper s'en sert pour n'activer sa couche hors écran qu'alors.
    readonly property bool animating: slide.running

    implicitWidth: nonAnimWidth
    implicitHeight: nonAnimHeight

    // Précharge les panneaux un par un (async) une fois le tableau de bord affiché ; en pause quand il est masqué.
    // Vrai pendant l'animation d'ouverture/fermeture du panneau : on n'y construit rien et on n'y remesure rien.
    readonly property bool panelBusy: Bridge.panelAnimating === true

    function preloadStep(): void {
        if (root.panelBusy)
            return;
        // Le panneau où se trouve l'utilisateur (ou vers lequel il bascule) passe toujours en premier.
        const cur = row.children[root.state.currentTab];
        if (cur && !cur.active)
            cur.active = true;
        for (let i = 0; i < row.children.length; i++) {
            const p = row.children[i];
            if (p.status === Loader.Loading)
                return;
            if (!p.active) {
                p.active = true;
                return;
            }
        }
    }

    // Différé : appliquer une taille peut relancer l'animation du panneau, donc réécrire panelBusy pendant sa propre évaluation.
    function flushPending(): void {
        if (root.panelBusy)
            return;
        for (let i = 0; i < row.children.length; i++)
            row.children[i].applyPending?.();
        root.preloadStep();
    }
    onPanelBusyChanged: {
        if (!panelBusy)
            Qt.callLater(flushPending);
    }
    Component.onCompleted: Qt.callLater(preloadStep)

    Tabs {
        id: tabs
        objectName: "dashboardTabs"

        anchors.top: parent.top
        anchors.left: parent.left
        anchors.right: parent.right
        anchors.topMargin: Appearance.padding.normal
        anchors.margins: Appearance.padding.large
        anchors.rightMargin: Appearance.padding.large + settingsButton.width + Appearance.padding.small

        nonAnimWidth: root.nonAnimWidth - anchors.leftMargin - anchors.rightMargin
        state: root.state
        separatorOverhang: settingsButton.width + Appearance.padding.small
    }

    // Les réglages restent toujours accessibles depuis le tableau de bord (Ctrl+Alt+Espace), même dock masqué.
    IconButton {
        id: settingsButton

        objectName: "dashboardSettingsButton"
        anchors.right: parent.right
        anchors.rightMargin: Appearance.padding.large
        anchors.verticalCenter: tabs.verticalCenter
        anchors.verticalCenterOffset: -Appearance.padding.small
        icon: "settings"
        type: IconButton.Text
        onClicked: Bridge.action("settings", {})
    }

    // Rognage simple, sans couche : une couche OpacityMask recompose son contenu et
    // rend le verre opaque derrière, ce qui cassait l'alpha unique partagé.
    Item {
        id: viewWrapper

        anchors.top: tabs.bottom
        anchors.left: parent.left
        anchors.right: parent.right
        anchors.bottom: parent.bottom
        anchors.margins: Appearance.padding.large

        clip: true

        Flickable {
            id: view

            readonly property int currentIndex: root.state.currentTab
            readonly property Pane currentItem: row.children[currentIndex]
            // Le panneau sortant reste affiché jusqu'à la fin du glissement ; lastIndex retient l'ancienne valeur.
            property int previousIndex: -1
            property int lastIndex: currentIndex

            onCurrentIndexChanged: {
                previousIndex = lastIndex;
                lastIndex = currentIndex;
                Qt.callLater(() => {
                    if (!slide.running)
                        previousIndex = -1;
                });
            }

            // Disposé à la taille naturelle des volets, puis mis à l'échelle ; la taille implicite est l'empreinte mise à l'échelle.
            width: root.paneMaxWidth
            height: root.paneMaxHeight
            scale: root.viewScale
            transformOrigin: Item.TopLeft

            flickableDirection: Flickable.HorizontalFlick

            implicitWidth: root.paneMaxWidth * root.viewScale
            implicitHeight: root.paneMaxHeight * root.viewScale

            contentX: currentItem.cellX
            contentWidth: row.implicitWidth
            contentHeight: row.implicitHeight

            onContentXChanged: {
                if (!moving)
                    return;

                const x = contentX - currentItem.cellX;
                if (x > root.paneMaxWidth / 2)
                    root.state.currentTab = Math.min(root.state.currentTab + 1, tabs.count - 1);
                else if (x < -root.paneMaxWidth / 2)
                    root.state.currentTab = Math.max(root.state.currentTab - 1, 0);
            }

            onDragEnded: {
                const x = contentX - currentItem.cellX;
                if (x > root.paneMaxWidth / 10)
                    root.state.currentTab = Math.min(root.state.currentTab + 1, tabs.count - 1);
                else if (x < -root.paneMaxWidth / 10)
                    root.state.currentTab = Math.max(root.state.currentTab - 1, 0);
                else
                    contentX = Qt.binding(() => currentItem.cellX);
            }

            RowLayout {
                id: row

                Pane {
                    id: dashPane
                    paneIndex: 0
                    sourceComponent: Dash {
                        visibilities: root.visibilities
                        state: root.state
                        facePicker: root.facePicker
                    }
                }

                Pane {
                    id: mediaPane
                    paneIndex: 1
                    sourceComponent: Media {
                        visibilities: root.visibilities
                    }
                }

                Pane {
                    id: perfPane
                    paneIndex: 2
                    sourceComponent: Performance {}
                }

                Pane {
                    id: spacesPane
                    paneIndex: 3
                    sourceComponent: Workspaces {
                        tabActive: root.state.currentTab === 3
                    }
                }
            }

            Behavior on contentX {
                Anim {
                    id: slide

                    onRunningChanged: if (!running)
                        view.previousIndex = -1

                    duration: Appearance.reducedEffects ? 0 : Appearance.anim.durations.expressiveEffects
                    easing.type: Easing.BezierSpline
                    easing.bezierCurve: Appearance.anim.curves.standardDecel
                }
            }
        }
    }

    component Pane: Loader {
        id: pane

        required property int paneIndex
        // Mesuré une fois chargé, pour que l'emplacement non chargé (et le premier glissement) ait la bonne taille.
        property real cachedWidth: Math.round(([823, 966, 835, 900][paneIndex] ?? 800) * Appearance.ui)
        property real cachedHeight: Math.round(([429, 340, 270, 450][paneIndex] ?? 340) * Appearance.ui)
        readonly property bool current: paneIndex === view.currentIndex
        readonly property bool shown: current || slide.running || view.dragging || view.moving || paneIndex === view.previousIndex

        Layout.alignment: Qt.AlignTop

        // Chaque panneau occupe une cellule fixe (max) ; des marges égales le centrent sur les deux axes.
        Layout.preferredWidth: cachedWidth
        Layout.preferredHeight: cachedHeight
        Layout.leftMargin: Math.max(0, (root.paneMaxWidth - cachedWidth) / 2)
        Layout.rightMargin: Layout.leftMargin
        Layout.topMargin: (root.paneMaxHeight - cachedHeight) / 2
        Layout.bottomMargin: Layout.topMargin
        // Début de la cellule du panneau (x inclut la marge de centrage).
        readonly property real cellX: x - Layout.leftMargin

        asynchronous: paneIndex > 0
        active: false

        // Mesures reçues pendant l'animation du panneau : appliquées à sa fin pour ne pas relayouter le tiroir en mouvement.
        property real pendingWidth: -1
        property real pendingHeight: -1

        function applyPending(): void {
            if (pendingWidth >= 0) {
                cachedWidth = pendingWidth;
                pendingWidth = -1;
            }
            if (pendingHeight >= 0) {
                cachedHeight = pendingHeight;
                pendingHeight = -1;
            }
        }

        // Layout ignore les éléments invisibles : on masque donc l'élément chargé plutôt que le Loader.
        Binding {
            target: pane.item
            property: "visible"
            value: pane.shown
            when: pane.item !== null
        }

        Connections {
            target: pane.item
            ignoreUnknownSignals: true

            function onImplicitWidthChanged(): void {
                if (root.panelBusy)
                    pane.pendingWidth = pane.item.implicitWidth;
                else
                    pane.cachedWidth = pane.item.implicitWidth;
            }

            function onImplicitHeightChanged(): void {
                if (root.panelBusy)
                    pane.pendingHeight = pane.item.implicitHeight;
                else
                    pane.cachedHeight = pane.item.implicitHeight;
            }
        }

        onLoaded: {
            cachedWidth = item.implicitWidth;
            cachedHeight = item.implicitHeight;
        }
        onStatusChanged: {
            if (status === Loader.Ready) {
                if (Bridge.panelProfiling === true)
                    Bridge.panelMark(["dash", "media", "performance", "workspaces"][paneIndex] + ":loaded");
                Qt.callLater(root.preloadStep);
            }
        }
        onCurrentChanged: if (current)
            active = true
        Component.onCompleted: if (current)
            active = true
    }
}
