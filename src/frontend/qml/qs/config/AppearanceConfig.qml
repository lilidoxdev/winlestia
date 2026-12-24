import Quickshell.Io

JsonObject {
    property Rounding rounding: Rounding {}
    property Spacing spacing: Spacing {}
    property Padding padding: Padding {}
    property FontStuff font: FontStuff {}
    property Anim anim: Anim {}
    property Transparency transparency: Transparency {}

    component Rounding: JsonObject {
        // Proportionnel à l'écran (Bridge.uiScale, 1.0 sur l'écran de référence).
        property real scale: Bridge.uiScale ?? 1
        property int tiny: Math.round(4 * scale)
        property int smaller: Math.round(8 * scale)
        property int small: Math.round(12 * scale)
        property int normal: Math.round(17 * scale)
        property int large: Math.round(25 * scale)
        property int full: Math.round(1000 * scale)
    }

    component Spacing: JsonObject {
        // Proportionnel à l'écran (Bridge.uiScale, 1.0 sur l'écran de référence).
        property real scale: Bridge.uiScale ?? 1
        property int small: Math.round(7 * scale)
        property int smaller: Math.round(10 * scale)
        property int normal: Math.round(12 * scale)
        property int larger: Math.round(15 * scale)
        property int large: Math.round(20 * scale)
    }

    component Padding: JsonObject {
        // Proportionnel à l'écran (Bridge.uiScale, 1.0 sur l'écran de référence).
        property real scale: Bridge.uiScale ?? 1
        property int small: Math.round(5 * scale)
        property int smaller: Math.round(7 * scale)
        property int normal: Math.round(10 * scale)
        property int larger: Math.round(12 * scale)
        property int large: Math.round(15 * scale)
    }

    component FontFamily: JsonObject {
        property string sans: "Rubik"
        // Première chasse fixe installée ; évaluée une fois au chargement.
        property string mono: ["CaskaydiaCove NF", "Cascadia Mono"].find(f => Qt.fontFamilies().indexOf(f) >= 0) ?? "Consolas"
        property string material: "Material Symbols Rounded"
        property string clock: "Rubik"
    }

    component FontSize: JsonObject {
        // Proportionnel à l'écran (Bridge.uiScale, 1.0 sur l'écran de référence) ; plancher propre à chaque taille pour garder la
        // hiérarchie.
        property real scale: Bridge.uiScale ?? 1
        property int small: Math.max(9, Math.round(11 * scale))
        property int smaller: Math.max(10, Math.round(12 * scale))
        property int normal: Math.max(11, Math.round(13 * scale))
        property int larger: Math.max(13, Math.round(15 * scale))
        property int large: Math.max(15, Math.round(18 * scale))
        property int title: Math.max(18, Math.round(22 * scale))
        property int extraLarge: Math.max(22, Math.round(28 * scale))
    }

    component FontStuff: JsonObject {
        property FontFamily family: FontFamily {}
        property FontSize size: FontSize {}
    }

    component AnimCurves: JsonObject {
        property list<real> emphasized: [0.05, 0, 2 / 15, 0.06, 1 / 6, 0.4, 5 / 24, 0.82, 0.25, 1, 1, 1]
        property list<real> emphasizedAccel: [0.3, 0, 0.8, 0.15, 1, 1]
        property list<real> emphasizedDecel: [0.05, 0.7, 0.1, 1, 1, 1]
        property list<real> standard: [0.2, 0, 0, 1, 1, 1]
        property list<real> standardAccel: [0.3, 0, 1, 1, 1, 1]
        property list<real> standardDecel: [0, 0, 0, 1, 1, 1]
        property list<real> expressiveFastSpatial: [0.42, 1.67, 0.21, 0.9, 1, 1]
        property list<real> expressiveDefaultSpatial: [0.38, 1.21, 0.22, 1, 1, 1]
        property list<real> expressiveSlowSpatial: [0.39, 1.29, 0.35, 0.98, 1, 1]
        property list<real> expressiveEffects: [0.34, 0.8, 0.34, 1, 1, 1]
        property list<real> expressiveFastEffects: [0.31, 0.94, 0.34, 1, 1, 1]
        property list<real> expressiveSlowEffects: [0.34, 0.88, 0.34, 1, 1, 1]
    }

    component AnimDurations: JsonObject {
        // « Effets allégés » : transitions quasi instantanées (l'échelle s'applique aussi à toutes les durées ci-dessous).
        property real scale: (Bridge.settings.motionScale ?? 1) <= 0 ? 0.01 : Bridge.reducedEffects || Bridge.quiet ? 0.1 : 1
        property int small: 200 * scale
        property int normal: 400 * scale
        property int large: 600 * scale
        property int extraLarge: 1000 * scale
        property int expressiveFastSpatial: 350 * scale
        property int expressiveDefaultSpatial: 500 * scale
        property int expressiveSlowSpatial: 650 * scale
        property int expressiveEffects: 200 * scale
        property int expressiveFastEffects: 150 * scale
        property int expressiveSlowEffects: 300 * scale
    }

    component Anim: JsonObject {
        property AnimCurves curves: AnimCurves {}
        property AnimDurations durations: AnimDurations {}
    }

    component Transparency: JsonObject {
        property bool enabled: false
        property real base: 0.85
        property real layers: 0.4
    }
}
