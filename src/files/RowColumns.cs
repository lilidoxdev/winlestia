// Cellules d'une ligne de la vue Détails, après le nom : une par colonne montrée, dans l'ordre choisi. La liste des colonnes descend par
// héritage depuis la liste du volet : aucun abonnement par ligne.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace WinlestiaFiles;

public sealed class RowColumns : Panel
{
    internal static readonly DependencyProperty ShownProperty =
        DependencyProperty.RegisterAttached("Shown", typeof(IReadOnlyList<ColumnState>),
        typeof(RowColumns), new FrameworkPropertyMetadata(Array.Empty<ColumnState>(), FrameworkPropertyMetadataOptions.Inherits,
            (d, _) => (d as RowColumns)?.Rebuild()));

    readonly List<ColumnId> made = new();
    IReadOnlyList<ColumnState> Shown => (IReadOnlyList<ColumnState>)GetValue(ShownProperty);

    public RowColumns() => Rebuild();

    void Rebuild()
    {
        var ids = Shown.Select(c => c.Id).ToList();
        if (!ids.SequenceEqual(made))
        {
            made.Clear();
            made.AddRange(ids);
            InternalChildren.Clear();
            foreach (var id in ids)
                InternalChildren.Add(new ColumnCell(id));
        }
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size available)
    {
        double height = 0, total = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Measure(new Size(Shown[i].Width, available.Height));
            height = Math.Max(height, InternalChildren[i].DesiredSize.Height);
            total += Shown[i].Width;
        }
        return new Size(total, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Arrange(new Rect(x, 0, Shown[i].Width, final.Height));
            x += Shown[i].Width;
        }
        return final;
    }
}
