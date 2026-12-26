pragma ComponentBehavior: Bound

import qs.components
import qs.components.filedialog
import qs.config
import qs.utils
import Caelestia
import Quickshell
import QtQuick

Item {
    id: root

    required property PersistentProperties visibilities
    readonly property PersistentProperties dashState: PersistentProperties {
        property int currentTab
        property date currentDate: new Date()

        reloadableId: "dashboardState"
    }
    readonly property FileDialog facePicker: FileDialog {
        title: qsTr("Choisir une photo de profil")
        filterLabel: qsTr("Fichiers image")
        filters: Images.validImageExtensions
        onAccepted: path => {
            if (CUtils.copyFile(Qt.resolvedUrl(path), Qt.resolvedUrl(`${Paths.home}/.face`)))
                Quickshell.execDetached(["notify-send", "-a", "caelestia-shell", "-u", "low", "-h", `STRING:image-path:${path}`,
                    "Profile picture changed", `Profile picture changed to ${Paths.shortenHome(path)}`]);
            else
                Quickshell.execDetached(["notify-send", "-a", "caelestia-shell", "-u", "critical", "Unable to change profile picture",
                    `Failed to change profile picture to ${Paths.shortenHome(path)}`]);
        }
    }

    readonly property real nonAnimHeight: content.item?.nonAnimHeight ?? 0

    // Vrai pendant le déplacement du tiroir (y/height changent) ; la couche n'existe qu'alors, pas pendant les glissements d'onglet.
    property bool drawerMoving: false
    // Passe de rendu à blanc (Main.qml) : crée une fois la couche hors écran et son pipeline, au lieu de la première animation réelle.
    property bool warm: false

    // Width the host can give the drawer (0 = unconstrained); panes scale down to fit, see Content.
    property real maxWidth: 0
    // Height the host can give the drawer (0 = unconstrained).
    property real maxHeight: 0
    // Narrowest drawer width the content can shrink to; the host uses it to decide when to stop shrinking.
    readonly property real minWidth: content.item?.minWidth ?? 0
    // Drawer width at scale 1, independent of maxWidth.
    readonly property real naturalWidth: content.item?.naturalWidth ?? 0

    visible: height > 0
    implicitHeight: content.implicitHeight
    implicitWidth: content.implicitWidth

    onYChanged: if (visible && !Appearance.reducedEffects) {
        drawerMoving = true;
        settle.restart();
    }
    onHeightChanged: if (visible && !Appearance.reducedEffects) {
        drawerMoving = true;
        settle.restart();
    }

    // Un seul coup, armé uniquement par un changement de y/height : pas de boucle au repos.
    Timer {
        id: settle

        interval: 120
        onTriggered: root.drawerMoving = false
    }

    // Garde le contenu initialisé au chaud ; fermer le tiroir ne change que la visibilité.
    Loader {
        id: content

        anchors.horizontalCenter: parent.horizontalCenter
        anchors.bottom: parent.bottom

        visible: true
        active: true
        layer.enabled: !Appearance.reducedEffects && (root.drawerMoving || root.warm || Bridge.panelAnimating === true)

        sourceComponent: Content {
            visibilities: root.visibilities
            state: root.dashState
            facePicker: root.facePicker
            availableWidth: root.maxWidth
            availableHeight: root.maxHeight
        }
    }
}
