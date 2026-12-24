pragma ComponentBehavior: Bound

import qs.components
import qs.components.effects
import qs.components.controls
import qs.services
import qs.config
import QtQuick
import QtQuick.Controls
import QtQuick.Layouts

CustomMouseArea {
    id: root

    required property var state
    // Mode « choix d'un jour » (panneau de l'horloge du dock) : aujourd'hui entouré, jour choisi plein, navigation au clavier.
    property bool picking: false
    property date selected
    signal picked(date day)

    function isDay(model, day): bool {
        return model.day === day.getDate() && model.month === day.getMonth() && model.year === day.getFullYear();
    }

    function pickOffset(days: int): void {
        const day = new Date(selected.getFullYear(), selected.getMonth(), selected.getDate() + days);
        picked(day);
    }

    readonly property int currMonth: state.currentDate.getMonth()
    readonly property int currYear: state.currentDate.getFullYear()

    anchors.left: parent.left
    anchors.right: parent.right
    implicitHeight: inner.implicitHeight + inner.anchors.margins * 2

    acceptedButtons: Qt.MiddleButton
    onClicked: root.state.currentDate = new Date()

    activeFocusOnTab: picking
    Accessible.role: picking ? Accessible.Table : Accessible.NoRole
    Accessible.name: picking ? Time.formatDate(selected, "dddd d MMMM yyyy") : ""
    Keys.enabled: picking
    Keys.onPressed: event => {
        const offsets = {
            [Qt.Key_Left]: -1,
            [Qt.Key_Right]: 1,
            [Qt.Key_Up]: -7,
            [Qt.Key_Down]: 7
        };
        if (event.key in offsets)
            pickOffset(offsets[event.key]);
        else if (event.key === Qt.Key_PageUp || event.key === Qt.Key_PageDown)
            state.currentDate = new Date(currYear, currMonth + (event.key === Qt.Key_PageUp ? -1 : 1), 1);
        else
            return;
        event.accepted = true;
    }

    FocusRing {
        target: root.picking ? root : null
        radius: Appearance.rounding.normal
    }

    function onWheel(event: WheelEvent): void {
        if (event.angleDelta.y > 0)
            root.state.currentDate = new Date(root.currYear, root.currMonth - 1, 1);
        else if (event.angleDelta.y < 0)
            root.state.currentDate = new Date(root.currYear, root.currMonth + 1, 1);
    }

    ColumnLayout {
        id: inner

        anchors.fill: parent
        anchors.margins: Appearance.padding.large
        spacing: Appearance.spacing.small

        RowLayout {
            id: monthNavigationRow

            Layout.fillWidth: true
            spacing: Appearance.spacing.small

            Item {
                id: prevMonth
                implicitWidth: implicitHeight
                implicitHeight: prevMonthText.implicitHeight + Appearance.padding.small * 2
                activeFocusOnTab: root.picking
                Accessible.role: Accessible.Button
                Accessible.name: qsTr("Mois précédent")
                Accessible.onPressAction: prevMonthStateLayer.onClicked()
                Keys.onReturnPressed: prevMonthStateLayer.onClicked()
                Keys.onEnterPressed: prevMonthStateLayer.onClicked()
                Keys.onSpacePressed: prevMonthStateLayer.onClicked()

                FocusRing {
                    target: prevMonth
                    radius: height / 2
                }

                StateLayer {
                    id: prevMonthStateLayer

                    radius: Appearance.rounding.full

                    function onClicked(): void {
                        root.state.currentDate = new Date(root.currYear, root.currMonth - 1, 1);
                    }
                }

                MaterialIcon {
                    id: prevMonthText

                    anchors.centerIn: parent
                    text: "chevron_left"
                    color: Colours.palette.m3onSurfaceVariant
                    font.pointSize: Appearance.font.size.normal
                    font.weight: 700
                }
            }

            Item {
                Layout.fillWidth: true

                implicitWidth: monthYearDisplay.implicitWidth + Appearance.padding.small * 2
                implicitHeight: monthYearDisplay.implicitHeight + Appearance.padding.small * 2

                StateLayer {
                    anchors.fill: monthYearDisplay
                    anchors.margins: -Appearance.padding.small
                    anchors.leftMargin: -Appearance.padding.normal
                    anchors.rightMargin: -Appearance.padding.normal

                    radius: Appearance.rounding.full
                    disabled: {
                        const now = new Date();
                        return root.currMonth === now.getMonth() && root.currYear === now.getFullYear();
                    }

                    function onClicked(): void {
                        root.state.currentDate = new Date();
                    }
                }

                StyledText {
                    id: monthYearDisplay

                    anchors.centerIn: parent
                    text: grid.title
                    color: Colours.palette.m3onSurface
                    font.pointSize: Appearance.font.size.normal
                    font.weight: 600
                    font.capitalization: Font.Capitalize
                }
            }

            Item {
                id: nextMonth
                implicitWidth: implicitHeight
                implicitHeight: nextMonthText.implicitHeight + Appearance.padding.small * 2
                activeFocusOnTab: root.picking
                Accessible.role: Accessible.Button
                Accessible.name: qsTr("Mois suivant")
                Accessible.onPressAction: nextMonthStateLayer.onClicked()
                Keys.onReturnPressed: nextMonthStateLayer.onClicked()
                Keys.onEnterPressed: nextMonthStateLayer.onClicked()
                Keys.onSpacePressed: nextMonthStateLayer.onClicked()

                FocusRing {
                    target: nextMonth
                    radius: height / 2
                }

                StateLayer {
                    id: nextMonthStateLayer

                    radius: Appearance.rounding.full

                    function onClicked(): void {
                        root.state.currentDate = new Date(root.currYear, root.currMonth + 1, 1);
                    }
                }

                MaterialIcon {
                    id: nextMonthText

                    anchors.centerIn: parent
                    text: "chevron_right"
                    color: Colours.palette.m3onSurfaceVariant
                    font.pointSize: Appearance.font.size.normal
                    font.weight: 700
                }
            }
        }

        DayOfWeekRow {
            id: daysRow

            Layout.fillWidth: true
            locale: grid.locale

            delegate: StyledText {
                required property var model

                horizontalAlignment: Text.AlignHCenter
                text: model.shortName
                font.weight: 600
                font.pointSize: Appearance.font.size.small
                color: (model.day === 0 || model.day === 6) ? Colours.palette.m3primary : Colours.palette.m3onSurfaceVariant
            }
        }

        Item {
            Layout.fillWidth: true
            implicitHeight: grid.implicitHeight

            MonthGrid {
                id: grid

                month: root.currMonth
                year: root.currYear

                anchors.fill: parent

                spacing: Appearance.px(3)
                locale: Qt.locale(Bridge.language || "en")

                delegate: Item {
                    id: dayItem

                    required property var model

                    implicitWidth: implicitHeight
                    implicitHeight: text.implicitHeight + Appearance.padding.small * 2

                    // En mode choix : aujourd'hui est entouré (le jour choisi, lui, est plein).
                    Rectangle {
                        anchors.centerIn: parent
                        width: Math.min(parent.width, parent.height)
                        height: width
                        radius: width / 2
                        color: "transparent"
                        border.width: Math.max(1, Appearance.px(2))
                        border.color: Colours.palette.m3primary
                        visible: root.picking && root.isDay(dayItem.model, Time.date) && !root.isDay(dayItem.model, root.selected)
                    }

                    TapHandler {
                        enabled: root.picking
                        onTapped: root.picked(new Date(dayItem.model.year, dayItem.model.month, dayItem.model.day))
                    }

                    HoverHandler {
                        enabled: root.picking
                        cursorShape: Qt.PointingHandCursor
                    }

                    StyledText {
                        id: text

                        anchors.centerIn: parent

                        horizontalAlignment: Text.AlignHCenter
                        text: grid.locale.toString(dayItem.model.day)
                        color: {
                            const dayOfWeek = new Date(dayItem.model.year, dayItem.model.month, dayItem.model.day).getDay();
                            if (dayItem.model.month !== grid.month || dayOfWeek === 0 || dayOfWeek === 6)
                                return Colours.palette.m3onSurfaceVariant;

                            return Colours.palette.m3onSurface;
                        }
                        opacity: dayItem.model.today || dayItem.model.month === grid.month ? 1 : 0.68
                        font.pointSize: Appearance.font.size.normal
                        font.weight: 500
                    }
                }
            }

            StyledRect {
                id: todayIndicator

                // Pastille pleine : aujourd'hui, ou le jour choisi en mode choix.
                readonly property Item todayItem: grid.contentItem.children.find(c => root.picking
                    ? c.model && root.isDay(c.model, root.selected)
                    : c.model.today) ?? null
                property Item today

                onTodayItemChanged: {
                    if (todayItem)
                        today = todayItem;
                }

                x: today ? today.x + (today.width - implicitWidth) / 2 : 0
                y: today?.y ?? 0

                implicitWidth: today?.implicitWidth ?? 0
                implicitHeight: today?.implicitHeight ?? 0

                clip: true
                radius: Appearance.rounding.full
                color: Colours.palette.m3primary

                opacity: todayItem ? 1 : 0
                scale: todayItem ? 1 : 0.7

                Colouriser {
                    x: -todayIndicator.x
                    y: -todayIndicator.y

                    implicitWidth: grid.width
                    implicitHeight: grid.height

                    source: grid
                    sourceColor: Colours.palette.m3onSurface
                    colorizationColor: Colours.palette.m3onPrimary
                }

                Behavior on opacity {
                    Anim {}
                }

                Behavior on scale {
                    Anim {}
                }

                Behavior on x {
                    Anim {
                        duration: Appearance.anim.durations.expressiveDefaultSpatial
                        easing.bezierCurve: Appearance.anim.curves.expressiveDefaultSpatial
                    }
                }

                Behavior on y {
                    Anim {
                        duration: Appearance.anim.durations.expressiveDefaultSpatial
                        easing.bezierCurve: Appearance.anim.curves.expressiveDefaultSpatial
                    }
                }
            }
        }
    }
}
