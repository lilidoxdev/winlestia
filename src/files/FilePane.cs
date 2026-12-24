// Un volet : la liste, son en-tête, ses vues et tout l'état d'interaction qui ne doit pas être partagé entre deux volets.
// La coque (MainWindow) garde onglets, adresse, recherche, commandes et colonne latérale, et agit sur ActivePane.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

internal sealed class PaneTarget : OpTarget<FilePane, FolderTab, FileItem>
{
    internal PaneTarget(FilePane pane, FolderTab tab, string folder, IEnumerable<FileItem> selection)
        : base(pane, tab, folder, selection) { }
}

internal sealed partial class FilePane : UserControl
{
    // ---- liste, en-tête, états vides ----
    internal readonly BulkListBox List = new();
    // sensible partout (dépôt, clic droit) ; liste, page « Ce PC » ou état vide
    internal readonly Border Host = new() { Background = Brushes.Transparent };
    internal readonly TextBlock Status = UI.Text("", M3.FontSmall, UI.Label);
    internal readonly TextBlock?[] Chevrons = new TextBlock?[Enum.GetValues<SortColumn>().Length];
    internal Grid ListHost = null!, HeaderGrid = null!;
    internal FrameworkElement HeaderRow = null!;
    internal FrameworkElement? LocHeader;
    internal FrameworkElement[] LocGrip = Array.Empty<FrameworkElement>();
    internal ViewMode View = ViewMode.Details;
    internal int IconSize;
    internal string ShownKey = "";

    // Onglet (dossier, éléments, tri, filtre) montré par ce volet.
    internal FolderTab? Tab;
    internal string ShownFolder = "";

    // ---- accroches (PreviewPane, Grouping, ColumnSet) ----
    internal event Action<FilePane>? SelectionChanged;
    internal event Action<FilePane>? FolderChanged;
    internal ColumnSet Columns => Layout.Set;

    internal IReadOnlyList<FileItem> Selection() => List.SelectedItems.Cast<FileItem>().Where(i => !Map.Hidden(i)).ToArray();

    internal void Show(FolderTab tab)
    {
        Tab = tab;
        List.ItemsSource = tab.Items;
        map.Dirty = true;
        SyncGroups();
    }

    internal void NoteFolder(string location)
    {
        if (ShownFolder == location)
            return;
        ShownFolder = location;
        typing.Reset();
        Layout.Use(ColumnCell.Store.Get(location));
        FolderChanged?.Invoke(this);
    }

    // Choix de colonnes du dossier montré : appliqué et mémorisé.
    internal void SetColumns(ColumnSet set) => ChangeColumns(set);

    // ---- sélection ----
    internal void InvertSelection()
    {
        if (Renaming == null)
            List.Select(PaneActions.Invert(List.Items.Cast<FileItem>().Where(i => !Map.Hidden(i)), Selection()));
    }

    // ---- surveillance du dossier (une par volet) ----
    internal readonly WatchSlot Watch = new(Unregister);
    internal readonly HashSet<string> Changed = new(StringComparer.OrdinalIgnoreCase);
    internal bool ChangedFull;
    internal DispatcherTimer? Burst;

    internal void StopWatch()
    {
        Watch.Stop();
        DropPending();
    }

    // Changements reçus pour le dossier quitté.
    internal void DropPending()
    {
        Burst?.Stop();
        Changed.Clear();
        ChangedFull = false;
    }

