// Avis du moteur : modèle à traduire, puis ses valeurs séparées par U+001F.
// Confirmations sans conséquence : elles ne sont pas gardées pour la sortie du plein écran.
function important(text) {
    return ["Fichiers copiés dans le presse-papiers.", "Archive ZIP créée.", "Historique effacé", "Clé AudD enregistrée",
        "Clé AudD effacée", "Raccourci enregistré"].indexOf(String(text)) < 0;
}

function localized(text) {
    const parts = String(text).split("\u001f");
    let result = qsTr(parts[0]);
    for (let i = 1; i < parts.length; i++)
        result = result.arg(qsTr(parts[i]));
    return result;
}
