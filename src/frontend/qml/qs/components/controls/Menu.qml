pragma ComponentBehavior: Bound

import ".."
import "../effects"
import "../../.."
import qs.services
import qs.config
import QtQuick
import QtQuick.Layouts

Elevation {
    id: root

    property list<MenuItem> items
    property MenuItem active: items[0] ?? null
    property bool expanded

    signal itemSelected(item: MenuItem)

    radius: Appearance.rounding.large
    level: 2
    readonly property int pad: Appearance.px(8)
    // Hauteur dépliée, connue avant la fin de l'animation (placement dans le parent).
    readonly property int fullHeight: column.implicitHeight + 2 * pad

    implicitWidth: Math.max(200, column.implicitWidth + 2 * pad)
    implicitHeight: root.expanded ? column.implicitHeight + 2 * pad : 0
    opacity: root.expanded ? 1 : 0

    // Même matière que les menus du dock (repli opaque fourni par GlassSurface).
    GlassSurface {
        anchors.fill: parent
        radius: root.radius
        level: "menu"
    }

    StyledClippingRect {
        anchors.fill: parent
        radius: parent.radius
        color: "transparent"

        ColumnLayout {
            id: column

            anchors.left: parent.left
            anchors.right: parent.right
            anchors.top: parent.top
            anchors.margins: root.pad
            spacing: Appearance.px(2)

            Repeater {
                model: root.items

                StyledRect {
                    id: item

                    required property int index
                    required property MenuItem modelData
                    readonly property bool active: modelData === root.active

                    Layout.fillWidth: true
                    implicitWidth: menuOptionRow.implicitWidth + Appearance.padding.normal * 2
                    implicitHeight: Appearance.px(34)
                    Layout.topMargin: modelData.separatorAbove ? Appearance.px(7) : 0

                    Rectangle {
                        visible: item.modelData.separatorAbove
                        x: Appearance.padding.smaller
                        y: -Appearance.px(5)
                        width: parent.width - 2 * x
                        height: 1
                        color: Qt.alpha(Colours.palette.m3onSurface, .12)
                    }

                    radius: root.radius - root.pad
                    color: Qt.alpha(Colours.palette.m3secondaryContainer, active ? 1 : 0)

                    StateLayer {
                        color: item.active ? Colours.palette.m3onSecondaryContainer : Colours.palette.m3onSurface
                        disabled: !root.expanded

                        function onClicked(): void {
                            root.itemSelected(item.modelData);
                            root.active = item.modelData;
                            root.expanded = false;
                        }
                    }

                    RowLayout {
                        id: menuOptionRow

                        anchors.fill: parent
                        anchors.leftMargin: Appearance.padding.normal
                        anchors.rightMargin: Appearance.padding.normal
                        spacing: Appearance.spacing.normal

                        MaterialIcon {
                            Layout.alignment: Qt.AlignVCenter
                            text: item.modelData.icon
                            font.pointSize: Appearance.font.size.large
                            color: item.active ? Colours.palette.m3onSecondaryContainer : Colours.palette.m3onSurfaceVariant
                        }

                        StyledText {
                            Layout.alignment: Qt.AlignVCenter
                            Layout.fillWidth: true
                            text: item.modelData.text
                            font.pointSize: Appearance.font.size.small
                            color: item.active ? Colours.palette.m3onSecondaryContainer : Colours.palette.m3onSurface
                        }

                        Loader {
                            Layout.alignment: Qt.AlignVCenter
                            active: item.modelData.trailingIcon.length > 0
                            visible: active

                            sourceComponent: MaterialIcon {
                                text: item.modelData.trailingIcon
                                color: item.active ? Colours.palette.m3onSecondaryContainer : Colours.palette.m3onSurface
                            }
                        }
                    }
                }
            }
        }
    }

    Behavior on opacity {
        Anim {
            duration: Appearance.anim.durations.expressiveDefaultSpatial
        }
    }

    Behavior on implicitHeight {
        Anim {
            duration: Appearance.anim.durations.expressiveDefaultSpatial
            easing.bezierCurve: Appearance.anim.curves.expressiveDefaultSpatial
        }
    }
}
