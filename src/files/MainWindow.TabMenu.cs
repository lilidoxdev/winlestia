// Onglets : menu, duplication, réouverture (ClosedTabs), réordonnancement à la souris ou au clavier, détachement en nouvelle fenêtre.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    // Commun à toutes les fenêtres : fermer une fenêtre ne perd pas la pile.
    static readonly ClosedTabs closedTabs = new();
    const uint TabNew = 1, TabDuplicate = 2, TabDetach = 3, TabReopen = 4, TabClose = 5, TabCloseOthers = 6, TabCloseRight = 7, TabLeft = 8,
        TabRight = 9, TabRecent = 20;
    const int RecentTabs = 10;

    ClosedTab Snapshot(TabView view) => new(view.Active.Location, view.Active.Trail, view.Active.TrailIndex, tabs.IndexOf(view));

    void ReopenTab(int recent = 0)
    {
        if (tabs.Count >= MaxTabs)
        {
            Toast(L.T("tab.toomany"));
            return;
        }
        if (closedTabs.Take(recent) is { } tab)
            Place(tab, tab.Slot(tabs.Count));
        else
            Toast(L.T("tab.noclosed"));
    }

    TabView Place(ClosedTab tab, int at)
    {
        var view = AddTab(tab.Path);
        view.Tab.Restore(tab.History, tab.Index);
        MoveTab(view, at);
        return view;
    }

    void DuplicateTab(TabView view)
    {
        if (tabs.Count < MaxTabs)
            Place(Snapshot(view), tabs.IndexOf(view) + 1);
        else
            Toast(L.T("tab.toomany"));
    }

    // L'onglet part avec son historique ; le dernier onglet d'une fenêtre reste où il est.
    MainWindow? DetachTab(TabView view, MainWindow? into = null)
    {
        if (tabs.Count < 2 || !tabs.Contains(view) || into == this || into is { closed: true } || into?.tabs.Count >= MaxTabs)
            return null;
        var state = Snapshot(view);
        var target = into ?? OpenWindow(state.Path, state);
        if (target == null)
            return null;
        if (into != null)
        {
            into.Place(state, into.tabs.Count);
            into.Activate();
        }
        CloseTab(view, false);
        return target;
    }

    void MoveTab(TabView view, int to)
    {
        int from = tabs.IndexOf(view);
        to = Math.Clamp(to, 0, tabs.Count - 1);
        if (from < 0 || from == to)
            return;
        tabs.RemoveAt(from);
        tabs.Insert(to, view);
        tabStrip.Children.Remove(view.Pill);
        tabStrip.Children.Insert(to, view.Pill);
        view.Pill.BringIntoView();
    }

    void ShowTabMenu(TabView view)
    {
        int at = tabs.IndexOf(view);
        if (at < 0)
            return;
        var recent = closedTabs.Items.Take(RecentTabs).ToList();
        uint id = NativeMenu.Show(Hwnd, new NativeMenu.Item?[]
        {
            new(TabNew, L.M("tab.new", "Ctrl+T")), new(TabDuplicate, L.T("tab.duplicate")),
            new(TabDetach, L.T("tab.detach"), false, tabs.Count < 2), null,
            new(TabLeft, L.M("tab.left", "Ctrl+Shift+PgUp"), false, at == 0),
            new(TabRight, L.M("tab.right", "Ctrl+Shift+PgDn"), false, at == tabs.Count - 1), null,
            new(TabReopen, L.M("tab.reopen", "Ctrl+Shift+T"), false, recent.Count == 0),
            new(0, L.T("tab.recent"), false, recent.Count == 0,
                recent.Select((t, i) => (NativeMenu.Item?)new NativeMenu.Item(TabRecent + (uint)i, Places.Label(t.Path))).ToArray()),
            null, new(TabClose, L.M("tab.close", "Ctrl+W")), new(TabCloseOthers, L.T("tab.closeothers"), false, tabs.Count < 2),
            new(TabCloseRight, L.T("tab.closeright"), false, at == tabs.Count - 1)
        }, tabIcons);
        if (closed || !tabs.Contains(view))
            return;
        switch (id)
        {
            case TabNew:
                AddTab(view.Active.Location);
                break;
            case TabDuplicate:
                DuplicateTab(view);
                break;
            case TabDetach:
                DetachTab(view);
                break;
            case TabLeft:
                MoveTab(view, at - 1);
                break;
            case TabRight:
                MoveTab(view, at + 1);
                break;
            case TabReopen:
                ReopenTab();
                break;
            case TabClose:
                CloseTab(view);
                break;
            case TabCloseOthers:
                CloseTabs(tabs.Where(v => v != view));
                break;
            case TabCloseRight:
                CloseTabs(tabs.Skip(at + 1));
                break;
            case >= TabRecent when id - TabRecent < recent.Count:
                ReopenTab((int)(id - TabRecent));
                break;
        }
    }

    void CloseTabs(IEnumerable<TabView> views)
    {
        foreach (var view in views.Reverse().ToList())
            CloseTab(view);
    }

    // ---- glisser un onglet -----------------------------------------------------------------------------------

    TabView? dragTab;
    Point dragTabFrom;
    bool dragTabMoved;

    // La capture est prise par la bande : déplacer la pastille dans l'arbre visuel la perdrait.
    void WireTabDrag()
    {
        tabStrip.MouseMove += (_, e) =>
        {
            if (dragTab == null)
                return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndTabDrag();
                return;
            }
            var p = e.GetPosition(tabStrip);
            if (!dragTabMoved)
            {
                if (Math.Abs(p.X - dragTabFrom.X) < SystemParameters.MinimumHorizontalDragDistance
                    && Math.Abs(p.Y - dragTabFrom.Y) < SystemParameters.MinimumVerticalDragDistance)
                    return;
                dragTabMoved = true;
                tabStrip.CaptureMouse();
            }
            Mouse.OverrideCursor = Outside(e) && tabs.Count > 1 ? Cursors.SizeAll : null;
            if (!Outside(e))
                MoveTab(dragTab, SlotAt(p.X, dragTab));
        };
        tabStrip.PreviewMouseLeftButtonUp += (_, e) =>
        {
            var view = dragTab;
            bool leave = view != null && dragTabMoved && Outside(e);
            var screen = leave ? PointToScreen(e.GetPosition(this)) : default;
            EndTabDrag();
            if (leave)
                DetachTab(view!, WindowUnder(screen));
        };
        tabStrip.LostMouseCapture += (_, _) => EndTabDrag();
    }

    bool Outside(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        return p.X < 0 || p.Y < 0 || p.X > ActualWidth || p.Y > ActualHeight;
    }

    void EndTabDrag()
    {
        if (dragTab == null)
            return;
        dragTab = null;
        dragTabMoved = false;
        Mouse.OverrideCursor = null;
        if (tabStrip.IsMouseCaptured)
            tabStrip.ReleaseMouseCapture();
    }

    // Place d'un onglet lâché à cette abscisse : on compte les autres onglets dont le milieu est à gauche.
    int SlotAt(double x, TabView moving) => tabs.Count(v => v != moving
        && v.Pill.TranslatePoint(new Point(v.Pill.ActualWidth / 2, 0), tabStrip).X < x);
}
