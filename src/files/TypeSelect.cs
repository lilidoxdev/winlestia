// Sélection en tapant le début du nom, comme dans l'Explorateur. Accents et casse ignorés ; aucune minuterie : le délai se calcule sur
// l'horodatage des touches.
//
// Branchement (un objet par volet) :
//   dans PreviewTextInput :  int i = typing.Find(e.Text, e.Timestamp, noms, indexCourant);   // noms dans l'ordre affiché
//                            if (i >= 0) sélectionner et montrer noms[i] ; typing.Active(e.Timestamp) = frappe en cours.
//   typing.Reset()           au changement de dossier ou à une touche de déplacement.
// Une lettre seule passe au nom suivant, la même lettre répétée continue, plusieurs lettres affinent depuis l'élément courant.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WinlestiaFiles;

internal sealed class TypeSelect
{
    internal const int DelayMs = 1000;
    const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth;
    static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    string typed = "";
    int last;

    internal string Typed => typed;

    // Vrai si une frappe à cet instant prolongerait la recherche (l'espace fait alors partie du nom).
    internal bool Active(int timestamp) => typed.Length > 0 && Within(timestamp);

    // Soustraction non vérifiée : l'horodatage de Windows repasse par zéro tous les 49 jours.
    bool Within(int timestamp) => unchecked((uint)(timestamp - last)) <= DelayMs;

    internal void Reset() => typed = "";

    // Index à sélectionner, ou -1 si rien ne correspond ou si le texte n'est pas une recherche.
    internal int Find(string text, int timestamp, IReadOnlyList<string> names, int current)
    {
        if (!Within(timestamp))
            typed = "";
        if (text.Length == 0 || text.Any(char.IsControl) || (typed.Length == 0 && string.IsNullOrWhiteSpace(text)))
            return -1;
        typed += text;
        last = timestamp;
        if (names.Count == 0)
            return -1;
        var letters = StringInfo.ParseCombiningCharacters(typed);
        string first = StringInfo.GetNextTextElement(typed);
        bool repeated = letters.All(i => Compare.Compare(StringInfo.GetNextTextElement(typed, i), first, Loose) == 0);
        string prefix = repeated ? first : typed;
        int start = current < 0 || current >= names.Count ? 0 : repeated ? current + 1 : current;
        for (int i = 0; i < names.Count; i++)
        {
            int at = (start + i) % names.Count;
            if (Compare.IsPrefix(names[at], prefix, Loose))
                return at;
        }
        return -1;
    }
}
