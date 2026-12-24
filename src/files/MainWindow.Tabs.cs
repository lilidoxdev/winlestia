// MainWindow : cycle de vie des onglets et affichage de l'onglet actif.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    // ---- tabs ------------------------------------------------------------------------------------------------

    TabView AddTab(string path)
    {
        if (tabs.Count >= MaxTabs && activeView != null)
        {
            Toast(L.T("tab.toomany"));
            return activeView;
        }
        var view = new TabView();
        view.Title = UI.Text("", M3.FontSmall, UI.White);
        view.Title.MaxWidth = 160;
        view.Title.TextTrimming = TextTrimming.CharacterEllipsis;
        view.Title.VerticalAlignment = VerticalAlignment.Center;
        var close = UI.Flat(UI.Glyph("", 10), 24, new CornerRadius(12));
        close.Width = 24;
        close.Margin = new Thickness(M3.Pad3, 0, 0, 0);
        Accessible(close, L.T("tab.close"));
        close.ToolTip = L.Tip("tab.close", "Ctrl+W");
        close.Click += (_, _) => CloseTab(view);
        var icon = UI.Symbol("", "", 16);
        icon.Foreground = UI.Accent;
        icon.Margin = new Thickness(0, 0, M3.Pad3, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        view.Icon = icon;
        row.Children.Add(icon);
        row.Children.Add(view.Title);
        row.Children.Add(close);
        view.Pill = new Border
        {
            Height = Metrics.TabHeight,
            CornerRadius = new CornerRadius(17),
            Padding = new Thickness(M3.Sp4, 0, M3.Pad1, 0),
            Child = row,
            Background = Brushes.Transparent,
            Margin = new Thickness(0, 0, M3.Pad1, 0),
            Cursor = Cursors.Hand
        };
        view.Pill.MouseEnter += (_, _) =>
        {
            view.Hot = true;
            Paint(view);
        };
        view.Pill.MouseLeave += (_, _) =>
        {
            view.Hot = false;
            Paint(view);
        };
        view.Pill.MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                Activate(view);
                dragTab = view;
                dragTabFrom = e.GetPosition(tabStrip);
                dragTabMoved = false;
            }
            else if (e.ChangedButton == MouseButton.Middle)
            {
                CloseTab(view);
                e.Handled = true;
            }
        };
        view.Pill.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            Dispatcher.BeginInvoke(() => ShowTabMenu(view), System.Windows.Threading.DispatcherPriority.Input);
        };
        Subscribe(view.Tab);
        tabs.Add(view);
        tabStrip.Children.Insert(tabStrip.Children.Count - 1, view.Pill);
        view.Start = path;          // le second volet, s'il est visible, montrera d'abord le même dossier
        Activate(view);
        view.Tab.Go(path);
        return view;
    }

    void CloseTab(TabView view, bool remember = true)
    {
        int index = tabs.IndexOf(view);
        if (index < 0)
            return;
        if (tabs.Count == 1)
        {
            Close();
            return;
        }
        if (view == activeView)
            filterTimer?.Stop();
        if (remember)
            closedTabs.Push(Snapshot(view));
        tabs.RemoveAt(index);
        tabStrip.Children.Remove(view.Pill);
        foreach (var tab in view.Folders)
            tab.Dispose();
        if (view == activeView)
            Activate(tabs[Math.Min(index, tabs.Count - 1)]);
        foreach (var tab in view.Folders)
            Saved.Remove(tab);
    }

    void Activate(TabView view)
    {
        var previous = activeView;
        if (previous != null && previous != view)
        {
            FlushFilter();
            foreach (var pane in panes)
                pane.Leave();       // non surveillé tant qu'inactif : resynchronisé au réaffichage
        }
        activeView = view;
        if (previous != null)
            Paint(previous);
        Paint(view);
        view.Pill.BringIntoView();
        crumbPath = "";
        RefreshShell(Active);
        LayoutPanes();
    }

    void Cycle(int step)
    {
        if (tabs.Count < 2)
            return;
        Activate(tabs[(tabs.IndexOf(activeView) + step + tabs.Count) % tabs.Count]);
    }

    void Paint(TabView view)
    {
        bool on = view == activeView;
        view.Pill.Background = view.Drop ? UI.T(M3Role.PrimaryContainer) : on ? UI.T(M3Role.PrimaryContainer) : view.Hot ? UI.Tint
            : Brushes.Transparent;
        view.Title.Foreground = view.Drop ? UI.T(M3Role.OnPrimaryContainer) : on ? UI.T(M3Role.OnPrimaryContainer) : UI.White;
    }

    void OnTabChanged(FolderTab tab)
    {
        var view = tabs.FirstOrDefault(v => v.Folders.Contains(tab));
        if (view == null)
            return;
        if (view == activeView && tab == Active)
            RefreshShell(tab);
        else if (view != activeView && tab == view.Active)
        {
            if (view.Title.Text != tab.Title)
                view.Title.Text = tab.Title;
            PaintIcon(view);
        }
        if (PaneOf(tab) is { Shown: true } pane)
            pane.Refresh();
    }

    // Les pages gardent dans l'onglet le pictogramme de la colonne latérale.
    static void PaintIcon(TabView view)
    {
        string at = view.Active.Location;
        var (symbol, glyph) = Places.IsHome(at) ? ("\ue88a", "\ue80f") : ThisPc.Is(at) ? ("\ue1db", "\ueda2")
            : Places.IsNetwork(at) || Places.IsServer(at) ? ("\ue80d", "\ue968") : ("\ue2c7", "\ue8b7");
        string text = M3.Symbols != null ? symbol : glyph;
        if (view.Icon.Text != text)
            view.Icon.Text = text;
    }

    // ---- vue de l'onglet actif ----

    void RefreshShell(FolderTab tab)
    {
        string title = tab.Title;
        if (activeView.Title.Text != title)
            activeView.Title.Text = title;
        PaintIcon(activeView);
        Title = L.T("app.title") + " - " + tab.Location;
        SetEnabled(back, tab.CanBack);
        SetEnabled(forward, tab.CanForward);
        SetEnabled(recent, tab.CanBack || tab.CanForward);
        SetEnabled(up, tab.Parent != null);
        if (crumbPath != tab.Location)
        {
            crumbPath = tab.Location;
            BuildCrumbs(tab.Location);
            UpdateSearchHint(tab.Location);
            sidebar.Highlight(tab.Location);
        }
        SyncFilterUi(tab);
    }

    static void SetEnabled(Button b, bool on)
    {
        if (b.IsEnabled != on)
            b.IsEnabled = on;
    }

}
