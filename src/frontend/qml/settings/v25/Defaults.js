.pragma library
.import "../../DockItems.js" as DockItems

// Valeurs par défaut réelles du backend (src/backend/Core/Preferences.cs). Chaque page liste les actions qui la remettent à zéro.
// Jamais : mots de passe, clés, comptes, appareils appairés, favoris, Winjets posés, exclusions de rangement.
var VALUES = {
    accentBorders: true, activeBorderOnly: false, screenFrame: true, frameThickness: 16, motion: 1, uiScalePercent: 100,
    glassOpacity: 0.95, customGlassOpacity: 0.12, glassStyle: "profond",
    dockVisible: true, dockAutoHide: true, dockFloating: false, dockScale: 100, peripheralBattery: true, replaceTaskbar: true,
    bookmarksRailVisible: true, socialRailVisible: true, topActivationMargin: 2, hoverTabs: true, autoCloseOnLeave: true,
    bookmarksIconSize: 48, socialBackground: true,
    desktopLogo: false, desktopIndicator: true,
    autoTile: false, quietFullscreen: true, iconSize: 56,
    winKeyTarget: "palette", altTab: true,
    osd: true, pill: true, lyrics: true, "music.enabled": true, "music.service": "shazam", dictationEnabled: false, dictationKey: 165,
    "link.enabled": false,
    // null : laissé au choix automatique du backend (selon la mémoire de la machine).
    reducedEffects: null
};

var PAGES = {
    apparence: ["uiScalePercent", "glassStyle", "glassOpacity", "customGlassOpacity", "motion", "screenFrame", "frameThickness",
        "reducedEffects"],
    // dockVisible avant replaceTaskbar : le premier agit aussi sur la barre de Windows.
    dock: ["dockVisible", "replaceTaskbar", "dockAutoHide", "dockFloating", "dockScale", "peripheralBattery"],
    panneaux: ["bookmarksRailVisible", "socialRailVisible", "topActivationMargin", "hoverTabs", "autoCloseOnLeave", "bookmarksIconSize",
        "socialBackground"],
    bureau: ["desktopLogo", "desktopIndicator"],
    fenetres: ["autoTile", "accentBorders", "activeBorderOnly", "quietFullscreen", "iconSize"],
    raccourcis: ["winKeyTarget", "altTab"],
    son: ["osd", "pill", "lyrics", "music.enabled", "music.service", "dictationEnabled", "dictationKey"]
};

// Page « IA » : ses réglages vivent dans compagnons.json (objet `Compagnons`), pas dans les préférences du backend.
// Les applications choisies restent.
var COMPAGNONS = {setPixels: true, setRobots: true, setPosition: -1};

function preference(key) {
    var v = VALUES[key];
    var args = v === null ? {key: key} : typeof v === "boolean" ? {key: key, enabled: v} : {key: key, value: v};
    return {action: "preference", args: args};
}

// Actions de remise par défaut d'une page ; `shortcuts` : liste publiée par le backend.
function actions(page, shortcuts) {
    var out = [];
    if (page === "apparence")
        out.push({action: "theme", args: {mode: "dark", dark: true}});
    (PAGES[page] || []).forEach(function (key) {
        out.push(preference(key));
    });
    if (page === "dock") {
        var d = DockItems.defaults();
        out.push({action: "dockLayout", args: {bar: d.bar, drawer: d.drawer}});
    }
    if (page === "panneaux")
        out.push({action: "bookmarksBrowser", args: {id: ""}});
    if (page === "raccourcis") {
        for (var i = 0; i < (shortcuts ? shortcuts.length : 0); i++) {
            var s = shortcuts[i];
            if (s.configurable && s.combo !== s.defaultCombo)
                out.push({action: "shortcut-reset", args: {id: s.id}});
        }
    }
    if (page === "notifications")
        out.push({action: "socialGlobalMute", args: {muted: false}}, {action: "socialSound", args: {enabled: true}},
            {action: "socialVolume", args: {value: 60}});
    if (page === "telephone")
        out.unshift({action: "linkSetEnabled", args: {enabled: false}});
    if (page === "verrouillage")
        out.push({action: "lockSettings", args: {enabled: false}}, {action: "lockSettings", args: {idleSeconds: 0}});
    return out;
}
