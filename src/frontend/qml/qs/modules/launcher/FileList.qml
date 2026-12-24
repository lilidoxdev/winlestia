pragma ComponentBehavior: Bound

import "items"
import "services"
import qs.components
import qs.components.controls
import qs.components.containers
import qs.services
import qs.config
import Quickshell
import QtQuick

StyledListView {
    id: root

    required property StyledTextField search
    required property PersistentProperties visibilities

    // Le premier mot est la commande « file » elle-même ; le reste est le nom cherché dans l'index Windows.
    readonly property string term: search.text.split(" ").slice(1).join(" ")

    model: Bridge.fileResults
    onModelChanged: currentIndex = 0
    onTermChanged: Bridge.fileQuery(term)
    Component.onCompleted: Bridge.fileQuery(term)
    Component.onDestruction: Bridge.fileQuery("")

    spacing: Appearance.spacing.small
    orientation: Qt.Vertical
    implicitHeight: (Config.launcher.sizes.itemHeight + spacing) * Math.min(Config.launcher.maxShown, count) - spacing

    preferredHighlightBegin: 0
    preferredHighlightEnd: height
    highlightRangeMode: ListView.ApplyRange

    highlightFollowsCurrentItem: false
    highlight: StyledRect {
        radius: Appearance.rounding.normal
        color: Qt.alpha(Colours.palette.m3primary, 0.17)
        border.width: 1
        border.color: Colours.palette.m3primary

        y: root.currentItem?.y ?? 0
        implicitWidth: root.width
        implicitHeight: root.currentItem?.implicitHeight ?? 0

        // Repère de sélection qui ne dépend pas de la couleur seule.
        StyledRect {
            anchors.left: parent.left
            anchors.leftMargin: Appearance.px(3)
            anchors.verticalCenter: parent.verticalCenter
            implicitWidth: Appearance.px(3)
            implicitHeight: parent.height * 0.45
            radius: width / 2
            color: Colours.palette.m3primary
        }
    }

    StyledScrollBar.vertical: StyledScrollBar {
        flickable: root
    }

    delegate: appItem

    Component {
        id: appItem

        AppItem {
            visibilities: root.visibilities
        }
    }
}
