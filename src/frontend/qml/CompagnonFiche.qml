// La bulle d'un compagnon : ce qu'il fait, ce qui reste de son quota sur 5 h et sur la semaine, et quand il se recharge.
import QtQuick
import QtQuick.Layouts
import qs.components
import qs.config
import qs.services

ColumnLayout {
    id: fiche

    property var bot: ({})
    property string mood
    property string stateText
    property bool shown: false
    readonly property var locale: Qt.locale(Bridge.language || "en")
    readonly property bool known: !!bot.five || !!bot.week

    function hour(date) {
        return date.toLocaleTimeString(locale, Locale.ShortFormat);
    }
    function reset(gauge) {
        if (!gauge?.reset)
            return "";
        const date = new Date(gauge.reset * 1000);
        const day = date.toDateString() === new Date().toDateString() ? "" : date.toLocaleDateString(locale, "ddd") + " ";
        return qsTr("Recharge : %1").arg(day + hour(date));
    }
    // Relu à chaque ouverture de la bulle.
    readonly property string footer: {
        shown;
        if (bot.usage)
            return bot.five ? "" : qsTr("Modèles gratuits : pas de pourcentage communiqué");
        if (!bot.quotas)
            return qsTr("Quota non communiqué par l’application");
        if (!known)
            return qsTr("Quota pas encore connu");
        if (!bot.stamp)
            return "";
        const date = new Date(bot.stamp * 1000);
        return qsTr("Relevé à %1").arg((date.toDateString() === new Date().toDateString() ? "" :
            date.toLocaleDateString(locale, "ddd") + " ") + hour(date));
    }

    // 1234567 → « 1,2 M »
    function abrege(n) {
        return n >= 1e6 ? Number(n / 1e6).toLocaleString(locale, "f", 1) + " M" :
            n >= 1e4 ? Math.round(n / 1e3) + " k" : Number(n).toLocaleString(locale, "f", 0);
    }

    spacing: Appearance.spacing.small

    component Usage: RowLayout {
        id: usage
        property string label
        property var value: null

        visible: !!value
        spacing: Appearance.spacing.large
        Layout.fillWidth: true
        StyledText {
            Layout.fillWidth: true
            text: usage.label
            color: Colours.palette.m3onSurface
            font.pointSize: Appearance.font.size.small
        }
        StyledText {
            text: usage.value ? qsTr("%1 réponses · %2 jetons").arg(fiche.abrege(usage.value[0])).arg(fiche.abrege(usage.value[1])) : ""
            color: Colours.palette.m3primary
            font.pointSize: Appearance.font.size.small
            font.weight: Font.DemiBold
        }
    }

    component Gauge: ColumnLayout {
        id: gauge
        property string label
        property var value: null
        readonly property real rest: value?.left ?? 0
        readonly property color tone: rest <= 15 ? Colours.palette.m3error : Colours.palette.m3primary

        visible: !!value
        spacing: 4
        Layout.fillWidth: true
        RowLayout {
            Layout.fillWidth: true
            spacing: Appearance.spacing.large
            StyledText {
                Layout.fillWidth: true
                text: gauge.label
                color: Colours.palette.m3onSurface
                font.pointSize: Appearance.font.size.small
            }
            StyledText {
                text: Math.round(gauge.rest) + " %"
                color: gauge.tone
                font.pointSize: Appearance.font.size.small
                font.weight: Font.DemiBold
            }
        }
        Rectangle {
            Layout.fillWidth: true
            implicitHeight: 6
            radius: 3
            color: Qt.alpha(Colours.palette.m3onSurface, .14)
            Rectangle {
                width: Math.max(gauge.rest > 0 ? height : 0, parent.width * Math.min(100, gauge.rest) / 100)
                height: parent.height
                radius: 3
                color: gauge.tone
            }
        }
        StyledText {
            visible: text !== ""
            text: fiche.reset(gauge.value)
            color: Colours.palette.m3outlineText
            font.pointSize: Appearance.font.size.small
        }
    }

    RowLayout {
        Layout.fillWidth: true
        Layout.minimumWidth: Appearance.px(196)
        spacing: Appearance.spacing.large
        Image {
            visible: status === Image.Ready
            source: fiche.bot.key ? Qt.resolvedUrl("../assets/marques/" + fiche.bot.key + ".svg") : ""
            sourceSize: Qt.size(Appearance.px(36), Appearance.px(36))
            Layout.preferredWidth: Appearance.px(18)
            Layout.preferredHeight: Appearance.px(18)
        }
        StyledText {
            Layout.fillWidth: true
            text: fiche.bot.name ?? ""
            color: Colours.palette.m3onSurface
            font.pointSize: Appearance.font.size.normal
            font.weight: Font.DemiBold
        }
        StyledText {
            text: fiche.bot.robot ?? ""
            color: Colours.palette.m3outlineText
            font.pointSize: Appearance.font.size.small
        }
    }
    RowLayout {
        spacing: Appearance.spacing.small
        Rectangle {
            implicitWidth: 7
            implicitHeight: 7
            radius: 3.5
            color: fiche.bot.empty ? Colours.palette.m3error :
                fiche.mood === "sleep" ? Colours.palette.m3outline : Colours.palette.m3primary
        }
        StyledText {
            text: fiche.stateText + (fiche.bot.out ? " · " + qsTr("sur le bureau") : "")
            color: Colours.palette.m3onSurfaceVariant
            font.pointSize: Appearance.font.size.small
        }
    }
    Gauge {
        Layout.topMargin: 4
        label: fiche.bot.usage ? qsTr("Limite gratuite atteinte") : qsTr("Reste sur 5 h")
        value: fiche.bot.five
    }
    Gauge {
        Layout.topMargin: 2
        label: qsTr("Reste cette semaine")
        value: fiche.bot.week
    }
    Usage {
        Layout.topMargin: 4
        label: qsTr("Aujourd’hui")
        value: fiche.bot.usage?.today
    }
    Usage {
        label: qsTr("Sur 7 jours")
        value: fiche.bot.usage?.week
    }
    StyledText {
        visible: text !== ""
        text: fiche.footer
        color: Colours.palette.m3outlineText
        font.pointSize: Appearance.font.size.small
    }
}
