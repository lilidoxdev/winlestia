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

// Étape 2 : onglets avec historique propre, fil d'Ariane/adresse modifiable, barre latérale, liste détaillée virtualisée, ligne
// d'état.
public sealed partial class MainWindow : Window
{
    // Durée d'affichage de l'info-bulle : le temps de lire une courte phrase.
    const int ToastMs = 2500;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    sealed class TabView
    {
        internal FolderTab Tab = new();
        internal TextBlock Icon = null!;
        internal FolderTab? Second;             // dossier du second volet, créé à sa première apparition
        internal int Index;                     // volet actif de cet onglet
        internal string Start = "";
        internal FolderTab Active => At(Index);
        internal FolderTab At(int index) => index == 1 && Second != null ? Second : Tab;
        internal IEnumerable<FolderTab> Folders => Second == null ? new[] { Tab } : new[] { Tab, Second };
        internal Border Pill = null!;
        internal TextBlock Title = null!;
        internal bool Hot, Drop;
    }

    readonly List<TabView> tabs = new();
    TabView activeView = null!;
    FolderTab Active => activeView.Active;
    readonly StackPanel tabStrip = new() { Orientation = Orientation.Horizontal };
    Button sortButton = null!;
    Border addressPill = null!;
    Button back = null!, forward = null!, up = null!, plus = null!;
    StackPanel crumbs = null!;
    ScrollViewer crumbScroll = null!;
    TextBox addressBox = null!;
    Sidebar sidebar = null!;
    ColumnDefinition sidebarColumn = null!;
    // Volet d'aperçu : colonne Auto à droite de la carte (MainWindow.Preview.cs).
    readonly Border previewHost = new() { Visibility = Visibility.Collapsed };
    bool? sidebarChoice;          // null : la largeur de la fenêtre décide ; sinon le choix fait avec le bouton
    bool shownOnce;
    string crumbPath = "";
    readonly bool reduced = M3.ReducedEffects;

    internal MainWindow(string? path)
    {   // null : préchargement masqué, pas encore d'onglet
        Perf.Mark("ctor begin");
        dual = FilesSettings.Data.DualPane;
        panes.Add(new FilePane(this, 0));
        Title = L.T("app.title") + (path == null ? "" : " - " + path);
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FitToCursorMonitor();
        FontFamily = M3.Body;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;     // crisp 1 px edges at 125 % / 150 %
        try
        {
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/winlestia-files.ico"),
                                                                   System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,
                                                                   System.Windows.Media.Imaging.BitmapCacheOption.OnDemand);
        }
        catch (Exception ex)
        {
            App.LogLine("MainWindow.MainWindow : " + ex.GetType().Name + ": " + ex.Message);
        }
        // Coque opaque dans la palette ; quand le verre est actif, GlassBackdrop peint lui-même le fond puis le restitue.
        Background = UI.T(M3Role.Surface);
        WindowChrome.SetWindowChrome(this,
                                     new WindowChrome
                                     {
                                         CaptionHeight = Metrics.CaptionHeight,
                                         ResizeBorderThickness = new Thickness(6),
                                         GlassFrameThickness = reduced ? new Thickness(0) : new Thickness(-1),
                                         CornerRadius = new CornerRadius(0),
                                         UseAeroCaptionButtons = false
                                     });
        SourceInitialized += (_, _) =>
        {
            Thumbs.Dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            Perf.Mark("SourceInitialized");
            ApplyDwm();
            Perf.Mark("dwm applied");
            if (path != null)
                RestorePlace();
        };
        InputBindings.Add(new KeyBinding(new Relay(() => PathRouter.LaunchExplorer(Active.Location)), Key.E,
            ModifierKeys.Control | ModifierKeys.Shift));

        Perf.Mark("chrome set");
        FileItem.UseMaterial = M3.Symbols != null;
        Resources["IconFont"] = M3.Symbols ?? new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        Perf.Mark("symbols font");
        Resources.MergedDictionaries.Add(Styles.Load());
        SetDensity(FilesSettings.Data.Density == "compact", false);
        ApplyItemOptions();
        Perf.Mark("Styles.Load");