    // ---- renommage et clic ----
    internal readonly TextBox RenameBox = new();
    internal readonly TextBlock RenameError = UI.Text("", M3.FontSmall, UI.T(M3Role.Error));
    internal readonly StackPanel RenamePanel = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        Visibility = Visibility.Collapsed
    };
    internal FileItem? Renaming;
    internal int ClickArm;
    internal (FileItem item, bool alone, bool onName)? Pressed;

    // ---- rectangle de sélection et glisser ----
    internal Border? RubberBox;
    internal bool Rubbing, RubberMoved, RubberAdd;
    internal HashSet<FileItem> RubberBase = new();
    internal List<FileItem> RubberSet = new();
    internal FileItem? DragItem, SwallowedPress;
    internal Point DragFrom;

    // ---- page « Ce PC » ----
    internal ScrollViewer? ThisPcPage;
    internal WrapPanel? ThisPcWrap;
    internal int ThisPcGeneration;

    // ---- cadre et ligne d'état ----
    readonly MainWindow shell;
    internal readonly int Index;
    internal readonly ColumnLayout Layout = new();      // propre au volet : sa largeur décide des colonnes montrées
    internal bool Shown;                                // faux : volet masqué, ni surveillé ni rattaché à un onglet
    internal FolderTab Current => Tab!;
    readonly Border frame = new();
    internal readonly StackPanel SelActions = new()
    {
        Orientation = Orientation.Horizontal,
        VerticalAlignment = VerticalAlignment.Center,
        Visibility = Visibility.Collapsed
    };

    internal FilePane(MainWindow shell, int index)
    {
        this.shell = shell;
        Index = index;
        Focusable = false;
        IsTabStop = false;
        Content = frame;
        List.SelectionChanged += (_, _) => SelectionChanged?.Invoke(this);
        IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is true)
                shell.SelectPane(this);
        };
    }

    FrameworkElement? bar;

    internal void ShowStatus(bool on)
    {
        if (bar != null)
            bar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    void BuildFrame()
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bar = StatusBar();
        ShowStatus(!FilesSettings.Data.HideStatus);
        Grid.SetRow(bar, 1);
        grid.Children.Add(Host);
        grid.Children.Add(bar);
        frame.Child = grid;
    }

    // Deux volets : chacun sa carte, l'actif plus marqué (GlassSurface), la cible d'un dépôt cernée par l'accent. Un seul : rien,
    // la carte commune suffit.
    internal void PaintFrame(bool dual, bool active, bool target)
    {
        // La sélection du volet inactif reste visible, en retrait : les commandes ne portent pas sur elle.
        Resources["SelectedFill"] = !dual || active ? 1.0 : Metrics.QuietSelection;
        frame.CornerRadius = new CornerRadius(dual ? Metrics.PanelRadius : 0);
        frame.Background = !dual ? Brushes.Transparent : active ? GlassSurface.Active : GlassSurface.Quiet;
        frame.BorderThickness = new Thickness(dual ? 1 : 0);
        frame.BorderBrush = target ? UI.T(M3Role.Primary, 170) : active ? GlassSurface.ActiveEdge : GlassSurface.Edge;
        System.Windows.Automation.AutomationProperties.SetName(this, dual ? L.T(Index == 0 ? "pane.left" : "pane.right") : "");
    }

    internal bool OverHost(DependencyObject? hit) => hit is Visual v && (ReferenceEquals(v, Host) || Host.IsAncestorOf(v));

    internal void RefreshDrives()
    {
        if (Shown && Tab is { } tab && ThisPc.Is(tab.Location) && ThisPcWrap != null)
            FillThisPc();
    }

    internal void FocusList()
    {
        if (List.SelectedItem is { } item && List.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row)
            row.Focus();
        else
            List.Focus();
    }

    // Barre d'état : compteurs à gauche, actions rapides pour la sélection courante, les quatre boutons d'affichage à droite.
    FrameworkElement StatusBar()
    {
        var grid = new Grid { Height = Metrics.StatusHeight };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Status.Margin = new Thickness(M3.Sp5, 0, M3.Sp3, 0);
        Status.FontSize = 13;
        Status.VerticalAlignment = VerticalAlignment.Center;
        Status.TextTrimming = TextTrimming.CharacterEllipsis;
        SelActions.Children.Add(shell.QuickOpen());
        var viewBar = ViewBar();
        ((FrameworkElement)viewBar).Margin = new Thickness(M3.Sp2, 0, Metrics.WindowPad, 0);
        Grid.SetColumn(SelActions, 1);
        Grid.SetColumn(viewBar, 2);
        grid.Children.Add(Status);
        grid.Children.Add(SelActions);
        grid.Children.Add(viewBar);
        return grid;
    }
}
