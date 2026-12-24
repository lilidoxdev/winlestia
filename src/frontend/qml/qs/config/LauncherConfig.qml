import Quickshell.Io

JsonObject {
    property bool enabled: true
    property bool showOnHover: false
    property int maxShown: 7
    property int maxWallpapers: 9 // Warning: even numbers look bad
    property string specialPrefix: "@"
    property string actionPrefix: ">"
    property int dragThreshold: 50
    property bool vimKeybinds: false
    property list<string> hiddenApps: []
    property UseFuzzy useFuzzy: UseFuzzy {}
    property Sizes sizes: Sizes {}

    component UseFuzzy: JsonObject {
        property bool apps: false
        property bool actions: false
        property bool schemes: false
        property bool variants: false
        property bool wallpapers: false
    }

    component Sizes: JsonObject {
        readonly property real scale: Bridge.uiScale ?? 1
        property int itemWidth: Math.round(600 * scale)
        property int itemHeight: Math.round(57 * scale)
        property int wallpaperWidth: Math.round(280 * scale)
        property int wallpaperHeight: Math.round(200 * scale)
    }
}
