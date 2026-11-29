// C# 12 / DockOrder.cs. Ordre stable des applications ouvertes du dock : numéro d'apparition, jamais le z-order ni le focus.
using System;
using System.Collections.Generic;
using System.Linq;
namespace PanneauxGlass;

internal sealed class DockOrder
{
    readonly Dictionary<string, long> firstSeen = new(StringComparer.OrdinalIgnoreCase);
    long next;
    // Trie les clés vivantes par première apparition ; les nouvelles s'ajoutent à la fin (ordre d'entrée), les disparues sont oubliées.
    public List<string> Sort(IEnumerable<string> liveKeys)
    {
        var live = liveKeys.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (string gone in firstSeen.Keys.Except(live, StringComparer.OrdinalIgnoreCase).ToList())
            firstSeen.Remove(gone);
        foreach (string key in live)
            if (!firstSeen.ContainsKey(key))
                firstSeen[key] = next++;
        return live.OrderBy(k => firstSeen[k]).ToList();
    }
}
