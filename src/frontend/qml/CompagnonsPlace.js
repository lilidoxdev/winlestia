.pragma library
// La place des compagnons le long du dock, commune au vrai dock et à l’aperçu des réglages.
// `p` va de 0 (tout à gauche) à 1 (tout à droite) ; `width` : dock visible ; `span` : largeur du groupe, personne de sorti.

// Milieu du groupe, compté depuis le bord gauche visible du dock.
function centre(p, width, span, margin) {
    return margin + span / 2 + p * Math.max(0, width - span - 2 * margin);
}

// L’inverse : la place qui met le milieu du groupe à cet endroit.
function position(middle, width, span, margin) {
    var free = width - span - 2 * margin;
    return free > 0 ? Math.max(0, Math.min(1, (middle - margin - span / 2) / free)) : 0.5;
}
