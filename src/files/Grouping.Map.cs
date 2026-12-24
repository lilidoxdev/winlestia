// Plan d'une liste groupée (arithmétique pure) : où tombent les en-têtes et les cellules, ce qui est replié, où mène une flèche.
// Les éléments restent dans une seule liste plate, déjà rangée par groupe (FolderTab) : un index vaut partout la même chose.
using System;
using System.Collections.Generic;
using System.Linq;

namespace WinlestiaFiles;

internal sealed class GroupSection
{
    internal GroupSection(GroupKey key, int first)
    {
        Key = key;
        First = first;
    }
    internal GroupKey Key
    {
        get;
    }
    internal int First
    {
        get;
    }
    internal int Count
    {
        get; set;
    }
    internal bool Collapsed
    {
        get; set;
    }
    internal double Top
    {
        get; set;
    }
    internal int Last => First + Count - 1;
}

internal enum GroupMove
{
    Up, Down, Left, Right, PageUp, PageDown, Home, End
}

internal sealed class GroupMap
{
    internal const double HeaderHeight = 36;
    readonly List<GroupSection> sections = new();
    readonly HashSet<FileItem> hidden = new();
    int cols;
    double cellH;

    internal IReadOnlyList<GroupSection> Sections => sections;
    internal bool On => sections.Count > 0;
    internal double Height
    {
        get; private set;
    }

    // Rappel posé par le volet : reconstruit le plan juste avant qu'on le lise.
    internal bool Dirty;
    internal Action? Refresh;
    internal Action<GroupSection>? Toggled;
    internal void Ensure()
    {
        if (!Dirty)
            return;
        Dirty = false;
        Refresh?.Invoke();
    }

    internal void Build(IReadOnlyList<FileItem> items, GroupBy by, DateTime now, DayOfWeek firstDay, ISet<string> collapsed)
    {
        sections.Clear();
        hidden.Clear();
        cols = 0;
        Height = 0;
        if (by == GroupBy.None)
            return;
        for (int i = 0; i < items.Count; i++)
        {
            var key = Grouping.KeyOf(items[i], by, now, firstDay);
            var last = sections.Count > 0 ? sections[^1] : null;
            if (last == null || last.Key.Key != key.Key)
                sections.Add(last = new GroupSection(key, i) { Collapsed = collapsed.Contains(key.Key) });
            last.Count++;
            if (last.Collapsed)
                hidden.Add(items[i]);
        }
    }

    internal bool Hidden(FileItem item) => hidden.Count > 0 && hidden.Contains(item);
    internal bool AnyHidden => hidden.Count > 0;

    internal void Layout(int columns, double height)
    {
        columns = Math.Max(1, columns);
        if (columns == cols && height == cellH)
            return;
        cols = columns;
        cellH = height;
        double y = 0;
        foreach (var s in sections)
        {
            s.Top = y;
            y += HeaderHeight + (s.Collapsed ? 0 : Rows(s) * cellH);
        }
        Height = y;
    }

    int Rows(GroupSection s) => (s.Count + cols - 1) / cols;

