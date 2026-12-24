// language: C# 12, file: StateDelta.cs, target: .NET 8, réponse « state » réduite aux sections qui ont changé
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
namespace PanneauxGlass;

// Compare chaque section de premier niveau à celle du dernier envoi. Un client qui n'annonce pas la révision courante
// (connexion, reconnexion, réponse perdue) reçoit l'état complet.
internal sealed class StateDelta
{
    Dictionary<string, string> sent = new();
    long revision;

    public (Dictionary<string, JsonElement> State, long Revision, bool Delta, string[]? Removed) Next(JsonElement full, long known)
    {
        bool delta = revision != 0 && known == revision;
        var current = new Dictionary<string, string>();
        var changed = new Dictionary<string, JsonElement>();
        foreach (var section in full.EnumerateObject())
        {
            string raw = section.Value.GetRawText();
            current[section.Name] = raw;
            if (!delta || !sent.TryGetValue(section.Name, out var before) || before != raw)
                changed[section.Name] = section.Value;
        }
        string[] removed = delta ? sent.Keys.Where(k => !current.ContainsKey(k)).ToArray() : [];
        if (!delta || changed.Count > 0 || removed.Length > 0)
            revision++;
        sent = current;
        return (changed, revision, delta, removed.Length > 0 ? removed : null);
    }
}
