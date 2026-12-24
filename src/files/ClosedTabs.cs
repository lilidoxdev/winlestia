// Pile bornée des onglets fermés, pour « Rouvrir l'onglet fermé » (Ctrl+Maj+T). En mémoire seulement.
//
// Branchement :
//   closed.Push(new ClosedTab(chemin, historique, index, position))   à la fermeture (FolderTab expose son historique et son index).
//   if (closed.Pop() is { } onglet) ...                               rouvre le dernier ; onglet.Slot(nombre d'onglets) = position valable.
//   closed.Items                                                      du plus récent au plus ancien ; closed.Take(i) en rouvre un précis.
using System;
using System.Collections.Generic;
using System.Linq;

namespace WinlestiaFiles;

// Index : place de Path dans History. Position : place de l'onglet dans la barre au moment de la fermeture.
internal sealed record ClosedTab(string Path, IReadOnlyList<string> History, int Index, int Position)
{
    internal int Slot(int count) => Math.Clamp(Position, 0, count);
}

internal sealed class ClosedTabs
{
    internal const int MaxHistory = 50;
    readonly int max;
    readonly List<ClosedTab> list = new();

    internal ClosedTabs(int max = 25) => this.max = Math.Max(1, max);

    internal int Count => list.Count;
    internal IReadOnlyList<ClosedTab> Items => list.AsEnumerable().Reverse().ToList();

    internal void Push(ClosedTab tab)
    {
        if (tab.Path.Length == 0)
            return;
        list.Add(Clean(tab));
        if (list.Count > max)
            list.RemoveAt(0);
    }

    internal ClosedTab? Pop() => Take(0);

    // recent : 0 = dernier fermé.
    internal ClosedTab? Take(int recent)
    {
        int at = list.Count - 1 - recent;
        if (recent < 0 || at < 0)
            return null;
        var tab = list[at];
        list.RemoveAt(at);
        return tab;
    }

    internal void Clear() => list.Clear();

    // Copie l'historique (l'onglet peut encore changer), le borne autour de la page courante et garantit History[Index] == Path.
    static ClosedTab Clean(ClosedTab t)
    {
        int index = Math.Clamp(t.Index, 0, Math.Max(0, t.History.Count - 1));
        if (t.History.Count == 0 || !string.Equals(t.History[index], t.Path, StringComparison.OrdinalIgnoreCase))
            return t with
            {
                History = new[] { t.Path },
                Index = 0
            };
        int start = Math.Clamp(index - MaxHistory / 2, 0, Math.Max(0, t.History.Count - MaxHistory));
        return t with
        {
            History = t.History.Skip(start).Take(MaxHistory).ToArray(),
            Index = index - start
        };
    }
}
