// Colonnes de la vue détails. Une instance par volet : le choix et les largeurs de départ (ColumnSet) sont ceux du dossier, la place
// disponible décide de celles qu'on montre.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace WinlestiaFiles;

// Nom prend le reste ; Emplacement a une largeur nulle sauf pendant l'affichage d'une recherche en sous-dossiers. Les autres colonnes
// suivent l'ordre du ColumnSet : Shown est un instantané, remplacé (jamais modifié) à chaque changement.
internal sealed class ColumnLayout
{
    internal event Action? Changed;
    double loc = Metrics.ColLocation, width = double.PositiveInfinity;
    bool locShown;

    internal ColumnSet Set { get; private set; } = ColumnSet.Default;
    internal IReadOnlyList<ColumnState> Shown { get; private set; } = Array.Empty<ColumnState>();
    internal bool Narrow
    {
        get; private set;
    }
    internal bool DateHidden => Set.Has(ColumnId.Modified) && !Shown.Any(c => c.Id == ColumnId.Modified);
    internal bool LocShown => locShown;

    internal ColumnLayout() => Compute();

    GridLength Of(ColumnId id) => new(Shown.FirstOrDefault(c => c.Id == id)?.Width ?? 0);
    internal GridLength ModW => Of(ColumnId.Modified);
    internal GridLength TypeW => Of(ColumnId.Type);
    internal GridLength SizeW => Of(ColumnId.Size);
    internal GridLength LocW => new(!locShown ? 0 : DateHidden ? Math.Min(loc, Metrics.ColLocationNarrow) : loc);

    internal void Use(ColumnSet set)
    {
        Set = set;
        Update();
    }

    internal void ShowLocation(bool on)
    {
        if (locShown == on)
            return;
        locShown = on;
        Update();
    }

    internal void Fit(double available)
    {
        if (width == available)
            return;
        width = available;
        Update();
    }

    // delta > 0 élargit la colonne (la colonne Nom rend la place).
    internal void Resize(ColumnId id, double delta)
    {
        if (Set.Columns.FirstOrDefault(c => c.Id == id) is { } c)
            Use(Set.Resize(id, c.Width + delta));
    }

    internal void Resize(string column, double delta)
    {
        if (column == "loc")
        {
            loc = Math.Clamp(loc + delta, ColumnDef.MinWidth, ColumnDef.MaxWidth);
            Update();
        }
        else
            Resize(column switch
            {
                "mod" => ColumnId.Modified,
                "type" => ColumnId.Type,
                _ => ColumnId.Size
            }, delta);
    }

    internal double Width(string column) => column == "loc" ? loc
        : Set.Columns.FirstOrDefault(c => c.Id == (column switch
        {
            "mod" => ColumnId.Modified,
            "type" => ColumnId.Type,
            _ => ColumnId.Size
        }))?.Width ?? 0;

    void Update()
    {
        var before = (Shown, LocW);
        Compute();
        if (before.LocW != LocW || !before.Shown.SequenceEqual(Shown))
            Changed?.Invoke();
    }

    // Volet étroit : Type disparaît d'abord et Modifié se resserre ; puis les colonnes s'effacent de la droite vers la gauche, Modifié
    // ensuite et Taille en dernier, tant que le nom n'a pas sa place.
    void Compute()
    {
        var list = Set.Columns.Skip(1).ToList();
        Narrow = width < Metrics.NarrowList;
        if (Narrow)
        {
            list.RemoveAll(c => c.Id == ColumnId.Type);
            int at = list.FindIndex(c => c.Id == ColumnId.Modified);
            if (at >= 0)
                list[at] = list[at] with
                {
                    Width = Math.Min(list[at].Width, Metrics.ColModifiedNarrow)
                };
        }
        double Room() => width - Metrics.IconColumn - Metrics.ScrollWidth - list.Sum(c => c.Width);
        while (list.Count > 0 && Room() < Metrics.NameMin)
        {
            int at = list.FindLastIndex(c => c.Id is not (ColumnId.Modified or ColumnId.Size));
            if (at < 0)
                at = list.FindIndex(c => c.Id == ColumnId.Modified);
            if (at < 0)
                break;
            list.RemoveAt(at);
        }
        Shown = list;
    }
}