    internal GroupSection? Of(int index)
    {
        int lo = 0, hi = sections.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            var s = sections[mid];
            if (index < s.First)
                hi = mid - 1;
            else if (index > s.Last)
                lo = mid + 1;
            else
                return s;
        }
        return null;
    }

    // Colonne et haut de la cellule ; un élément replié est à la place de son en-tête.
    internal (int Col, double Top) Cell(int index)
    {
        if (Of(index) is not { } s)
            return (0, 0);
        int at = index - s.First;
        return s.Collapsed ? (0, s.Top) : (at % cols, s.Top + HeaderHeight + at / cols * cellH);
    }

    internal bool Shows(GroupSection s, double from, double to) => s.Top < to && s.Top + HeaderHeight > from;

    // Plages d'éléments dépliés dont les rangées touchent [from, to[.
    internal IEnumerable<(int First, int Last)> Ranges(double from, double to)
    {
        foreach (var s in sections)
        {
            if (s.Top >= to)
                yield break;
            double rows = s.Top + HeaderHeight;
            if (s.Collapsed || rows + Rows(s) * cellH <= from || rows >= to)
                continue;
            int first = Math.Max(0, (int)((from - rows) / cellH)), last = (int)Math.Ceiling((to - rows) / cellH) - 1;
            int a = s.First + first * cols, b = Math.Min(s.Last, s.First + (last + 1) * cols - 1);
            if (a <= b)
                yield return (a, b);
        }
    }

    // Premier élément visible à partir du décalage (ancre de défilement).
    internal int FirstAt(double offset) => Ranges(offset, Height + 1).Select(r => r.First).DefaultIfEmpty(-1).First();

    // Destination d'une touche : un élément (Index >= 0) ou un en-tête. `headers` faux (Maj) : les en-têtes sont sautés.
    internal (int Index, GroupSection? Header) Move(int index, GroupMove move, double page, bool headers)
    {
        if (Of(index) is not { } s)
            return (-1, null);
        int at = index - s.First, slot = sections.IndexOf(s);
        switch (move)
        {
            case GroupMove.Left:
                return at > 0 ? (index - 1, null) : Before(slot, cols - 1, headers, index);
            case GroupMove.Right:
                return index < s.Last ? (index + 1, null) : After(slot, 0, headers, index);
            case GroupMove.Up:
                return at >= cols ? (index - cols, null) : Before(slot, at % cols, headers, index);
            case GroupMove.Down:
                if (index + cols <= s.Last)
                    return (index + cols, null);
                return at / cols < Rows(s) - 1 ? (s.Last, null) : After(slot, at % cols, headers, index);
            case GroupMove.Home:
                return (Open().Select(x => x.First).DefaultIfEmpty(index).First(), null);
            case GroupMove.End:
                return (Open().Select(x => x.Last).DefaultIfEmpty(index).Last(), null);
            default:
                var (col, top) = Cell(index);
                return (Near(col, top + (move == GroupMove.PageDown ? page : -page), index), null);
        }
    }

    IEnumerable<GroupSection> Open() => sections.Where(s => !s.Collapsed);

    (int, GroupSection?) Before(int slot, int col, bool headers, int stay)
    {
        if (headers)
            return (-1, sections[slot]);
        for (int i = slot - 1; i >= 0; i--)
            if (!sections[i].Collapsed)
                return (LastRow(sections[i], col), null);
        return (stay, null);
    }

    (int, GroupSection?) After(int slot, int col, bool headers, int stay)
    {
        for (int i = slot + 1; i < sections.Count; i++)
        {
            if (headers)
                return (-1, sections[i]);
            if (!sections[i].Collapsed)
                return (Math.Min(sections[i].First + col, sections[i].Last), null);
        }
        return (stay, null);
    }

    int LastRow(GroupSection s, int col) => Math.Min(s.Last, s.First + (Rows(s) - 1) * cols + col);

    int Near(int col, double y, int stay)
    {
        int best = stay;
        double gap = double.MaxValue;
        foreach (var s in Open())
        {
            double rows = s.Top + HeaderHeight;
            int row = Math.Clamp((int)Math.Round((y - rows) / cellH), 0, Rows(s) - 1);
            double d = Math.Abs(rows + row * cellH - y);
            if (d >= gap)
                continue;
            gap = d;
            best = Math.Min(s.Last, s.First + row * cols + col);
        }
        return best;
    }

    // Depuis un en-tête : l'élément ou l'en-tête suivant.
    internal (int Index, GroupSection? Header) FromHeader(GroupSection s, bool down)
    {
        int slot = sections.IndexOf(s);
        if (down)
            return !s.Collapsed ? (s.First, null) : slot + 1 < sections.Count ? (-1, sections[slot + 1]) : (-1, s);
        if (slot <= 0)
            return (-1, s);
        var above = sections[slot - 1];
        return above.Collapsed ? (-1, above) : (LastRow(above, 0), null);
    }
}