        var root = new Grid { Margin = new Thickness(Metrics.WindowPad) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Metrics.TabRowHeight) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Metrics.NavRowHeight) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var tabRow = TabRow();
        Perf.Mark("TabRow");
        var navRow = NavRow();
        Grid.SetRow(navRow, 1);
        Grid.SetRow(tabRow, 0);
        root.Children.Add(tabRow);
        root.Children.Add(navRow);

        Perf.Mark("tab+nav rows");
        sidebar = new Sidebar(OpenFromSidebar, OpenPinnedFile);
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(DeviceHook);
        Activated += (_, _) => sidebar.RecheckThrottled();
        Perf.Mark("sidebar");
        var body = new Grid();
        sidebarColumn = new ColumnDefinition { Width = new GridLength(Metrics.SidebarWidth) };
        body.ColumnDefinitions.Add(sidebarColumn);
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Metrics.Gap) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(sidebar.Root, 0);
        var main = MainCard();
        Grid.SetColumn(main, 2);
        Grid.SetColumn(previewHost, 3);
        body.Children.Add(sidebar.Root);
        body.Children.Add(main);
        body.Children.Add(previewHost);
        Grid.SetRow(body, 2);
        root.Children.Add(body);
        sidebar.ToggleRequested = () => { sidebarChoice = !sidebar.Collapsed; FitWidth(root.ActualWidth); };
        sidebar.ExpandRequested = () => { sidebarChoice = false; FitWidth(root.ActualWidth); };
        root.SizeChanged += (_, e) => FitWidth(e.NewSize.Width);
        Perf.Mark("main card");
        // Le conteneur va d'un bord à l'autre : le liseré du verre suit la fenêtre, le contenu garde WindowPad des quatre côtés.
        frame.Children.Add(root);
        Content = frame;
        StateChanged += (_, _) => FitFrame();
        SizeChanged += (_, _) => FitFrame();
        GlassBackdrop.Attach(this);
        Perf.Mark("BuildUi done");

        if (Perf.Enabled)
        {
            Perf.Stall = new StallMonitor();
            ContentRendered += (_, _) =>
            {
                Perf.Mark("ContentRendered");
                Perf.FirstFrame();
            };
            ContentRendered += (_, _) =>
                Perf.Log($"process start -> first window render (ContentRendered) " +
                    $"{(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds:F0} ms");
        }
        FolderTab.ShowHidden = FilesSettings.Data.ShowHidden;
        HiddenRule.System = FilesSettings.Data.ShowSystem;
        Perf.Mark("before AddTab");
        if (path != null)
            OpenFirstTab(path);
        Perf.Mark("after AddTab");
        PaletteLoader.Start(Dispatcher, ApplyDwm);
        WireOps();
        WireDnd();
        sidebar.DriveMenu = p =>
        {
            if (Places.IsPage(p))
                ShowPlaceMenu(p, false);
            else
                ShowContextMenu(null, p);
        };
        sidebar.TreeMenu = ShowFolderMenu;
        sidebar.ShellMenu = p => ShowShellMenuFor(new List<FileItem> { PathItem(p) }, true);
        sidebar.DrivesChanged += () => { foreach (var pane in panes) pane.RefreshDrives(); };
        InitWatch();
        if (App.Resident)
        {
            void Recycle() => Dispatcher.BeginInvoke(TryRecycle);
            FileOps.Idle += Recycle;
            Closed += (_, _) => FileOps.Idle -= Recycle;
        }
        Closed += (_, _) => sidebar.Release();
        // Les modèles de « Nouveau » se lisent une fois, après la première image et hors du fil d'interface.
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(() => _ = NewItems.LoadAsync(),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        WireTabDrag();
#if WINLESTIA_SELFTEST
        if (Application.Current.Windows.OfType<MainWindow>().Count() == 1)
            StartSelfTest();
#endif
    }

    readonly Grid frame = new();

    // Fenêtre agrandie : Windows la fait déborder de l'écran (bord de redimensionnement), la marge rend exactement ce débordement.
    internal void FitFrame()
    {
        var pad = new Thickness();
        if (WindowState == WindowState.Maximized)
            beforeFull = null;   // agrandie par Windows : ce n'est plus le plein écran
        if (WindowState == WindowState.Maximized && Overflow() is { } over)
            pad = over;
        if (frame.Margin != pad)
            frame.Margin = pad;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct EdgeRect
    {
        public int Left, Top, Right, Bottom;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ScreenInfo
    {
        public int Size;
        public EdgeRect Monitor, Work;
        public uint Flags;
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowRect")] static extern bool WindowRect(IntPtr hwnd, out EdgeRect rect);
    [DllImport("user32.dll", EntryPoint = "MonitorFromWindow")] static extern IntPtr ScreenOf(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool ScreenData(IntPtr monitor, ref ScreenInfo info);

    Thickness? Overflow()
    {
        var info = new ScreenInfo { Size = Marshal.SizeOf<ScreenInfo>() };
        if (!WindowRect(Hwnd, out var r) || !ScreenData(ScreenOf(Hwnd, 2), ref info))
            return null;
        double dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
        return WindowRules.Overflow(new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), new Rect(info.Work.Left, info.Work.Top,
            info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top), dpi);
    }

    // WM_GETMINMAXINFO : une fenêtre sans barre de titre s'agrandirait sur tout l'écran, sous la barre des tâches ou le cadre du bureau.
    void FitWorkArea(IntPtr minMaxInfo)
    {
        var info = new ScreenInfo { Size = Marshal.SizeOf<ScreenInfo>() };
        if (!ScreenData(ScreenOf(Hwnd, 2), ref info) || info.Work.Right <= info.Work.Left || info.Work.Bottom <= info.Work.Top)
            return;
        Marshal.WriteInt32(minMaxInfo, 8, info.Work.Right - info.Work.Left);
        Marshal.WriteInt32(minMaxInfo, 12, info.Work.Bottom - info.Work.Top);
        Marshal.WriteInt32(minMaxInfo, 16, info.Work.Left - info.Monitor.Left);
        Marshal.WriteInt32(minMaxInfo, 20, info.Work.Top - info.Monitor.Top);
    }

    // Largeur disponible (hors marges) : la barre latérale se réduit en icônes et la recherche se resserre.
    void FitWidth(double width)
    {
        if (width <= 0)
            return;
        double window = width + 2 * Metrics.WindowPad;
        bool collapsed = sidebarChoice ?? window < Metrics.SidebarAutoCollapse;
        sidebar.SetCollapsed(collapsed);
        sidebarColumn.Width = new GridLength(collapsed ? Metrics.SidebarCollapsedWidth : Metrics.SidebarWidth);
        if (filterHost != null)
            filterHost.Width = Math.Clamp(window * Metrics.SearchRatio, Metrics.SearchMin, Metrics.SearchMax);
        bodyWidth = width;
        FitPreview();
    }

    // L'énumération tourne en parallèle du reste de la construction ; les lignes mises en file dans les 60 ms entrent dans la première
    // passe de mise en page.
    void OpenFirstTab(string path)
    {
        AddTab(path);
        if (Active.FirstPosted.Wait(60))
            Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
    }

    // ---- resident mode ---------------------------------------------------------------------------------------

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    // Préchargement caché : crée le HWND et exécute une mesure/disposition de ListBox avec de fausses lignes pour que le premier vrai
    // Show() n'ait plus rien à compiler à la volée.
    // Zone de travail (DIP) du moniteur où la fenêtre s'ouvre (celui du curseur) : appelée à la construction puis, pour la fenêtre
    // préchargée, juste avant son premier Show() (une fois, sans minuterie) car le curseur a pu changer d'écran entre-temps.
    void FitToCursorMonitor()
    {
        var work = PanneauxGlass.MonitorWork.For(this, true);
        MinWidth = PanneauxGlass.MonitorWork.Fit(Metrics.MinWindowWidth, work.Width, 24);
        MinHeight = PanneauxGlass.MonitorWork.Fit(420, work.Height, 40);
        Width = PanneauxGlass.MonitorWork.Fit(Metrics.DefaultWidth, work.Width, 24);
        Height = PanneauxGlass.MonitorWork.Fit(Metrics.DefaultHeight, work.Height, 40);
        // CenterScreen centrerait sur l'écran principal : placement explicite, centré dans la même zone de travail que la taille
        // (appelée seulement à la construction et avant le premier Show()).
        WindowStartupLocation = WindowStartupLocation.Manual;
        PanneauxGlass.MonitorWork.CenterOnCursorMonitor(this, Width, Height);
    }

    internal void Preload()
    {
        new WindowInteropHelper(this).EnsureHandle();
        if (Content is FrameworkElement host)
        {
            var data = new List<FileItem>();
            for (int i = 0; i < 40; i++)
                data.Add(new FileItem("f" + i, "f" + i, false, 1, DateTime.Now, L.T("type.file")));
            list.ItemsSource = data;
            var size = new Size(Width, Height);
            host.Measure(size);
            host.Arrange(new Rect(size));
            host.UpdateLayout();
            list.ItemsSource = null;
        }
        Dispatcher.BeginInvoke(Trim, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    // Demande d'ouverture venue du canal (thread UI). Caché : retour à un seul onglet neuf. Visible : l'onglet existant de ce dossier,
    // sinon un onglet de plus (max MaxTabs).
    // Jamais réentrant : OpenFirstTab peut pomper le dispatcher, et une demande traitée dans ce pompage imbriquerait un autre ShowAt (un
    // niveau de pile de plus par
    // demande en file : c'est le 0xC00000FD vu avec ~450 ouvertures rapides). Un appel imbriqué est mis de côté et exécuté par le
    // plus externe. La tâche se termine après le traitement réel de CETTE demande : vrai = la fenêtre visible la montre.
    internal Task<bool> ShowAt(string path, string? select = null)
    {
        if (closed)
            App.LogLine("ShowAt ignored: window already closed");
        return shows.Run(path, select, (target, item) =>
        {
            if (ShowAtCore(target))
                return true;   // confiée à un nouveau processus
            if (closed)
                return false;
            bool shown = OpenQueue.Shows(IsVisible, Title, target);
            if (shown)
                SelectWhenReady(item);
            return shown;
        }, () => closed);
    }

    // Vrai seulement quand la fenêtre est morte et que la demande est partie dans un nouveau processus.
    bool ShowAtCore(string path)
    {
        Perf.Log("ShowAt " + (IsVisible ? "visible" : "hidden"));
        if (!IsVisible)
        {
            DropTabs();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            FilesSettings.Reload();   // fenêtre préchargée : les réglages ont pu changer depuis une autre instance
            FolderTab.ShowHidden = FilesSettings.Data.ShowHidden;
            HiddenRule.System = FilesSettings.Data.ShowSystem;
            SetDensity(FilesSettings.Data.Density == "compact", false);
            ApplyItemOptions();
            OpenFirstTab(path);
            if (closed)
                return false;
            try
            {
                if (!shownOnce)
                {
                    shownOnce = true;
                    FitToCursorMonitor();
                    RestorePlace();
                }
                Show();
            }
            catch (InvalidOperationException ex)
            {   // fenêtre fermée entre la vérification et Show() : ce n'est pas un plantage, un nouveau processus prend la requête
                App.LogLine("ShowAt: Show after close (" + ex.Message + "), handed to a fresh process");
                closed = true;
                try
                {
                    (Application.Current as App)?.ReleasePipe();
                    // l'analyseur n'a pas de séparateur "--" et joint tous les arguments en un seul chemin : un processus par chemin,
                    // chemins préfixés par '-' rendus absolus
                    var all = new List<string> { path };
                    all.AddRange(shows.Drop(true));
                    foreach (var p in all)
                    {
                        var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
                        psi.ArgumentList.Add(p.StartsWith('-') ? System.IO.Path.GetFullPath(p) : p);
                        System.Diagnostics.Process.Start(psi)?.Dispose();
                    }
                }
                catch (Exception err) when (err is System.IO.IOException or UnauthorizedAccessException or System.ComponentModel
                    .Win32Exception or InvalidOperationException)
                {
                    App.LogLine("MainWindow.ShowAtCore : " + err.GetType().Name + ": " + err.Message);
                    return false;
                }
                return true;
            }
            // une seule fois, hors du thread UI : prend en compte un changement de thème/fond fait pendant que la fenêtre était
            // masquée
            PaletteLoader.Start(Dispatcher, ApplyDwm);
        }
        else
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            var same = tabs.Find(v => string.Equals(v.Active.Location.TrimEnd('\\'),
                path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
            if (same != null)
            {
                if (same != activeView)
                    Activate(same);
            }
            else
                AddTab(path);
        }
        if (closed)
            return false;
        Activate();
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
        return false;
    }

    // ---- plafond d'onglets et info-bulle intégrée ----------------------------------------------------------------------------

    internal const int MaxTabs = 50;
    bool closed;
    readonly ShowQueue shows = new(MaxTabs);
    Border? toast;
}
