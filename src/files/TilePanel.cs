// Panneau d'habillage virtualisant pour la vue grandes icônes : cellules fixes, défilement en pixels par rangées, seules les rangées
// visibles tiennent des conteneurs (recyclés). Avec un plan de groupes (GroupMap), les en-têtes sont des enfants visuels ajoutés après
// les conteneurs : ils défilent, se cliquent et prennent le focus comme le reste, et rien de ce qui est replié n'est réalisé.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WinlestiaFiles;

public sealed class TilePanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty CellWProperty = DependencyProperty.Register(nameof(CellW), typeof(double), typeof(TilePanel),
        new FrameworkPropertyMetadata(132.0,
        FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty CellHProperty = DependencyProperty.Register(nameof(CellH), typeof(double), typeof(TilePanel),
        new FrameworkPropertyMetadata(156.0,
        FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));
    public double CellW
    {
        get => (double)GetValue(CellWProperty); set => SetValue(CellWProperty, value);
    }
    public double CellH
    {
        get => (double)GetValue(CellHProperty); set => SetValue(CellHProperty, value);
    }
    // CellW nul : une seule colonne pleine largeur (vue Détails groupée).
    internal static readonly DependencyProperty MapProperty = DependencyProperty.Register("Map", typeof(object), typeof(TilePanel));
    GroupMap? Map => GetValue(MapProperty) as GroupMap;
    readonly List<GroupHeader> headers = new();
    double cellW = 1;
    internal int Cols => cols;
    ScrollViewer? owner;
    Size extent, viewport;
    double offsetY;
    int cols = 1;

    ItemsControl? Owner => ItemsControl.GetItemsOwner(this);

    protected override Size MeasureOverride(Size available)
    {
        _ = InternalChildren;                                   // crée le générateur
        double w = double.IsInfinity(available.Width) ? Math.Max(1, CellW) : available.Width;
        double h = double.IsInfinity(available.Height) ? CellH * 4 : available.Height;
        var owner = Owner;
        int n = owner?.Items.Count ?? 0;
        cellW = CellW < 1 ? w : CellW;
        cols = CellW < 1 ? 1 : Math.Max(1, (int)(w / CellW));
        var map = Map;
        map?.Ensure();
        map?.Layout(cols, CellH);
        var newExtent = new Size(w, map is { On: true } ? map.Height : Math.Ceiling(n / (double)cols) * CellH);
        var newViewport = new Size(w, h);
        bool changed = newExtent != extent || newViewport != viewport;
        extent = newExtent;
        viewport = newViewport;
        offsetY = Math.Clamp(offsetY, 0, Math.Max(0, extent.Height - viewport.Height));
        if (changed)
            this.owner?.InvalidateScrollInfo();

        if (map is { On: true })
        {
            Realize(map.Ranges(offsetY, offsetY + h).Select(r => (r.First, Math.Min(r.Last, n - 1)))
                .Where(r => r.First <= r.Item2).ToList(), owner);
            PlaceHeaders(map.Sections.Where(s => map.Shows(s, offsetY, offsetY + h)).ToList());
            return new Size(w, h);
        }
        PlaceHeaders(Array.Empty<GroupSection>());
        int firstRow = (int)(offsetY / CellH), lastRow = (int)((offsetY + h - 0.5) / CellH);
        int first = Math.Min(firstRow * cols, n), last = Math.Min((lastRow + 1) * cols, n) - 1;
        Realize(last < first ? Array.Empty<(int, int)>() : new[] { (first, last) }, owner);
        return new Size(w, h);
    }

    // ---- en-têtes de groupe ----
    protected override int VisualChildrenCount => base.VisualChildrenCount + headers.Count;
    protected override Visual GetVisualChild(int index)
    {
        int own = base.VisualChildrenCount;
        return index < own ? base.GetVisualChild(index) : headers[index - own];
    }

    // Un en-tête garde son groupe tant qu'il reste visible (le focus clavier ne saute pas d'un groupe à l'autre en défilant).
    void PlaceHeaders(IReadOnlyList<GroupSection> wanted)
    {
        var free = headers.Where(h => !wanted.Any(s => s.Key.Key == h.Section.Key.Key)).ToList();
        foreach (var section in wanted)
        {
            var header = headers.FirstOrDefault(h => h.Section.Key.Key == section.Key.Key && !free.Contains(h));
            if (header == null && free.Count > 0)
            {
                header = free[^1];
                free.RemoveAt(free.Count - 1);
            }
            if (header == null)
            {
                header = new GroupHeader();
                header.Click += (o, _) => Map?.Toggled?.Invoke(((GroupHeader)o).Section);
                headers.Add(header);
                AddVisualChild(header);
            }
            header.Show(section);
            header.Measure(new Size(cellW * cols, GroupMap.HeaderHeight));
        }
        foreach (var header in free)
        {
            headers.Remove(header);
            RemoveVisualChild(header);
        }
    }

    internal GroupHeader? HeaderOf(GroupSection section) => headers.FirstOrDefault(h => h.Section.Key.Key == section.Key.Key);

    void Realize(IReadOnlyList<(int First, int Last)> ranges, ItemsControl? owner)
    {
        var gen = ItemContainerGenerator;
        bool recycle = gen is IRecyclingItemContainerGenerator && owner != null
            && GetVirtualizationMode(owner) == VirtualizationMode.Recycling;
        for (int i = InternalChildren.Count - 1; i >= 0; i--)
        {
            var pos = new GeneratorPosition(i, 0);
            int index = gen.IndexFromGeneratorPosition(pos);
            if (index >= 0 && ranges.Any(r => index >= r.First && index <= r.Last))
                continue;
            if (recycle)
                ((IRecyclingItemContainerGenerator)gen).Recycle(pos, 1);
            else
                gen.Remove(pos, 1);
            RemoveInternalChildRange(i, 1);
        }
        foreach (var (first, last) in ranges)
            Generate(gen, first, last);
    }

    void Generate(IItemContainerGenerator gen, int first, int last)
    {
        var start = gen.GeneratorPositionFromIndex(first);
        int child = start.Offset == 0 ? start.Index : start.Index + 1;
        using (gen.StartAt(start, GeneratorDirection.Forward, true))
        {
            for (int index = first; index <= last; index++, child++)
            {
                var element = (UIElement)gen.GenerateNext(out _);
                // Un conteneur recyclé n'est pas annoncé comme neuf : seul compte s'il est déjà à sa place.
                if (child >= InternalChildren.Count || !ReferenceEquals(InternalChildren[child], element))
                {
                    if (child >= InternalChildren.Count)
                        AddInternalChild(element);
                    else
                        InsertInternalChild(child, element);
                    gen.PrepareItemContainer(element);
                }
                element.Measure(new Size(cellW, CellH));
            }
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var gen = ItemContainerGenerator;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int index = gen.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            var (col, top) = Map is { On: true } map ? map.Cell(index) : (index % cols, index / cols * CellH);
            InternalChildren[i].Arrange(new Rect(col * cellW, top - offsetY, cellW, CellH));
        }
        foreach (var header in headers)
            header.Arrange(new Rect(0, header.Section.Top - offsetY, finalSize.Width, GroupMap.HeaderHeight));
        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        switch (args.Action)
        {
            case System.Collections.Specialized.NotifyCollectionChangedAction.Remove:
            case System.Collections.Specialized.NotifyCollectionChangedAction.Replace:
            case System.Collections.Specialized.NotifyCollectionChangedAction.Move:
                RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
                break;
        }
        InvalidateMeasure();
    }

    protected override void BringIndexIntoView(int index)
    {
        double top = index / cols * CellH;
        if (Map is { On: true } map)
        {
            top = map.Cell(index).Top;
            if (map.Of(index) is { } s && index - s.First < cols && top - GroupMap.HeaderHeight < offsetY)
                top -= GroupMap.HeaderHeight;                // première rangée d'un groupe : son titre vient avec
        }
        Show(top, CellH);
    }

    internal void Show(double top, double height)
    {
        double bottom = top + height;
        if (top < offsetY)
            SetVerticalOffset(top);
        else if (bottom > offsetY + viewport.Height)
            SetVerticalOffset(bottom - viewport.Height);
    }

    // ---- IScrollInfo (pixels verticaux seulement) --------------------------------------------------------------------
    public bool CanVerticallyScroll { get; set; } = true;
    public bool CanHorizontallyScroll
    {
        get; set;
    }
    public double ExtentWidth => extent.Width;
    public double ExtentHeight => extent.Height;
    public double ViewportWidth => viewport.Width;
    public double ViewportHeight => viewport.Height;
    public double HorizontalOffset => 0;
    public double VerticalOffset => offsetY;
    public ScrollViewer? ScrollOwner
    {
        get => owner; set => owner = value;
    }

    public void SetVerticalOffset(double offset)
    {
        offset = Math.Clamp(offset, 0, Math.Max(0, extent.Height - viewport.Height));
        if (offset == offsetY)
            return;
        offsetY = offset;
        InvalidateMeasure();
        owner?.InvalidateScrollInfo();
    }
    public void SetHorizontalOffset(double offset)
    {
    }
    public void LineUp() => SetVerticalOffset(offsetY - 48);
    public void LineDown() => SetVerticalOffset(offsetY + 48);
    public void PageUp() => SetVerticalOffset(offsetY - viewport.Height);
    public void PageDown() => SetVerticalOffset(offsetY + viewport.Height);
    public void MouseWheelUp() => SetVerticalOffset(offsetY - Math.Max(CellH * 0.75, 64));
    public void MouseWheelDown() => SetVerticalOffset(offsetY + Math.Max(CellH * 0.75, 64));
    public void LineLeft()
    {
    }
    public void LineRight()
    {
    }
    public void PageLeft()
    {
    }
    public void PageRight()
    {
    }
    public void MouseWheelLeft()
    {
    }
    public void MouseWheelRight()
    {
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        if (visual is UIElement element)
        {
            int i = InternalChildren.IndexOf(element);
            if (visual is GroupHeader header)
                Show(header.Section.Top, GroupMap.HeaderHeight);
            else if (i >= 0)
                BringIndexIntoView(ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0)));
        }
        return rectangle;
    }
}
