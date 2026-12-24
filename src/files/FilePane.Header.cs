// En-tête de la vue détails : tri, choix, ordre et largeur des colonnes ; celles qui ne tiennent pas dans le volet s'effacent.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

using PanneauxGlass;

namespace WinlestiaFiles;

internal sealed partial class FilePane
{
    readonly Dictionary<ColumnId, Border> headerCells = new();
    readonly StackPanel headerColumns = new() { Orientation = Orientation.Horizontal };
    readonly List<Border> headerLines = new();
    ColumnDefinition locColumn = null!;
    ColumnId? headerDrag;
    Point headerFrom;
    bool headerMoving;

    internal IReadOnlyDictionary<ColumnId, Border> HeaderCells => headerCells;

    static SortColumn SortOf(ColumnId id) => Enum.Parse<SortColumn>(id.ToString());

    FrameworkElement Header()
    {
        var grid = HeaderGrid = new Grid { Margin = new Thickness(Metrics.WindowPad, 4, 0, 4), Background = Brushes.Transparent };
        locColumn = new ColumnDefinition();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(locColumn);
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // correspond à la voie de défilement toujours visible
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Metrics.ScrollWidth) });
        var name = headerCells[ColumnId.Name] = HeaderCell(ColumnId.Name, ColumnDef.Of(ColumnId.Name).Label, false);
        grid.Children.Add(name);
        LocHeader = HeaderCell(null, L.T("col.location"), false);
        Grid.SetColumn(LocHeader, 1);
        grid.Children.Add(LocHeader);
        LocGrip = Grip(delta => Layout.Resize("loc", delta), () => { });
        foreach (var part in LocGrip)
        {
            Grid.SetColumn(part, 1);
            grid.Children.Add(part);
        }
        Grid.SetColumn(headerColumns, 2);
        grid.Children.Add(headerColumns);
        grid.MouseEnter += (_, _) => headerLines.ForEach(l => l.Opacity = 1);
        grid.MouseLeave += (_, _) => headerLines.ForEach(l => l.Opacity = 0);
        grid.SizeChanged += (_, e) => Layout.Fit(e.NewSize.Width);
        grid.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            var over = headerCells.FirstOrDefault(c => c.Value.IsMouseOver);
            Dispatcher.BeginInvoke(() => ShowColumnMenu(over.Value == null ? null : over.Key));
        };
        Layout.Changed += ApplyColumns;
        ApplyColumns();
        return new Border { Child = grid, BorderBrush = UI.Hairline, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    Border HeaderCell(ColumnId? column, string text, bool right)
    {
        var label = UI.Text(text, 13, UI.Label, true);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = right ? new Thickness(8, 0, 16, 0) : new Thickness(12, 0, 8, 0)
        };
        row.Children.Add(label);
        var cell = new Border
        {
            Child = row,
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(8),
            Cursor = column == null ? Cursors.Arrow : Cursors.Hand,
            ClipToBounds = true
        };
        if (column is not { } id)
            return cell;
        var chevron = UI.Glyph("", 10);
        chevron.Foreground = UI.Label;
        chevron.Margin = right ? new Thickness(0, 0, 8, 0) : new Thickness(8, 0, 0, 0);
        Chevrons[(int)SortOf(id)] = chevron;
        row.Children.Insert(right ? 0 : 1, chevron);     // à droite, le libellé reste aligné sur les valeurs
        cell.MouseEnter += (_, _) => cell.Background = UI.Tint;
        cell.MouseLeave += (_, _) => cell.Background = Brushes.Transparent;
        cell.MouseLeftButtonDown += (_, e) =>
        {
            headerDrag = id;
            headerFrom = e.GetPosition(headerColumns);
            headerMoving = false;
            cell.CaptureMouse();
        };
        cell.MouseMove += (_, e) =>
        {
            if (headerDrag != id || id == ColumnId.Name || headerMoving)
                return;
            if (Math.Abs(e.GetPosition(headerColumns).X - headerFrom.X) < 2 * SystemParameters.MinimumHorizontalDragDistance)
                return;
            headerMoving = true;
            cell.Cursor = Cursors.SizeAll;
        };
        cell.MouseLeftButtonUp += (_, e) =>
        {
            bool armed = headerDrag == id, moving = headerMoving;
            headerDrag = null;
            headerMoving = false;
            cell.Cursor = Cursors.Hand;
            cell.ReleaseMouseCapture();
            if (moving)
                DropColumn(id, e.GetPosition(headerColumns).X);
            else if (armed && cell.IsMouseOver)
                SortBy(id);
        };
        return cell;
    }

    internal void SortBy(ColumnId id)
    {
        var column = SortOf(id);
        shell.ApplySort(Current.Sort with
        {
            Column = column,
            Ascending = Current.Sort.Column != column || !Current.Sort.Ascending
        });
    }

    FrameworkElement[] Grip(Action<double> resize, Action done)
    {
        var line = new Border
        {
            Width = 1,
            Margin = new Thickness(0, 8, 0, 8),
            Background = UI.Hairline,
            Opacity = HeaderGrid.IsMouseOver ? 1 : 0,        // les séparateurs n'apparaissent qu'au survol de l'en-tête
            HorizontalAlignment = HorizontalAlignment.Left,
            IsHitTestVisible = false
        };
        var thumb = new Thumb
        {
            Width = 8,
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeWE,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(-4, 0, 0, 0),
            Opacity = 0
        };
        thumb.DragDelta += (_, e) => resize(-e.HorizontalChange);
        thumb.DragCompleted += (_, _) => done();
        headerLines.Add(line);
        return new FrameworkElement[] { line, thumb };
    }

    // Largeurs seules : l'en-tête garde ses cellules (un glissement est peut-être en cours). Autre liste de colonnes : tout est refait.
    void ApplyColumns()
    {
        var shown = Layout.Shown;
        List.SetValue(RowColumns.ShownProperty, shown);
        List.Resources["ColLocW"] = Layout.LocW;
        locColumn.Width = Layout.LocW;
        if (!headerColumns.Children.Cast<Grid>().Select(g => (ColumnId)g.Tag).SequenceEqual(shown.Select(c => c.Id)))
        {
            foreach (var id in headerCells.Keys.Where(k => k != ColumnId.Name).ToList())
            {
                headerCells.Remove(id);
                Chevrons[(int)SortOf(id)] = null;
            }
            headerColumns.Children.Clear();
            headerLines.RemoveAll(l => !LocGrip.Contains(l));
            foreach (var c in shown)
            {
                var def = ColumnDef.Of(c.Id);
                var host = new Grid { Tag = c.Id };
                host.Children.Add(headerCells[c.Id] = HeaderCell(c.Id, def.Label, def.Right));
                foreach (var part in Grip(delta => Layout.Resize(c.Id, delta), SaveColumns))
                    host.Children.Add(part);
                headerColumns.Children.Add(host);
            }
            PaintSort();
        }
        for (int i = 0; i < shown.Count; i++)
            ((Grid)headerColumns.Children[i]).Width = shown[i].Width;
    }

    // Lâcher : l'indice vise la liste complète, colonnes masquées par manque de place comprises.
    void DropColumn(ColumnId id, double x)
    {
        double at = 0;
        ColumnId? before = null;
        foreach (var c in Layout.Shown)
        {
            if (x < at + c.Width / 2)
            {
                before = c.Id;
                break;
            }
            at += c.Width;
        }
        if (before == id)
            return;
        var order = Layout.Set.Columns.Select(c => c.Id).Where(c => c != id).ToList();
        ChangeColumns(Layout.Set.Move(id, before is { } b ? order.IndexOf(b) : order.Count));
    }

    internal void ChangeColumns(ColumnSet set)
    {
        Layout.Use(set);
        SaveColumns();
    }

    void SaveColumns()
    {
        if (Tab is { } tab && tab.Location.Length > 0)
            ColumnCell.Store.Set(tab.Location, Layout.Set);
    }

    void PaintSort()
    {
        if (Tab is not { } tab)
            return;
        for (int i = 0; i < Chevrons.Length; i++)
        {
            if (Chevrons[i] is not { } chevron)
                continue;
            bool sorted = (int)tab.Sort.Column == i;
            chevron.Visibility = sorted ? Visibility.Visible : Visibility.Collapsed;
            if (sorted)
                chevron.Text = tab.Sort.Ascending ? "\uE70E" : "\uE70D";
        }
    }

    const uint MnColumn = 1, MnLeft = 30, MnRight = 31, MnEverywhere = 32, MnReset = 33;

    internal void ShowColumnMenu(ColumnId? over)
    {
        var set = Layout.Set;
        var items = ColumnDef.All.Select(c => (NativeMenu.Item?)new NativeMenu.Item(MnColumn + (uint)c.Id, c.Label, set.Has(c.Id),
            c.Id == ColumnId.Name)).ToList();
        int at = over is { } o ? set.Columns.ToList().FindIndex(c => c.Id == o) : -1;
        items.Add(null);
        if (at > 0)
        {
            string name = ColumnDef.Of(over!.Value).Label;
            items.Add(new(MnLeft, Words.Of($"Move “{name}” left", $"Déplacer « {name} » à gauche", $"Mover «{name}» a la izquierda",
                $"Сдвинуть «{name}» влево"), false, at == 1));
            items.Add(new(MnRight, Words.Of($"Move “{name}” right", $"Déplacer « {name} » à droite", $"Mover «{name}» a la derecha",
                $"Сдвинуть «{name}» вправо"), false, at == set.Columns.Count - 1));
            items.Add(null);
        }
        items.Add(new(MnEverywhere, Words.Of("Use these columns by default", "Utiliser ces colonnes par défaut",
            "Usar estas columnas de forma predeterminada", "Использовать эти столбцы по умолчанию")));
        items.Add(new(MnReset, Words.Of("Reset columns", "Rétablir les colonnes", "Restablecer columnas", "Сбросить столбцы")));
        ColumnCommand(NativeMenu.Show(shell.Hwnd, items.ToArray()), over);
    }

    internal void ColumnCommand(uint id, ColumnId? over)
    {
        var set = Layout.Set;
        int at = over is { } o ? set.Columns.ToList().FindIndex(c => c.Id == o) : -1;
        if (id is >= MnColumn and < MnLeft)
            ChangeColumns(set.Toggle((ColumnId)(id - MnColumn)));
        else if (id is MnLeft or MnRight && at > 0)
            ChangeColumns(set.Move(over!.Value, at + (id == MnLeft ? -1 : 1)));
        else if (id == MnEverywhere)
            ColumnCell.Store.SetDefault(set);
        else if (id == MnReset)
        {
            ColumnCell.Store.Reset(Current.Location);
            Layout.Use(ColumnCell.Store.Get(Current.Location));
        }
    }

    // Colonne Emplacement : uniquement quand les lignes affichées sont des résultats de recherche en sous-dossiers.
    internal void SyncLocationColumn(FolderTab tab)
    {
        bool on = tab.DeepActive || tab.Virtual == VirtualKind.Recycle;
        Layout.ShowLocation(on);
        var v = on ? Visibility.Visible : Visibility.Collapsed;
        if (LocHeader != null && LocHeader.Visibility != v)
            LocHeader.Visibility = v;
        foreach (var g in LocGrip)
            if (g.Visibility != v)
                g.Visibility = v;
    }
}
