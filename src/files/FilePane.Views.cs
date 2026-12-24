// Vue du volet (liste, détails, icônes) et cases à cocher : propres à chaque volet, y compris les ressources Check*.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

internal sealed partial class FilePane
{
    internal bool GridMode => View != ViewMode.Details;

    // Taille de cellule des vues en tuiles (Détails : seule la hauteur de ligne compte).
    internal (double W, double H) Cell => ViewStyles.Cell(View, IconSize);

    // Vue mémorisée du dossier montré.
    internal void ApplyLook()
    {
        if (Tab is { } tab)
            SetView(tab.Look.View, false, tab.Look.Icon);
        SyncGroups();
    }

    // Un cran de molette (Ctrl) : icônes plus grandes ou plus petites, puis les autres vues.
    internal void Zoom(int by)
    {
        var (mode, icon) = ViewZoom.Step(View, IconSize, by);
        SetView(mode, true, icon);
    }

    internal void SetView(ViewMode mode, bool save = true, int icon = 0)
    {
        icon = ViewZoom.Icon(mode, icon);
        if (Tab is { } shown)
        {
            shown.Look = (mode, icon);
            if (save)
                MainWindow.RememberView(shown);
        }
        if (View == mode && IconSize == icon)
            return;
        if (Renaming != null)
            CancelRename();
        var top = Tab != null && Map is { On: false } ? FirstShown() : null;
        View = mode;
        IconSize = icon;
        bool details = mode == ViewMode.Details;
        HeaderRow.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
        ListHost.RowDefinitions[0].Height = details ? new GridLength(Metrics.HeaderHeight) : new GridLength(0);
        ApplyPanel();
        string? known = mode switch
        {
            ViewMode.Large when icon == ViewZoom.Large => "Tile",
            ViewMode.Medium when icon == ViewZoom.Medium => "Medium",
            ViewMode.List => "List",
            ViewMode.Details => "Row",
            _ => null
        };
        var look = known == null ? ViewStyles.Of(mode, icon, shell.Resources) : null;
        List.ItemTemplate = look?.Template ?? (DataTemplate)shell.Resources[known + "Template"];
        List.ItemContainerStyle = look?.Style ?? (Style)shell.Resources[known + (known == "List" ? "ItemStyle" : "Style")];
        ApplyCheckBoxes();
        PaintViewButtons();
        // Ce qu'on regardait reste en haut de la liste.
        if (top != null)
            Dispatcher.BeginInvoke(() => { if (List.Items.Contains(top)) List.ScrollIntoView(top); }, DispatcherPriority.Loaded);
    }

    FileItem? FirstShown()
    {
        if (List.SelectedItem is FileItem chosen)
            return chosen;
        if (ListScroller() is not { VerticalOffset: > 0 } sv)
            return null;
        int at = Pixels ? (int)(sv.VerticalOffset / Cell.H) * Cols() : (int)sv.VerticalOffset;
        return at < List.Items.Count ? List.Items[at] as FileItem : null;
    }

    internal void ApplyPanel()
    {
        tiled = GridMode || Tab is { Group.By: not GroupBy.None };
        if (!tiled)
        {
            List.ClearValue(ItemsControl.ItemsPanelProperty);
            return;
        }
        var panel = new FrameworkElementFactory(typeof(TilePanel));
        panel.SetValue(TilePanel.CellWProperty, GridMode && View != ViewMode.Content ? Cell.W : 0.0);
        panel.SetValue(TilePanel.CellHProperty, Cell.H);
        panel.SetValue(TilePanel.MapProperty, map);
        List.ItemsPanel = new ItemsPanelTemplate(panel);
    }

    internal void ApplyCheckBoxes()
    {
        bool on = FilesSettings.Data.CheckBoxes;
        Visibility When(bool shown) => on && shown ? Visibility.Visible : Visibility.Collapsed;
        Resources["CheckRow"] = When(View == ViewMode.Details);
        Resources["CheckList"] = When(View == ViewMode.List);
        Resources["CheckTile"] = When(View is not (ViewMode.Details or ViewMode.List));
        if (HeaderGrid != null)
            HeaderGrid.Margin = new Thickness(Metrics.WindowPad + (on ? MainWindow.CheckWidth : 0), 4, 0, 4);
    }

    readonly Button[] viewButtons = new Button[4];

    // Quatre boutons visibles dans la ligne d'état (sans voler le focus : les raccourcis continuent de marcher après un clic).
    FrameworkElement ViewBar()
    {
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, M3.Sp2, 0)
        };
        (ViewMode Mode, string Glyph, string Tip)[] defs = {
            (ViewMode.List, "\uE8FD", L.Tip("view.list", "Ctrl+Shift+5")), (ViewMode.Details, "\uE9D5",
                L.Tip("view.details", "Ctrl+Shift+6")),
            (ViewMode.Medium, "\uF0E2", L.Tip("view.medium", "Ctrl+Shift+3")), (ViewMode.Large, "\uE91B",
            L.Tip("view.large", "Ctrl+Shift+2")) };
        foreach (var d in defs)
        {
            var b = UI.Flat(UI.Glyph(d.Glyph, 14), Metrics.QuickHeight, new CornerRadius(14));
            b.Width = 32;
            System.Windows.Automation.AutomationProperties.SetName(b, d.Tip);
            b.ToolTip = d.Tip;
            b.Focusable = false;
            b.Padding = new Thickness(0);
            var mode = d.Mode;
            b.Click += (_, _) => SetView(mode);
            viewButtons[(int)mode] = b;
            bar.Children.Add(b);
        }
        PaintViewButtons();
        return bar;
    }

    void PaintViewButtons()
    {
        for (int i = 0; i < viewButtons.Length; i++)
        {
            if (viewButtons[i] is not { } b)
                continue;
            bool on = i == (int)View;
            if (b.Content is TextBlock glyph)
                glyph.Foreground = on ? UI.Accent : UI.Label;
            b.Background = on ? UI.T(M3Role.PrimaryContainer, 90) : Brushes.Transparent;
        }
    }
}
