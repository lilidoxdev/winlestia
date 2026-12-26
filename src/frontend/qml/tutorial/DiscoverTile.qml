import QtQuick
import qs.config
import qs.services
import "../qs/components/controls/keys.js" as KeyNav

// Grande tuile d'une fonction : le visuel joue une fois au survol ou au focus clavier.
Rectangle {
    id: tile

    required property var feature
    property real k: 1
    readonly property bool lit: hover.hovered || activeFocus
    signal opened

    function px(v: real): int {
        return Math.round(v * k);
    }

    radius: px(24)
    color: lit ? Colours.palette.m3surfaceContainerHighest : Colours.palette.m3surfaceContainer
    border.width: lit ? Math.max(2, px(3)) : 0
    border.color: Colours.palette.m3primary
    scale: lit ? 1.03 : 1
    z: lit ? 1 : 0
    activeFocusOnTab: true
    Accessible.role: Accessible.Button
    Accessible.name: feature.name + ". " + feature.words
    Accessible.onPressAction: tile.opened()
    Keys.onPressed: event => KeyNav.activate(event, () => tile.opened())
    onActiveFocusChanged: if (activeFocus)
        picture.play()

    Behavior on scale {
        enabled: !Appearance.reducedMotion
        NumberAnimation {
            duration: Appearance.anim.durations.small * 0.8
            easing.type: Easing.BezierSpline
            easing.bezierCurve: Appearance.anim.curves.expressiveEffects
        }
    }

    HoverHandler {
        id: hover

        cursorShape: Qt.PointingHandCursor
        onHoveredChanged: if (hovered)
            picture.play()
    }
    TapHandler {
        onTapped: tile.opened()
    }

    DiscoverVisual {
        id: picture

        objectName: "tileVisual-" + tile.feature.id
        anchors.left: parent.left
        anchors.right: parent.right
        anchors.top: parent.top
        anchors.bottom: labels.top
        anchors.margins: tile.px(8)
        radius: tile.px(18)
        kind: tile.feature.id
    }

    Column {
        id: labels

        anchors.left: parent.left
        anchors.right: parent.right
        anchors.bottom: parent.bottom
        anchors.leftMargin: tile.px(14)
        anchors.rightMargin: tile.px(14)
        anchors.bottomMargin: tile.px(10)

        DiscoverText {
            width: parent.width
            text: tile.feature.name
            wrapMode: Text.NoWrap
            elide: Text.ElideRight
            fontSizeMode: Text.HorizontalFit
            minimumPixelSize: 13
            size: Math.max(14, tile.px(18))
            weight: Font.Bold
        }
        DiscoverText {
            width: parent.width
            text: tile.feature.words
            wrapMode: Text.NoWrap
            elide: Text.ElideRight
            size: Math.max(13, tile.px(14))
            color: Colours.palette.m3onSurfaceVariant
        }
    }
}
