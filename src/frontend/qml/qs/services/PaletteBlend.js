// Mélange de deux couleurs « #rgb », « #rrggbb » ou « #aarrggbb » (convention Qt). Fonctions pures, sans état.
function parse(text) {
    var s = String(text);
    if (s.charAt(0) !== "#")
        return null;
    s = s.slice(1);
    if (s.length === 3)
        s = s.charAt(0) + s.charAt(0) + s.charAt(1) + s.charAt(1) + s.charAt(2) + s.charAt(2);
    if (s.length === 6)
        s = "ff" + s;
    if (!/^[0-9a-fA-F]{8}$/.test(s))
        return null;
    return [parseInt(s.substr(2, 2), 16), parseInt(s.substr(4, 2), 16), parseInt(s.substr(6, 2), 16), parseInt(s.substr(0, 2), 16)];
}

function hex(n) {
    var v = Math.max(0, Math.min(255, Math.round(n))).toString(16);
    return v.length < 2 ? "0" + v : v;
}

// t = 0 donne « from », t = 1 donne « to ». Une couleur illisible (nom, format inconnu) bascule directement sur « to ».
function mix(from, to, t) {
    if (t >= 1)
        return to;
    var a = parse(from), b = parse(to);
    if (!a || !b)
        return to;
    if (t <= 0)
        return from;
    var out = [];
    for (var i = 0; i < 4; i++)
        out.push(a[i] + (b[i] - a[i]) * t);
    return "#" + hex(out[3]) + hex(out[0]) + hex(out[1]) + hex(out[2]);
}

// Vrai si les deux palettes ont les mêmes rôles aux mêmes valeurs (Bridge.changed notifie aussi sans changement de couleur).
function same(a, b) {
    var k, n = 0;
    a = a || {};
    b = b || {};
    for (k in a) {
        n++;
        if (b[k] === undefined || String(a[k]) !== String(b[k]))
            return false;
    }
    for (k in b)
        n--;
    return n === 0;
}

// Palette affichée à l'instant t : sert de point de départ quand une nouvelle palette arrive en cours de transition.
function snapshot(from, to, t) {
    var out = {}, k;
    for (k in to)
        out[k] = String(mix(from[k] !== undefined ? from[k] : to[k], to[k], t));
    for (k in from)
        if (out[k] === undefined)
            out[k] = String(from[k]);
    return out;
}

// Texte discret (m3outlineText) pour une palette qui ne le fournit pas : même calcul que custom_palette.quiet_text.
function lum(c) {
    var v = parse(c), w = [0.2126, 0.7152, 0.0722], sum = 0;
    for (var i = 0; i < 3; i++) {
        var x = v[i] / 255;
        sum += w[i] * (x <= 0.04045 ? x / 12.92 : Math.pow((x + 0.055) / 1.055, 2.4));
    }
    return sum;
}

function quiet(p) {
    var path = [p.m3outline, p.m3onSurfaceVariant, p.m3onSurface], lums = [], i, step, k;
    var surfaces = ["m3surface", "m3surfaceContainer", "m3surfaceContainerHigh", "m3surfaceContainerHighest", "m3secondaryContainer"];
    for (i = 0; i < surfaces.length; i++)
        if (p[surfaces[i]] !== undefined && parse(p[surfaces[i]]))
            lums.push(lum(p[surfaces[i]]));
    if (!lums.length || !path.every(c => c !== undefined && parse(c)))
        return undefined;
    path.push(lum(p.m3surface ?? p.m3background ?? "#000000") < 0.179 ? "#ffffff" : "#000000");
    for (i = 0; i < 3; i++) {
        var a = parse(path[i]), b = parse(path[i + 1]);
        for (step = 0; step <= 100; step++) {
            var c = "#";
            for (k = 0; k < 3; k++)
                c += hex((a[k] * (100 - step) + b[k] * step) / 100);
            var own = lum(c);
            if (lums.every(s => (Math.max(own, s) + 0.05) / (Math.min(own, s) + 0.05) >= 4.5))
                return c;
        }
    }
    return path[3];
}
