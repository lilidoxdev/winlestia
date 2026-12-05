.pragma library
// Dock : catalogue des boutons personnalisables et calculs purs sur les deux listes ordonnées (barre, tiroir).
// Les libellés sont du texte source français : l'appelant les traduit avec qsTr(label(id)).

// kind : launcher (place fixe à gauche, barre ou masqué), tool, toggle (bascule rapide), shortcut (ouvre Windows).
var ITEMS = {
    start: {icon: "apps", label: "Menu démarrer", kind: "launcher"},
    recycle: {icon: "delete", label: "Corbeille", kind: "launcher"},
    files: {icon: "folder", label: "Fichiers", kind: "launcher"},
    search: {icon: "search", label: "Recherche", kind: "launcher"},
    autoTile: {icon: "grid_view", label: "Organisation automatique", kind: "tool"},
    volume: {icon: "volume_up", label: "Volume et luminosité", kind: "tool"},
    network: {icon: "wifi", label: "Réseau", kind: "tool"},
    settings: {icon: "settings", label: "Paramètres", kind: "tool"},
    power: {icon: "power_settings_new", label: "Alimentation", kind: "tool"},
    tray: {icon: "apps", label: "Applications en arrière-plan", kind: "tool"},
    wifi: {icon: "wifi", label: "Wi-Fi", kind: "toggle"},
    bluetooth: {icon: "bluetooth", label: "Bluetooth", kind: "toggle"},
    airplane: {icon: "flight", label: "Mode avion", kind: "toggle"},
    micMute: {icon: "mic_off", label: "Couper le micro", kind: "toggle"},
    keepAwake: {icon: "coffee", label: "Garder éveillé", kind: "toggle"},
    nightLight: {icon: "nightlight", label: "Éclairage nocturne", kind: "shortcut"},
    focus: {icon: "do_not_disturb_on", label: "Ne pas déranger", kind: "shortcut"}
};

var ORDER = ["start", "recycle", "files", "search", "autoTile", "volume", "network", "settings", "power", "tray",
    "wifi", "bluetooth", "airplane", "micMute", "keepAwake", "nightLight", "focus"];

var DEFAULT_BAR = ["start", "recycle", "files", "search", "volume", "network", "settings", "power", "tray"];
var DEFAULT_DRAWER = ["autoTile", "wifi", "bluetooth", "micMute", "keepAwake"];

function known(id) {
    return Object.prototype.hasOwnProperty.call(ITEMS, id);
}

function isLauncher(id) {
    return known(id) && ITEMS[id].kind === "launcher";
}

function icon(id) {
    return known(id) ? ITEMS[id].icon : "";
}

function label(id) {
    return known(id) ? ITEMS[id].label : "";
}

function kind(id) {
    return known(id) ? ITEMS[id].kind : "";
}

function defaults() {
    return {bar: DEFAULT_BAR.slice(), drawer: DEFAULT_DRAWER.slice()};
}

// Listes saines : ids connus, sans doublon (la barre prime), lanceurs et `tray` hors tiroir, `settings` et `tray` toujours présents
// (un ordre enregistré sans `tray` l'ajoute en fin de barre, sa place par défaut).
// Une liste absente (undefined/null) retombe sur les valeurs par défaut.
function normalize(bar, drawer) {
    var d = defaults();
    var b = Array.isArray(bar) ? bar : (bar && bar.length !== undefined ? Array.prototype.slice.call(bar) : d.bar);
    var t = Array.isArray(drawer) ? drawer : (drawer && drawer.length !== undefined ? Array.prototype.slice.call(drawer) : d.drawer);
    var seen = {};
    var outBar = [];
    var outDrawer = [];
    b.forEach(function (id) {
        if (known(id) && !seen[id]) {
            seen[id] = true;
            outBar.push(id);
        }
    });
    t.forEach(function (id) {
        if (known(id) && !seen[id]) {
            seen[id] = true;
            if (isLauncher(id) || id === "tray")
                outBar.push(id);
            else
                outDrawer.push(id);
        }
    });
    if (!seen.settings)
        outBar.push("settings");
    if (!seen.tray)
        outBar.push("tray");
    return {bar: outBar, drawer: outDrawer};
}

// "bar", "drawer" ou "hidden".
function placement(bar, drawer, id) {
    var l = normalize(bar, drawer);
    if (l.bar.indexOf(id) >= 0)
        return "bar";
    if (l.drawer.indexOf(id) >= 0)
        return "drawer";
    return "hidden";
}

