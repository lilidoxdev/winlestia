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

public sealed partial class MainWindow : Window
{
    TextBlock? toastText;
    System.Windows.Threading.DispatcherTimer? toastTimer;

    void Toast(string message)
    {
        if (toast == null)
            return;
        toastText!.Text = message;
        toast.Visibility = Visibility.Visible;
        toastTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ToastMs) };
        toastTimer.Tick -= HideToast;
        toastTimer.Tick += HideToast;
        toastTimer.Stop();
        toastTimer.Start();
    }
    void HideToast(object? sender, EventArgs e)
    {
        toastTimer?.Stop();
        if (toast != null)
            toast.Visibility = Visibility.Collapsed;
    }

    void DropTabs()
    {
        EndOpsState();
        StopWatch();
        foreach (var pane in panes)
            pane.Release();
        Saved.Clear();
        filterTimer?.Stop();
        foreach (var tab in AllTabs)
            tab.Dispose();      // annule les énumérations, vide les éléments
        tabs.Clear();
        tabStrip.Children.Clear();
        tabStrip.Children.Add(plus);
        Thumbs.Reset();
        activeView = null!;
        crumbPath = "";
    }

    void HideResident()
    {
        if (closed)
            return;
        Hide();
        DropTabs();
        Dispatcher.BeginInvoke(Trim, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        TryRecycle();
    }

    // Résident caché au-delà du budget de menus, sans opération de fichier, dialogue ni renommage ouvert : on quitte (code 75).
    // Appelé
    // au
    // masquage et à la fin de la dernière opération.
    void TryRecycle()
    {
        if (!App.Resident || App.Quitting || App.Recycling || Windows().Any(w => w.IsVisible))
            return;
        if (ShellMenu.Builds <= App.RecycleMenus)
            return;
        if (FileOps.Active > 0 || OwnedWindows.Count > 0 || renaming != null)
            return;
        (Application.Current as App)?.BeginRecycle();
    }

    // Une fois par masquage : une collecte compactante bloquante, puis les pages libérées sont rendues au système.
    static void Trim()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (IsVisible)
        {
            if (FullScreen)
                ToggleFullScreen();   // la place d'avant est celle qu'on retrouve
            WindowPlacement.Save(this, PlacementFile);
            if (Others().Count == 0)
                SaveTabs();
        }
        if (App.Resident && !App.Quitting && Others().Count == 0)
        {
            e.Cancel = true;
            HideResident();
            return;
        }
        base.OnClosing(e);
        if (!e.Cancel)
            HandOver();
    }

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        shows.Drop(false);
        toastTimer?.Stop();
        StopWatch();
        filterTimer?.Stop();
        // un client qui arrive maintenant obtient un démarrage à froid plutôt qu'une ouverture sur une fenêtre morte
        if (Windows().Count == 0)
            (Application.Current as App)?.StopServer();
        base.OnClosed(e);
        foreach (var tab in AllTabs)
            tab.Dispose();
    }

    // ---- sort ------------------------------------------------------------------------------------------------

    // Le tri choisi vaut pour ce dossier et y est mémorisé.
    internal void ApplySort(SortSpec spec)
    {
        Active.SetSort(spec);
        RememberView(Active);
    }

    internal void ResetSort() => ApplySort(SortSpec.Default);

    void ShowSortMenu()
    {
        var s = Active.Sort;
        var id = NativeMenu.Show(Hwnd, new NativeMenu.Item?[] {
            new(1, L.T("sort.name"), s.Column == SortColumn.Name), new(2,
                                                            L.T("sort.modified"),
                                                            s.Column == SortColumn.Modified),
                                                                new(3, L.T("sort.type"), s.Column == SortColumn.Type),
                                                                new(
                                                                4,
                                                                L.T("sort.size"),
                                                                s.Column == SortColumn.Size),
            null, new(5, L.T("sort.asc"), s.Ascending), new(6, L.T("sort.desc"), !s.Ascending),
            null, new(7, L.T("sort.mix"), s.Mixed),
            null, new(8, L.T("sort.reset")) });
        switch (id)
        {
            case >= 1 and <= 4:
                ApplySort(s with
                {
                    Column = (SortColumn)(id switch
                    {
                        1 => SortColumn.Name,
                        2 => SortColumn.Modified,
                        3 => SortColumn.Type,
                        _ => SortColumn.Size
                    })
                });
                break;
            case 5:
                ApplySort(s with
                {
                    Ascending = true
                });
                break;
            case 6:
                ApplySort(s with
                {
                    Ascending = false
                });
                break;
            case 7:
                ApplySort(s with
                {
                    Mixed = !s.Mixed
                });
                break;
            case 8:
                ResetSort();
                break;
        }
    }

    // Arrivée / retrait d'un lecteur : les cibles épinglées sont revérifiées (sans sondage).
    IntPtr DeviceHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0219 && wParam.ToInt64() is 0x8000 or 0x8004 or 0x0007)
            // reconstruit la liste des lecteurs et revérifie les épingles ; DBT_DEVICEARRIVAL, DBT_DEVICEREMOVECOMPLETE,
            // DBT_DEVNODES_CHANGED
            sidebar.ScheduleRecheck();
        if (msg == 0x0024)
            FitWorkArea(lParam);
        return IntPtr.Zero;
    }

    void OpenPinnedFile(string path) => Open(new FileItem(System.IO.Path.GetFileName(path), path, false, 0, DateTime.Now, ""));

    // ---- opening / input -------------------------------------------------------------------------------------

    void OpenFromSidebar(string path, bool newTab)
    {
        if (newTab)
            AddTab(path);
        else
            Active.Go(path);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (HandleKey(key, Keyboard.Modifiers))
            e.Handled = true;
    }

    // Tous les raccourcis de la fenêtre (l'auto-test l'appelle avec des touches simulées).
    internal bool HandleKey(Key key, ModifierKeys mod)
    {
        bool ctrl = (mod & ModifierKeys.Control) != 0, alt = (mod & ModifierKeys.Alt) != 0, shift = (mod & ModifierKeys.Shift) != 0;
        bool editing = addressBox.IsKeyboardFocusWithin || renameBox.IsKeyboardFocusWithin || sidebar.Editing;
        bool typing = editing || filterBox.IsKeyboardFocusWithin;
        clickArm++;
        // Dans l'arborescence, aucune touche ne doit agir sur la sélection de la liste, qu'on ne regarde plus.
        if (sidebar.InTree && !alt)
        {
            if (key == Key.Apps || (shift && key == Key.F10))
            {
                Dispatcher.BeginInvoke(sidebar.RequestTreeMenu, System.Windows.Threading.DispatcherPriority.Input);
                return true;
            }
            if (key is Key.Delete or Key.F2 || (ctrl && key is Key.C or Key.X or Key.V or Key.A or Key.I or Key.Space))
                return true;
            if (key == Key.F5)
                return false;
        }
        if (alt && key == Key.Left)
            Active.Back();
        else if (alt && key == Key.Right)
            Active.Forward();
        else if (alt && key == Key.Up)
            Active.Up();
        else if (alt && !ctrl && !shift && key == Key.Return && !editing)
            ShowProperties();
        else if (key == Key.Back && mod == ModifierKeys.None && !typing)
            Active.Up();
        else if ((ctrl && key == Key.L) || (!alt && key == Key.F4) || (alt && !ctrl && key == Key.D))
            BeginEdit();
        else if (!typing && ctrl && shift && !alt && key == Key.C)
            CopyPaths(Selection());
        else if (ctrl && shift && !alt && key == Key.T)
            ReopenTab();
        else if (!typing && ctrl && !shift && !alt && key == Key.N)
            OpenWindow(Active.Location);
        else if (ctrl && shift && !alt && !typing && key is Key.PageUp or Key.PageDown)
            MoveTab(activeView, tabs.IndexOf(activeView) + (key == Key.PageUp ? -1 : 1));
        else if (ctrl && !shift && !alt && key is >= Key.D1 and <= Key.D9)
            Activate(key == Key.D9 ? tabs[^1] : tabs[Math.Min(key - Key.D1, tabs.Count - 1)]);
        else if (ctrl && !shift && key == Key.T)
            AddTab(Active.Location);
        else if (ctrl && key == Key.W)
            CloseTab(activeView);
        else if (ctrl && key == Key.Tab)
            Cycle(shift ? -1 : 1);
        else if (alt && !ctrl && key == Key.P)
            TogglePreview(shift ? PreviewMode.Details : PreviewMode.Preview);
        else if (key == Key.F6 && mod == ModifierKeys.None && !editing)
            ToggleDual();
        else if (dual && key == Key.Tab && !ctrl && !alt && !typing
            && (Keyboard.FocusedElement is null or Window || ActivePane.IsKeyboardFocusWithin))
            SwitchPane();
        else if (ctrl && shift && !alt && key is >= Key.D1 and <= Key.D8)
            SetView(viewDigits[key - Key.D1]);
        else if (!typing && ctrl && !shift && !alt && key == Key.Z)
            Fire(() => UndoAsync());
        else if (!typing && ((ctrl && !shift && !alt && key == Key.Y) || (ctrl && shift && !alt && key == Key.Z)))
            Fire(() => RedoAsync());
        else if (!typing && ctrl && !shift && !alt && key == Key.C)
            CopySelected(false);
        else if (!typing && ctrl && !shift && !alt && key == Key.X)
            CopySelected(true);
        else if (!typing && ctrl && !shift && !alt && key == Key.V)
            Fire(() => PasteAsync());
        else if (!typing && ctrl && !shift && !alt && key == Key.A)
            ActivePane.SelectAll();
        else if (!typing && ctrl && shift && !alt && key == Key.I)
            InvertSelection();
        else if (!typing && ctrl && !shift && !alt && key == Key.Space)
            ToggleFocused();
        else if (!typing && ctrl && shift && key == Key.N)
            Fire(NewFolderAsync);
        else if (!editing && !ctrl && !alt && key == Key.F2)
            RenameSelected();
        else if (!typing && !ctrl && !alt && key == Key.Delete)
            Fire(() => DeleteSelectedAsync(shift));
        else if (!editing && !ctrl && !alt && shift && key == Key.F10)
            Dispatcher.BeginInvoke(() => ShowShellMenu(true, null), System.Windows.Threading.DispatcherPriority.Input);
        else if (!typing && !ctrl && !alt && !shift && key == Key.Apps)
            Dispatcher.BeginInvoke(() => ShowContextMenu(null), System.Windows.Threading.DispatcherPriority.Input);
        else if (!alt && ctrl && !shift && (key == Key.F || key == Key.E))
            ShowFilter(null);
        else if (key == Key.Escape
            && !renameBox.IsKeyboardFocusWithin
            && !addressBox.IsKeyboardFocusWithin
            && (Active.DeepActive || Active.Searching || Active.Filter.Length > 0 || list.SelectedItems.Count > 0))
        {
            if (Active.Searching || Active.DeepActive)
            {
                Active.CancelDeep();
                if (Active.Filter.Length > 0)
                    ClearFilter(true);
                ActivePane.UpdateStatus();
            }
            else if (Active.Filter.Length > 0)
                ClearFilter(true);
            else
                list.UnselectAll();
        }
        else if (key == Key.F11 && mod == ModifierKeys.None)
            ToggleFullScreen();
        else if (key == Key.F5)
            Active.Reload();
        else if (ctrl && key == Key.H)
        {
            SetShowHidden(!FolderTab.ShowHidden);
        }
        else
            return false;
        return true;
    }

    // Ctrl+Espace : bascule l'élément qui a le focus clavier (le dernier sélectionné si le focus est ailleurs), sans toucher aux
    // autres.
    internal void ToggleFocused()
    {
        object? item = (Keyboard.FocusedElement as System.Windows.Controls.ListBoxItem)?.DataContext;
        if (item == null || !list.Items.Contains(item))
            item = list.SelectedItem ?? (list.Items.Count > 0 ? list.Items[0] : null);
        if (item == null)
            return;
        if (list.SelectedItems.Contains(item))
            list.SelectedItems.Remove(item);
        else
            list.SelectedItems.Add(item);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        // Avant tout autre geste : le volet cliqué devient le volet actif (boutons Précédent/Suivant compris).
        if (PaneOver(e.OriginalSource as DependencyObject) is { } over)
            SelectPane(over);
        if (e.ChangedButton == MouseButton.XButton1)
        {
            Active.Back();
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.XButton2)
        {
            Active.Forward();
            e.Handled = true;
        }
    }

    sealed class Relay : ICommand
    {
        readonly Action run; public Relay(Action run)
        {
            this.run = run;
        }
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => run();
    }
}
