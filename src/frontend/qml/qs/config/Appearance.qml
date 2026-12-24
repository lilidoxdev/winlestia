pragma Singleton

import Quickshell

Singleton {
    // Sert uniquement à raccourcir l'accès aux valeurs
    // Et à garder l'accès via `Appearance.xxx` plutôt que `Config.appearance.xxx`
    readonly property var rounding: Config.appearance.rounding
    readonly property var spacing: Config.appearance.spacing
    readonly property var padding: Config.appearance.padding
    readonly property var font: Config.appearance.font
    readonly property var anim: Config.appearance.anim
    readonly property bool reducedEffects: Bridge.reducedEffects || Bridge.quiet
    // Animations coupées (réglage Windows ou curseur à zéro) : les boucles s'arrêtent, le verre reste.
    readonly property bool reducedMotion: (Bridge.settings.motionScale ?? 1) <= 0
    readonly property var transparency: Config.appearance.transparency
    // Échelle proportionnelle à l'écran (Bridge.uiScale, 1.0 sur l'écran de référence) et px() pour les tailles littérales ;
    // un trait de 1 px ou plus reste d'au moins 1 px.
    readonly property real ui: Bridge.uiScale ?? 1
    function px(value: real): int {
        return value <= 0 ? value : Math.max(1, Math.round(value * ui));
    }
}
