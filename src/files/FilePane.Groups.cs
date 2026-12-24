// Groupes du volet : plan des en-têtes, repli, clavier. Rien de replié ne reste sélectionné, quel que soit le chemin de la sélection.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WinlestiaFiles;

internal sealed partial class FilePane
{
    readonly GroupMap map = new();
    bool tiled;
    int groupAnchor = -1;

    // Défilement en pixels (tuiles, ou Détails groupés) plutôt qu'en lignes.
    bool Pixels => tiled;

    internal GroupMap Map
    {
        get
        {
            map.Ensure();
            map.Layout(Cols(), Cell.H);
            return map;
        }
    }

    void WireGroups()
    {
        map.Refresh = () => map.Build(Tab is { Arranged: true } t ? t.Items : Array.Empty<FileItem>(), Tab?.Group.By ?? GroupBy.None,
            Tab?.ArrangedAt ?? default, L.Culture.DateTimeFormat.FirstDayOfWeek, Tab?.Collapsed ?? new HashSet<string>());
        map.Toggled = s => SetCollapsed(new[] { s }, !s.Collapsed);
        ((INotifyCollectionChanged)List.Items).CollectionChanged += (_, _) => map.Dirty = true;
        List.PreviewKeyDown += GroupKeys;
        List.SelectionChanged += (_, _) =>
        {
            if (List.SelectedItems.Count == 1)
                groupAnchor = List.SelectedIndex;
        };
    }

    // Le panneau change quand Détails passe de « sans groupe » à « groupé ».
    internal void SyncGroups()
    {
        if (tiled != (GridMode || Tab is { Group.By: not GroupBy.None }))
            ApplyPanel();
    }

    TilePanel? Tiles()
    {
        TilePanel? Seek(DependencyObject d)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var child = VisualTreeHelper.GetChild(d, i);
                if (child is TilePanel panel)
                    return panel;
                if (child is not ListBoxItem && Seek(child) is { } found)
                    return found;
            }
            return null;
        }
        return Seek(List);
    }

    internal void SetCollapsed(IEnumerable<GroupSection> groups, bool collapsed)
    {
        if (Tab is not { } tab)
            return;
        var changed = groups.Where(s => s.Collapsed != collapsed).ToList();
        if (Renaming != null)
            CancelRename();
        bool inside = List.IsKeyboardFocusWithin && Keyboard.FocusedElement is ListBoxItem;
        foreach (var s in changed)
            if (collapsed)
                tab.Collapsed.Add(s.Key.Key);
            else
                tab.Collapsed.Remove(s.Key.Key);
        map.Dirty = true;
        DropHidden();
        Tiles()?.InvalidateMeasure();
        List.UpdateLayout();
        // La ligne qui avait le focus a disparu : il va à l'en-tête, pas dans le vide.
        if (inside && Keyboard.FocusedElement is not ListBoxItem && changed.Count > 0)
            FocusHeader(changed[0].Key.Key);
        UpdateStatus();
    }

    internal void CollapseAll(bool collapsed) => SetCollapsed(Map.Sections.ToList(), collapsed);

    // Retire de la sélection ce que cache un groupe replié. Vrai : la sélection a changé (l'appelant sera rappelé).
    bool DropHidden()
    {
        if (!Map.AnyHidden)
            return false;
        var shown = List.SelectedItems.Cast<FileItem>().Where(i => !map.Hidden(i)).ToList();
        if (shown.Count == List.SelectedItems.Count)
            return false;
        List.Select(shown);
        return true;
    }

    internal void SelectAll()
    {
        if (Map.AnyHidden)
            List.Select(List.Items.Cast<FileItem>().Where(i => !map.Hidden(i)).ToList());
        else
            List.SelectAll();
    }

    // Une opération va montrer ces éléments : leurs groupes s'ouvrent.
    internal void Unfold(IEnumerable<FileItem> items)
    {
        if (!Map.AnyHidden || Tab is not { } tab)
            return;
        var open = items.Where(map.Hidden).Select(i => map.Of(tab.Items.IndexOf(i))).OfType<GroupSection>().Distinct().ToList();
        if (open.Count > 0)
            SetCollapsed(open, false);
    }

    void FocusHeader(string key)
    {
        if (Map.Sections.FirstOrDefault(s => s.Key.Key == key) is not { } section || Tiles() is not { } panel)
            return;
        panel.Show(section.Top, GroupMap.HeaderHeight);
        List.UpdateLayout();
        panel.HeaderOf(section)?.Focus();
    }

    void GroupKeys(object sender, KeyEventArgs e)
    {
        var mod = Keyboard.Modifiers;
        if (!Map.On || Renaming != null || mod is not (ModifierKeys.None or ModifierKeys.Shift))
            return;
        if (e.OriginalSource is GroupHeader header)
            HeaderKey(header.Section, e);
        else
        {
            GroupMove? move = e.Key switch
            {
                Key.Up => GroupMove.Up,
                Key.Down => GroupMove.Down,
                Key.Left when GridMode => GroupMove.Left,
                Key.Right when GridMode => GroupMove.Right,
                Key.PageUp => GroupMove.PageUp,
                Key.PageDown => GroupMove.PageDown,
                Key.Home => GroupMove.Home,
                Key.End => GroupMove.End,
                _ => null
            };
            if (move is { } m)
                e.Handled = GroupStep(m, mod == ModifierKeys.Shift);
        }
    }

    internal bool GroupStep(GroupMove move, bool extend)
    {
        int from = Keyboard.FocusedElement is ListBoxItem { DataContext: FileItem focused } row && List.IsAncestorOf(row)
            ? List.Items.IndexOf(focused) : List.SelectedIndex;
        if (from < 0)
        {
            int first = Map.Move(0, GroupMove.Home, 0, false).Index;
            if (first >= 0 && !Map.Of(first)!.Collapsed)
                GoTo(first, false);
            else if (Map.Sections.Count > 0)
                FocusHeader(Map.Sections[0].Key.Key);
            return true;
        }
        var (index, header) = Map.Move(from, move, ListScroller()?.ViewportHeight ?? Cell.H, !extend);
        if (header != null)
            FocusHeader(header.Key.Key);
        else if (index >= 0)
            GoTo(index, extend);
        return true;
    }

    void HeaderKey(GroupSection section, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left:
            case Key.Right:
                string key = section.Key.Key;
                if (section.Collapsed != (e.Key == Key.Left))
                {
                    SetCollapsed(new[] { section }, e.Key == Key.Left);
                    FocusHeader(key);
                }
                break;
            case Key.Up:
            case Key.Down:
                var (index, header) = Map.FromHeader(section, e.Key == Key.Down);
                if (header != null)
                    FocusHeader(header.Key.Key);
                else
                    GoTo(index, false);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    void GoTo(int index, bool extend)
    {
        if (index < 0 || index >= List.Items.Count)
            return;
        int anchor = extend && groupAnchor >= 0 && groupAnchor < List.Items.Count ? groupAnchor : index;
        var range = new List<FileItem>();
        for (int i = Math.Min(anchor, index); i <= Math.Max(anchor, index); i++)
            if (List.Items[i] is FileItem item && !map.Hidden(item))
                range.Add(item);
        List.Select(range);
        groupAnchor = anchor;
        List.ScrollIntoView(List.Items[index]);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem)?.Focus();
    }
}
