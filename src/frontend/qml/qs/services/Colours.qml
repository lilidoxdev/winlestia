pragma Singleton
import QtQuick
import qs.config
import "PaletteBlend.js" as Blend

QtObject {
    id: root
    // Jeton unique du verre : "clair", "givre", "profond" ou "actuel" (rendu précédent). Modifiable à l'exécution.
    property string glassStyle: Bridge.glassStyle ?? "actuel"
    onGlassStyleChanged: if (Bridge.setGlassStyle)
        Bridge.setGlassStyle(glassStyle)
    // Sans aucune texture (fond uni, image absente ou illisible, calcul en cours), tout reste en rendu « actuel ».
    readonly property bool glassActive: Bridge.glassEnabled && !Bridge.reducedEffects && glassStyle !== "actuel"
        && Object.keys(Bridge.glassBackdrops ?? ({})).length > 0
    function glassOn(screenName) {
        return glassActive && !!(Bridge.glassBackdrops ?? ({}))[screenName];
    }
    readonly property real surfaceOpacity: Bridge.glassEnabled && !Bridge.reducedEffects ? Bridge.glassTintOpacity : 1
    // Une base opaque, un alpha : le cadre, le tableau de bord et le dock lisent tous surfaceColor.
    readonly property color surfaceBase: pick("m3surface", Bridge.dark ? "#101518" : "#fff8f6")
    readonly property color surfaceColor: Qt.alpha(surfaceBase, surfaceOpacity)
    // Plancher de lisibilité du panneau du haut : la teinte du verre peut être très faible (ou le flou natif absent) et laisser les onglets
    // se fondre dans la fenêtre dessous. Le fond du panneau ajoute juste l'alpha manquant pour que le cumul avec surfaceColor atteigne
    // ce plancher ; opacité 1 : rien à ajouter.
    readonly property real panelFloor: 0.9
    function panelBacking(screenName) {
        return Qt.alpha(surfaceBase, glassOn(screenName) || surfaceOpacity >= panelFloor ? 0
            : (panelFloor - surfaceOpacity) / (1 - surfaceOpacity));
    }
    readonly property bool light: !Bridge.dark
    // Changement de palette (nouveau fond d’écran) : fondu de l’ancienne vers la nouvelle, un seul réel animé.
    // Au repos progress vaut 1, les rôles sont constants : aucune animation, aucun timer.
    readonly property int transitionDuration: Appearance.reducedEffects ? 0 : Appearance.anim.durations.large
    property real progress: 1
    property var fromPalette: ({})
    property var toPalette: ({})
    property Connections source: Connections {
        target: Bridge
        function onAdaptivePaletteChanged() {
            root.retarget(Bridge.adaptivePalette);
        }
    }
    property NumberAnimation fade: NumberAnimation {
        target: root
        property: "progress"
        from: 0
        to: 1
        duration: root.transitionDuration
        easing.type: Easing.BezierSpline
        easing.bezierCurve: Appearance.anim.curves.standard
    }
    Component.onCompleted: {
        fromPalette = toPalette = Bridge.adaptivePalette || ({});
    }
    // Le point de départ est la palette actuellement affichée, même en pleine transition.
    function retarget(next) {
        next = next || ({});
        if (Blend.same(next, toPalette))
            return;
        fade.stop();
        var shown = progress >= 1 ? toPalette : Blend.snapshot(fromPalette, toPalette, progress);
        // Premier vrai jeu de couleurs (le départ ne serait que les valeurs de secours) : application immédiate.
        if (transitionDuration <= 0 || Object.keys(toPalette).length === 0) {
            fromPalette = toPalette = next;
            progress = 1;
            return;
        }
        fromPalette = shown;
        toPalette = next;
        progress = 0;
        fade.start();
    }
    function pick(role, fallback) {
        var to = toPalette[role] ?? fallback;
        return progress >= 1 ? to : Blend.mix(fromPalette[role] ?? fallback, to, progress);
    }
    function quietOf(p) {
        return p.m3outlineText ?? Blend.quiet(p) ?? (Bridge.dark ? "#abb7c0" : "#705e58");
    }
    property QtObject palette: QtObject {
        property color m3background: glassLayer(pick("m3background", Bridge.dark ? "#101518" : "#fff8f6"), 1)
        property color m3surface: glassLayer(pick("m3surface", Bridge.dark ? "#101518" : "#fff8f6"), 1)
        property color m3onSurface: pick("m3onSurface", Bridge.dark ? "#e5ebef" : "#261916")
        property color m3surfaceContainer: glassLayer(pick("m3surfaceContainer", Bridge.dark ? "#182025" : "#fae8e3"), 0.65)
        property color m3surfaceContainerLow: glassLayer(pick("m3surfaceContainerLow", Bridge.dark ? "#151c21" : "#fff0eb"), 0.5)
        property color m3surfaceContainerHigh: glassLayer(pick("m3surfaceContainerHigh", Bridge.dark ? "#242d33" : "#f5e0d9"), 0.8)
        property color m3surfaceContainerHighest: glassLayer(pick("m3surfaceContainerHighest", Bridge.dark ? "#303b42" : "#eed9d2"), 1)
        property color m3primary: root.glassInk(pick("m3primary", Bridge.dark ? "#afd4f0" : "#895143"),
            root.glassStyle === "profond" && !root.light ? .65 : undefined)
        property color m3secondary: pick("m3secondary", Bridge.dark ? "#c3c8d0" : "#775b52")
        property color m3tertiary: pick("m3tertiary", Bridge.dark ? "#c7cea0" : "#68613c")
        property color m3primaryContainer: glassLayer(pick("m3primaryContainer", Bridge.dark ? "#304b60" : "#ffdace"), 0.85)
        property color m3secondaryContainer: glassLayer(pick("m3secondaryContainer", Bridge.dark ? "#404851" : "#f5dcd3"), 0.85)
        property color m3onPrimary: pick("m3onPrimary", Bridge.dark ? "#12354a" : "#ffffff")
        property color m3onSecondary: pick("m3onSecondary", Bridge.dark ? "#253039" : "#ffffff")
        property color m3onPrimaryContainer: pick("m3onPrimaryContainer", Bridge.dark ? "#d1e7fa" : "#351006")
        property color m3onSecondaryContainer: pick("m3onSecondaryContainer", Bridge.dark ? "#e3e6ed" : "#2b1811")
        property color m3onSurfaceVariant: root.glassInk(pick("m3onSurfaceVariant", Bridge.dark ? "#bdc7cf" : "#54433e"), .7)
        property color m3outline: root.glassInk(pick("m3outline", Bridge.dark ? "#8897a2" : "#85726a"), .55)
        // Texte discret, dérivé par le générateur (jamais éditable) ; « outline » reste réservé aux traits.
        property color m3outlineText: root.glassInk(root.progress >= 1 ? root.quietOf(root.toPalette)
            : Blend.mix(root.quietOf(root.fromPalette), root.quietOf(root.toPalette), root.progress), .65)
        property color m3outlineVariant: pick("m3outlineVariant", Bridge.dark ? "#3c4a54" : "#d6c3bc")
        property color m3error: root.glassInk(pick("m3error", Bridge.dark ? "#ffb4ab" : "#b3261e"), .3)
        property color m3onError: pick("m3onError", Bridge.dark ? "#690005" : "#ffffff")
        property color m3shadow: pick("m3shadow", Bridge.dark ? "#000000" : "#000000")
        property color m3scrim: pick("m3scrim", Bridge.dark ? "#000000" : "#000000")
        property color m3inverseSurface: pick("m3inverseSurface", Bridge.dark ? "#e0e3e6" : "#352f2c")
        property color m3inverseOnSurface: pick("m3inverseOnSurface", Bridge.dark ? "#2e3134" : "#fff0eb")
        property color m3inversePrimary: pick("m3inversePrimary", Bridge.dark ? "#40657f" : "#ffb5a0")
        property color m3onTertiary: pick("m3onTertiary", Bridge.dark ? "#263640" : "#f5ded5")
    }
    readonly property var tPalette: palette
    function luminance(c) {
        function lin(v) {
            return v <= .04045 ? v / 12.92 : Math.pow((v + .055) / 1.055, 2.4);
        }
        return .2126 * lin(c.r) + .7152 * lin(c.g) + .0722 * lin(c.b);
    }
    function blend(a, b, t) {
        return Qt.rgba(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, 1);
    }
    // Recette du verre par style et niveau : sortie = (1−a)·C + a·T, C = g·(Y + s·(B−Y)) + l (voir glass.frag).
    // Bornes de luminance par zone : 4,5:1 sous le texte, 3:1 sous les seules icônes, presque libre sur l'anneau nu.
    function glassBound(ink, ratio) {
        var l = luminance(ink);
        return light ? Math.max(0, Math.min(.93, ratio * (l + .05) - .05)) : Math.max(.012, (l + .05) / ratio - .05);
    }
    // `clear` : curseur de transparence (0 normal, 1 au plus transparent, -1 au plus opaque). Les bornes de contraste
    // restent au-dessus de 4,5:1 sur tout le parcours.
    function glassRecipe(level, clear) {
        var more = Math.max(0, clear || 0), less = Math.max(0, -(clear || 0));
        var surface = surfaceBase, on = palette.m3onSurface, primary = palette.m3primary;
        var white = Qt.rgba(1, 1, 1, 1);
        var shine = blend(light ? surfaceBase : on, white, .7);
        var reading = 5.4 - .7 * more;
        // Encre sombre : toutes les encres sont sous 0,06 (glassInk), le plancher du verre est donc fixe.
        var floor = .66 - .08 * more;
        var text = light ? floor : glassBound(palette.m3onSurfaceVariant, reading);
        var dock = light ? floor : glassBound(on, reading);
        var rail = glassBound(on, 3.8 - .5 * more);
        var ring = light ? .12 : .50;
        var r;
        if (glassStyle === "clair")
            r = light ? { screen: true, t: blend(primary, white, .88), a: 0, gain: 1, saturation: 1.7, lift: 0, bezel: 28, shift: 36,
                rim: 1, glow: .12 }
                      : { t: surface, a: 0, gain: 1.05, saturation: 1.5, lift: 0, bezel: 28, shift: 36, rim: .85, glow: .16 };
        else if (glassStyle === "profond") {
            var deep = blend(surface, primary, light ? .55 : .40);
            r = light ? { t: deep, a: .52, gain: 1, saturation: 1.8, lift: 0, bezel: 18, shift: 14, rim: 1, glow: .12 }
                      : { through: true, t: deep, a: .14, gain: 1, saturation: 1.35, lift: 0, bezel: 18, shift: 14, rim: 1, glow: .12 };
            shine = blend(primary, white, .30);
            if (!light) {
                text = Math.min(text, .058 * (1 + .45 * more));
                dock = rail = ring = .058 * (1 + .5 * more);
            }
        } else
            r = light ? { screen: true, t: blend(primary, white, .93), a: .90, gain: 1.02, saturation: 1.1, lift: 0, bezel: 16, shift: 12,
                rim: 1, glow: .08 }
                      : { t: blend(primary, on, .12), a: .22, gain: .95, saturation: 2.1, lift: .09, bezel: 16, shift: 12, rim: .65,
                          glow: .07 };
        var bound = level === "frame" ? ring : text;
        var extra = level === "menu" ? .10 : level === "tooltip" ? .18 : 0;
        var narrow = level === "tooltip" || level === "menu";
        var alpha = Math.min(.92, r.a + extra);
        alpha = alpha * (1 - .75 * more) + (.96 - alpha) * less;
        return {
            tint: Qt.alpha(r.t, alpha), gain: r.gain * (1 + (light ? 0 : .35 * more)),
            saturation: r.saturation * (1 + .15 * more), lift: r.lift * (1 - .5 * more),
            curve: r.screen ? 1 : r.through && !light ? -1 : 0, bound: bound, textBound: text, dockBound: dock, railBound: rail,
            bezel: narrow ? Math.min(12, r.bezel) : r.bezel, shift: narrow ? r.shift / 3 : r.shift, rim: r.rim, glow: r.glow,
            rimColor: shine
        };
    }
    // Winlestia Fichiers (WPF) reprend ce verre : recette résolue, publiée au repos (jamais pendant le fondu).
    readonly property var shellRecipe: glassActive && progress >= 1 ? glassRecipe("panel", Bridge.glassClarity ?? 0) : null
    onShellRecipeChanged: if (shellRecipe && Bridge.publishGlassShell)
        Bridge.publishGlassShell(Object.assign({ light: light, clarity: Bridge.glassClarity ?? 0 }, shellRecipe))
    function glassInk(color, strength) {
        if (!glassActive)
            return color;
        var ink = Qt.tint(color, Qt.alpha(pick("m3onSurface", "#e5ebef"), strength ?? .34));
        return light ? darkened(ink, .06) : ink;
    }
    // Encre sombre : clarté OKLab baissée juste assez pour passer sous `limit` (luminance relative), teinte gardée.
    function darkened(c, limit) {
        if (luminance(c) <= limit)
            return c;
        function lin(v) {
            return v <= .04045 ? v / 12.92 : Math.pow((v + .055) / 1.055, 2.4);
        }
        function srgb(v) {
            v = Math.max(0, Math.min(1, v));
            return v <= .0031308 ? v * 12.92 : 1.055 * Math.pow(v, 1 / 2.4) - .055;
        }
        var r = lin(c.r), g = lin(c.g), b = lin(c.b);
        var l = Math.cbrt(.4122214708 * r + .5363325363 * g + .0514459929 * b);
        var m = Math.cbrt(.2119034982 * r + .6806995451 * g + .1073969566 * b);
        var s = Math.cbrt(.0883024619 * r + .2817188376 * g + .6299787005 * b);
        var L = .2104542553 * l + .793617785 * m - .0040720468 * s;
        var A = 1.9779984951 * l - 2.428592205 * m + .4505937099 * s;
        var B = .0259040371 * l + .7827717662 * m - .808675766 * s;
        var low = 0, high = L, out = Qt.rgba(0, 0, 0, c.a);
        for (var i = 0; i < 12; i++) {
            var mid = (low + high) / 2;
            var x = Math.pow(mid + .3963377774 * A + .2158037573 * B, 3);
            var y = Math.pow(mid - .1055613458 * A - .0638541728 * B, 3);
            var z = Math.pow(mid - .0894841775 * A - 1.291485548 * B, 3);
            var tried = Qt.rgba(srgb(4.0767416621 * x - 3.3077115913 * y + .2309699292 * z),
                                srgb(-1.2684380046 * x + 2.6097574011 * y - .3413193965 * z),
                                srgb(-.0041960863 * x - .7034186147 * y + 1.707614701 * z), c.a);
            if (luminance(tried) > limit)
                high = mid;
            else {
                low = mid;
                out = tried;
            }
        }
        return out;
    }
    function glassLayer(color, strength) {
        return Bridge.glassEnabled ? Qt.alpha(color, Math.min(.06, Bridge.glassOpacity * .2 * strength)) : color;
    }
    // Écran de verrouillage : la teinte verre ne fait varier que l’alpha, on retrouve la couleur pleine.
    function solid(color) {
        return Qt.alpha(color, 1);
    }
    function layer(color, level) {
        return Qt.tint(color, Qt.alpha(palette.m3primary, Math.min(.18, level * .025)));
    }
    // Texte posé directement sur le voile noir (m3scrim) : en mode clair, l'encre passe à la couleur inverse de la palette.
    function onVeil(color, strength) {
        return light ? Qt.alpha(palette.m3inverseOnSurface, strength ?? 1) : color;
    }
    function onColour(color) {
        return palette.m3onSurface;
    }
}