function canPlace(id, where) {
    if (!known(id))
        return false;
    if (where === "drawer")
        return !isLauncher(id) && id !== "tray";
    if (where === "hidden")
        return id !== "settings" && id !== "tray";
    return where === "bar";
}

// Déplace id vers where (bar, drawer, hidden) en fin de liste ; une demande impossible rend les listes inchangées.
function setPlacement(bar, drawer, id, where) {
    var l = normalize(bar, drawer);
    if (!canPlace(id, where) || placement(l.bar, l.drawer, id) === where)
        return l;
    l.bar = l.bar.filter(function (x) { return x !== id; });
    l.drawer = l.drawer.filter(function (x) { return x !== id; });
    if (where === "bar")
        l.bar.push(id);
    else if (where === "drawer")
        l.drawer.push(id);
    return l;
}

// Voisin d'id dans sa liste à la distance delta (-1 ou +1) ; les lanceurs gardent leur place fixe et sont ignorés.
function neighbour(list, id, delta) {
    var i = list.indexOf(id) + delta;
    while (i >= 0 && i < list.length && isLauncher(list[i]))
        i += delta;
    return i >= 0 && i < list.length ? i : -1;
}

function canMove(bar, drawer, id, delta) {
    if (isLauncher(id))
        return false;
    var l = normalize(bar, drawer);
    var list = l.bar.indexOf(id) >= 0 ? l.bar : l.drawer;
    return list.indexOf(id) >= 0 && neighbour(list, id, delta) >= 0;
}

// Échange id avec son voisin de même liste (delta -1 = vers le début, +1 = vers la fin).
function move(bar, drawer, id, delta) {
    var l = normalize(bar, drawer);
    if (!canMove(l.bar, l.drawer, id, delta))
        return l;
    var list = l.bar.indexOf(id) >= 0 ? l.bar : l.drawer;
    var from = list.indexOf(id);
    var to = neighbour(list, id, delta);
    list[from] = list[to];
    list[to] = id;
    return l;
}

// Ids des lignes de réglage, regroupés : barre, tiroir, puis masqués (lanceurs d'abord, dans l'ordre du catalogue).
function rows(bar, drawer) {
    var l = normalize(bar, drawer);
    var hidden = ORDER.filter(function (id) { return l.bar.indexOf(id) < 0 && l.drawer.indexOf(id) < 0; });
    return l.bar.concat(l.drawer, hidden);
}

// Ids de la barre hors lanceurs, dans l'ordre : groupe de droite du dock.
function barTools(bar, drawer) {
    return normalize(bar, drawer).bar.filter(function (id) { return !isLauncher(id); });
}

// Déplace l'outil id à la position `to` parmi les outils de la barre (lanceurs hors compte) ; les lanceurs gardent leur place fixe.
// Id inconnu, hors barre ou position identique : listes simplement normalisées.
function reorderBar(bar, drawer, id, to) {
    var l = normalize(bar, drawer);
    var tools = l.bar.filter(function (x) { return !isLauncher(x); });
    var from = tools.indexOf(id);
    if (from < 0)
        return l;
    tools.splice(from, 1);
    tools.splice(Math.max(0, Math.min(tools.length, Math.round(to))), 0, id);
    var next = 0;
    l.bar = l.bar.map(function (x) { return isLauncher(x) ? x : tools[next++]; });
    return l;
}

// Index d'arrivée (parmi les outils affichés) d'un outil glissé : son centre visuel (x + décalage + largeur/2) est comparé aux
// milieux des autres outils, à leurs positions réelles (largeurs variables + espacement). widths : largeurs affichées dans l'ordre.
function dropIndex(widths, spacing, from, delta) {
    if (from < 0 || from >= widths.length)
        return from;
    var x = 0, starts = [];
    for (var i = 0; i < widths.length; i++) {
        starts.push(x);
        x += widths[i] + spacing;
    }
    var centre = starts[from] + delta + widths[from] / 2;
    var target = 0;
    for (var j = 0; j < widths.length; j++)
        if (j !== from && starts[j] + widths[j] / 2 < centre)
            target++;
    return target;
}

// Glyphe Material Symbols du type d'un périphérique (pastille de batterie du dock et réglages).
function peripheralIcon(kind) {
    var icons = {headset: "headphones", gamepad: "sports_esports", mouse: "mouse", keyboard: "keyboard", laptop: "laptop_windows"};
    return icons[kind] || "devices_other";
}
