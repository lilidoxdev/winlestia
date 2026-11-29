import Quickshell.Io

JsonObject {
    property bool enabled: true
    property bool showOnHover: true
    property int mediaUpdateInterval: 500
    property int dragThreshold: 50
    property Sizes sizes: Sizes {}

    component Sizes: JsonObject {
        readonly property real scale: Bridge.uiScale ?? 1
        readonly property int tabIndicatorHeight: Math.max(1, Math.round(3 * scale))
        readonly property int tabIndicatorSpacing: Math.max(1, Math.round(5 * scale))
        readonly property int infoWidth: Math.round(200 * scale)
        readonly property int infoIconSize: Math.round(25 * scale)
        readonly property int dateTimeWidth: Math.round(110 * scale)
        readonly property int mediaWidth: Math.round(200 * scale)
        readonly property int mediaProgressSweep: 180
        readonly property int mediaProgressThickness: Math.max(1, Math.round(8 * scale))
        readonly property int resourceProgessThickness: Math.max(1, Math.round(10 * scale))
        readonly property int weatherWidth: Math.round(250 * scale)
        readonly property int mediaCoverArtSize: Math.round(150 * scale)
        readonly property int mediaVisualiserSize: Math.round(80 * scale)
        readonly property int resourceSize: Math.round(200 * scale)
    }
}
