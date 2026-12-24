// Double volet : deux cartes côte à côte, un séparateur déplaçable, un seul volet actif. Les commandes partagées agissent sur l'actif.
// Fenêtre étroite : l'actif seul reste visible ; l'autre n'est plus surveillé et se resynchronise à son retour.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    const int PaneCount = 2;
    readonly List<FilePane> panes = new();      // le second n'est construit qu'à sa première apparition
    internal FilePane ActivePane => panes[Math.Min(activeView?.Index ?? 0, panes.Count - 1)];
    internal bool IsActivePane(FilePane pane) => ReferenceEquals(pane, ActivePane);
    internal bool IsGone => closed;

    bool dual;
    bool wide;                                  // assez de place pour deux volets (connu à la première mise en page)
    internal bool Dual => dual;
    internal bool DualVisible => dual && wide;

    Border mainCard = null!, commandCard = null!;
    readonly Grid panesGrid = new();
    readonly Decorator panesHost = new();
    GridSplitter splitter = null!;

    IEnumerable<FolderTab> AllTabs => tabs.SelectMany(v => v.Folders);
    FilePane? PaneOf(FolderTab tab) => panes.FirstOrDefault(p => ReferenceEquals(p.Tab, tab));
    internal void OpenInNewTab(string path) => AddTab(path);

    static DependencyObject? ParentOf(DependencyObject d) => d is Visual or System.Windows.Media.Media3D.Visual3D
        ? VisualTreeHelper.GetParent(d) : d is ContentElement ce ? ContentOperations.GetParent(ce) : null;

    static FilePane? PaneOver(DependencyObject? d)
    {
        for (; d != null; d = ParentOf(d))
            if (d is FilePane pane)
                return pane;
        return null;
    }

    // ---- construction ----------------------------------------------------------------------------------------

    // Séparateur commun aux deux volets et à l'aperçu : une poignée courte, à l'accent quand on la tient ou qu'elle a le focus.
    static GridSplitter Splitter(string name)
    {
        var grip = new FrameworkElementFactory(typeof(Border));
        grip.SetValue(FrameworkElement.WidthProperty, 3.0);
        grip.SetValue(FrameworkElement.HeightProperty, Metrics.PaneGrip);
        grip.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        grip.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        grip.SetValue(Border.CornerRadiusProperty, new CornerRadius(1.5));
        grip.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        var hit = new FrameworkElementFactory(typeof(Border));
        hit.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        hit.AppendChild(grip);
        var splitter = new GridSplitter
        {
            Template = new ControlTemplate(typeof(GridSplitter)) { VisualTree = hit },
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            ResizeDirection = GridResizeDirection.Columns,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            KeyboardIncrement = 24,
            FocusVisualStyle = null,
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetName(splitter, name);
        void Paint() => splitter.BorderBrush = splitter.IsKeyboardFocused || splitter.IsDragging ? UI.Accent
            : splitter.IsMouseOver ? UI.T(M3Role.Outline) : UI.T(M3Role.OutlineVariant, 120);
        splitter.MouseEnter += (_, _) => Paint();
        splitter.MouseLeave += (_, _) => Paint();
        splitter.IsKeyboardFocusedChanged += (_, _) => Paint();
        splitter.DragCompleted += (_, _) => Paint();
        Paint();
        return splitter;
    }

    void PaneGrid()
    {
        for (int i = 0; i < 3; i++)
            panesGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(i == 0 ? 1 : 0, i == 0 ? GridUnitType.Star
                : GridUnitType.Pixel)
            });
        splitter = Splitter(L.T("pane.splitter"));
        splitter.DragCompleted += (_, _) => SaveRatio();
        splitter.KeyUp += (_, e) => { if (e.Key is Key.Left or Key.Right) SaveRatio(); };
        splitter.MouseDoubleClick += (_, _) => { FilesSettings.SaveDual(dual, null); FitColumns(); };
        Grid.SetColumn(splitter, 1);
        panesGrid.Children.Add(splitter);
        // Mesuré sur l'hôte : les largeurs minimales des colonnes retiendraient panesGrid au-dessus du seuil.
        panesHost.Child = panesGrid;
        panesHost.SizeChanged += (_, e) => SetWide(e.NewSize.Width >= 2 * Metrics.PaneMin + Metrics.Gap);
    }

    void BuildPane(FilePane pane)
    {
        pane.Build(pane.Index == 0 ? ViewZoom.Parse(FilesSettings.InitialView()) : panes[0].View);
        Grid.SetColumn(pane, pane.Index * 2);
        panesGrid.Children.Add(pane);
    }

    // ---- disposition -----------------------------------------------------------------------------------------

    internal void SetWide(bool value)
    {
        if (wide == value)
            return;
        wide = value;
        if (dual)
            LayoutPanes();
    }

    void SaveRatio()
    {
        double a = panesGrid.ColumnDefinitions[0].ActualWidth, b = panesGrid.ColumnDefinitions[2].ActualWidth;
        if (DualVisible && a + b > 0)
            FilesSettings.SaveDual(dual, Math.Round(a / (a + b), 3));
    }

    void FitColumns()
    {
        var c = panesGrid.ColumnDefinitions;
        bool both = DualVisible;
        double ratio = Math.Clamp(FilesSettings.Data.DualRatio ?? 0.5, 0.1, 0.9);
        for (int i = 0; i < PaneCount; i++)
        {
            bool shown = i < panes.Count && panes[i].Shown;
            c[i * 2].MinWidth = both ? Metrics.PaneMin : 0;
            c[i * 2].Width = !shown ? new GridLength(0) : new GridLength(both ? (i == 0 ? ratio : 1 - ratio) : 1, GridUnitType.Star);
        }
        c[1].Width = new GridLength(both ? Metrics.Gap : 0);
        splitter.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
    }

    // Seul endroit qui montre ou masque un volet. Un volet masqué rend son onglet : ni surveillance, ni liste, ni rappel en attente.
    void LayoutPanes()
    {
        if (DualVisible || activeView?.Index == 1)
            while (panes.Count < PaneCount)
            {
                panes.Add(new FilePane(this, panes.Count));
                BuildPane(panes[^1]);
            }
        foreach (var pane in panes)
        {
            pane.Shown = DualVisible || IsActivePane(pane);
            pane.Visibility = pane.Shown ? Visibility.Visible : Visibility.Collapsed;
            if (!pane.Shown && pane.Tab != null)
            {
                pane.Leave();
                pane.Release();
            }
        }
        FitColumns();
        PaintPanes();
        if (activeView == null)
            return;
        foreach (var pane in panes)
            if (pane.Shown)
            {
                var tab = pane.Index == 1 ? SecondOf(activeView) : activeView.Tab;
                if (!ReferenceEquals(tab, pane.Tab))
                    pane.Enter(tab);
            }
    }

    FolderTab SecondOf(TabView view, string? path = null)
    {
        if (view.Second != null)
            return view.Second;
        view.Second = new FolderTab();
        Subscribe(view.Second);
        path ??= view.Tab.Location.Length > 0 ? view.Tab.Location : view.Start;
        if (path.Length > 0)
            view.Second.Go(path);
        return view.Second;
    }

    void PaintPanes()
    {
        if (mainCard == null)
            return;
        bool both = DualVisible;
        void Card(Border b, bool on)
        {
            b.Background = on ? GlassSurface.Panel : Brushes.Transparent;
            b.BorderBrush = GlassSurface.Edge;
            b.BorderThickness = new Thickness(on ? 1 : 0);
        }
        Card(mainCard, !both);
        Card(commandCard, both);
        commandCard.Margin = new Thickness(0, 0, 0, both ? Metrics.Gap : 0);
        if (preview?.Content is Border aside)
            (aside.Background, aside.BorderBrush) = (GlassSurface.Panel, GlassSurface.Edge);
        var target = dndSpot is { Pane: { } over, Item: null } ? over : null;
        foreach (var pane in panes)
            pane.PaintFrame(both, IsActivePane(pane), ReferenceEquals(target, pane));
    }

    // ---- volet actif -----------------------------------------------------------------------------------------

    internal void SelectPane(FilePane pane)
    {
        if (activeView == null || pane.Index == activeView.Index || !panes.Contains(pane) || !dual)
            return;
        SelectPane(pane.Index);
    }

    void SelectPane(int index)
    {
        FlushFilter();
        _ = CommitRename(); // comme un clic ailleurs dans la même liste ; un nom refusé est abandonné
        CancelRename();
        ActivePane.ClickArm++;
        SecondOf(activeView);
        activeView.Index = index;
        LayoutPanes();
        ShellFollows();
    }

    // Titre, adresse, recherche et commandes suivent le volet actif.
    void ShellFollows()
    {
        crumbPath = "";
        RefreshShell(Active);
        foreach (var pane in panes)
            if (pane.Shown)
                pane.UpdateStatus();
    }

    internal void SwitchPane()
    {
        if (!dual || activeView == null)
            return;
        SelectPane(1 - activeView.Index);
        ActivePane.FocusList();
    }

    internal void ToggleDual() => SetDual(!dual);

    internal void SetDual(bool on)
    {
        if (dual == on)
            return;
        FlushFilter();
        CancelRename();
        bool focus = panes.Any(p => p.IsKeyboardFocusWithin);
        if (!on)
            FoldTabs();
        dual = on;
        FilesSettings.SaveDual(on, FilesSettings.Data.DualRatio);
        FitPreview();
        LayoutPanes();
        if (activeView != null)
            ShellFollows();
        if (focus)
            ActivePane.FocusList();
    }

    // Retour à un volet : le dossier actif de chaque onglet passe dans le premier volet, l'autre l'attend pour le prochain F6.
    void FoldTabs()
    {
        if (activeView is { Index: 1 })
        {
            var mode = ActivePane.View;
            foreach (var pane in panes)
            {
                pane.Leave();
                pane.Release();
            }
            panes[0].SetView(mode, false);
        }
        foreach (var view in tabs)
            if (view is { Index: 1, Second: { } second })
            {
                (view.Tab, view.Second) = (second, view.Tab);
                view.Index = 0;
            }
    }

    // ---- vers l'autre volet ----------------------------------------------------------------------------------

    FolderTab? OtherTab => dual && activeView is { Second: { } second } ? (activeView.Index == 1 ? activeView.Tab : second) : null;
    bool CanSend => OtherTab is { } other && !InVirtual && SelCount > 0 && other.Location.Length > 0 && !Places.IsPage(other.Location);

    internal void OpenInOther(string path)
    {
        if (activeView == null)
            return;
        if (activeView.Second == null)
            SecondOf(activeView, path);
        else
            (activeView.Index == 1 ? activeView.Tab : activeView.Second).Go(path);
        SetDual(true);
        if (!wide)
            SwitchPane();       // un seul volet visible : on montre celui qu'on vient d'ouvrir
    }

    // Source et destination sont figées ici : changer de volet pendant la copie n'y change rien.
    internal async Task<OpResult?> SendToOtherAsync(bool move, PaneTarget? at = null)
    {
        at ??= Target();
        var other = activeView is { Second: { } second } view ? (ReferenceEquals(at.Tab, second) ? view.Tab : second) : null;
        if (!dual || other == null || at.Selection.Count == 0)
            return null;
        if (at.Tab.Virtual != VirtualKind.None && RefuseVirtual())
            return null;
        string dest = other.Location;
        if (dest.Length == 0 || Places.IsPage(dest) || VirtualFolders.IsRecycle(dest) || ArchivePath.TrySplit(dest, out _, out _))
        {
            Toast(L.T("pane.nofolder"));
            return null;
        }
        if (move && string.Equals(Norm(dest), Norm(at.Folder), StringComparison.OrdinalIgnoreCase))
        {
            Toast(L.T("pane.same"));
            return null;
        }
        var to = new PaneTarget(PaneOf(other) ?? at.Pane, other, dest, Array.Empty<FileItem>());
        var watch = WatchSet();
        var result = await FileOps.Copy(Hwnd, at.Selection.Select(i => i.FullPath).ToList(), dest, move, watch);
        journal.Record(result);
        ApplyResult(result, true, to);
        return result;
    }
}
