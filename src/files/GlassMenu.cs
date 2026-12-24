// Le menu de nos propres commandes : un seul composant, même verre, mêmes couleurs et mêmes coins que la fenêtre. Modal comme un menu de
// Windows : Show rend l'identifiant choisi, 0 si rien ne l'est. Chaque niveau est une petite fenêtre qui ne prend jamais l'activation : le
// focus reste dans la liste, le clavier est lu ici tant que le menu est ouvert (dans l'application seulement, aucun hook global).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

internal sealed partial class GlassMenu
{
    [StructLayout(LayoutKind.Sequential)]
    struct Pt
    {
        public int X, Y;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Rc
    {
        public int Left, Top, Right, Bottom;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        public int Size; public Rc Monitor, Work; public uint Flags;
    }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Pt p, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr monitor, ref Info info);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    const int WS_POPUP = unchecked((int)0x80000000), WS_CLIPCHILDREN = 0x02000000, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80,
        WS_EX_TOPMOST = 0x8, SW_SHOWNOACTIVATE = 4, WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    const int WM_CANCELMODE = 0x1F, WM_ACTIVATEAPP = 0x1C, WM_NCLBUTTONDOWN = 0xA1, WM_NCRBUTTONDOWN = 0xA4, WM_MOVE = 0x3, WM_SIZE = 0x5;

    static GlassMenu? open;
    readonly List<Level> levels = new();
    readonly DispatcherFrame frame = new();
    readonly DispatcherTimer hover;
    readonly IntPtr owner;
    readonly ResourceDictionary? look;
    Rect work;        // zone de travail de l'écran du menu, en pixels
    double scale;
    uint chosen;
    int active;       // niveau que le clavier parcourt
    Point last;       // une souris immobile sous le menu ne choisit rien
    Row? pressed;

    GlassMenu(IntPtr hwnd, Window? window)
    {
        owner = hwnd;
        hover = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval =
            TimeSpan.FromMilliseconds(Math.Clamp(SystemParameters.MenuShowDelay, 0, 1000))
        };
        hover.Tick += (_, _) => { hover.Stop(); Follow(); };
        if (window?.TryFindResource(typeof(System.Windows.Controls.Primitives.ScrollBar)) is Style bar)
            look = new ResourceDictionary { [typeof(System.Windows.Controls.Primitives.ScrollBar)] = bar };
    }

    internal static uint Show(IntPtr hwnd, IReadOnlyList<NativeMenu.Item?> items, IReadOnlyDictionary<uint, string>? icons)
    {
        open?.Close();
        if (items.Count == 0)
            return 0;
        long started = Stopwatch.GetTimestamp();
        var source = HwndSource.FromHwnd(hwnd);
        var window = source?.RootVisual as Window;
        var menu = new GlassMenu(hwnd, window);
        var (at, keyboard) = Anchor();
        SetForegroundWindow(hwnd);
        Mouse.Capture(null);
        menu.Screen(at);
        EventHandler gone = (_, _) => menu.Close();
        HwndSourceHook hook = menu.Hook;
        open = menu;
        try
        {
            menu.Open(items, icons, size => MenuModel.Place(new Point(at.X, at.Y), size, menu.work));
            if (keyboard)
                menu.Move(0, MenuModel.Next(menu.levels[0].Keys, -1, 1));
            InputManager.Current.PreProcessInput += menu.OnInput;
            source?.AddHook(hook);
            if (window != null)
            {
                window.Deactivated += gone;
                window.Closed += gone;
            }
            window?.Dispatcher.BeginInvoke(() => Opened(started), DispatcherPriority.Loaded);
            Dispatcher.PushFrame(menu.frame);
            return menu.chosen;
        }
        finally
        {
            InputManager.Current.PreProcessInput -= menu.OnInput;
            if (source is { IsDisposed: false })
                source.RemoveHook(hook);
            if (window != null)
            {
                window.Deactivated -= gone;
                window.Closed -= gone;
            }
            menu.hover.Stop();
            menu.Trim(0);
            if (open == menu)
                open = null;
        }
    }

    static void Opened(long started)
    {
        LastOpenMs = Perf.Ms(started);
        Perf.Log($"menu open {LastOpenMs:F1} ms");
    }
    internal static double LastOpenMs
    {
        get; private set;
    }

    internal void Close() => frame.Continue = false;

    void Choose(uint id)
    {
        chosen = id;
        Close();
    }

    // Au pointeur ; ouvert au clavier : contre l'élément qui a le focus, pas là où traîne la souris.
    static (Pt At, bool Keyboard) Anchor()
    {
#if WINLESTIA_SELFTEST
        if (BenchAt is { } fixedAt)
            return (new Pt { X = (int)fixedAt.X, Y = (int)fixedAt.Y }, BenchKeyboard);
#endif
        GetCursorPos(out var at);
        if (InputManager.Current.MostRecentInputDevice is not KeyboardDevice)
            return (at, false);
        if (Keyboard.FocusedElement is FrameworkElement { IsVisible: true } focused and not Window
            && PresentationSource.FromVisual(focused) != null)
        {
            var under = focused.PointToScreen(focused is Button ? new Point(0, focused.ActualHeight)
                : new Point(Math.Min(Metrics.IconColumn, focused.ActualWidth / 2), Math.Min(Metrics.RowCompact, focused.ActualHeight / 2)));
            (at.X, at.Y) = ((int)under.X, (int)under.Y);
        }
        return (at, true);
    }

    void Screen(Pt at)
    {
        var monitor = MonitorFromPoint(at, 2);
        var info = new Info { Size = Marshal.SizeOf<Info>() };
        GetMonitorInfoW(monitor, ref info);
        work = new Rect(info.Work.Left, info.Work.Top, Math.Max(1, info.Work.Right - info.Work.Left),
            Math.Max(1, info.Work.Bottom - info.Work.Top));
        scale = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi >= 48 ? dpi / 96.0 : 1;
#if WINLESTIA_SELFTEST
        work = BenchWork ?? work;
#endif
    }

#if WINLESTIA_SELFTEST
    internal static Point? BenchAt;
    internal static Rect? BenchWork;   // écran de verre simulé, hors du vrai
    internal static bool BenchKeyboard, BenchGlass;
    internal static GlassMenu? Current => open;
    internal IReadOnlyList<(FrameworkElement Root, Rect Area, IntPtr Hwnd)> BenchLevels =>
        levels.Select(l => ((FrameworkElement)l.Root, l.Area, l.Source.Handle)).ToList();
    internal string BenchPath => string.Join(" > ", levels.Take(active + 1).Select(l => l.Current?.Label ?? "-"));
    internal string BenchShown(int level) => string.Join("|", levels[level].Rows.Select(r => r?.Label ?? "—"));
    internal AutomationPeer BenchPeer(int level, int row) => UIElementAutomationPeer.CreatePeerForElement(levels[level].Rows[row]!);
    internal bool BenchVisible()
    {
        var row = levels[active].Current!;
        var at = row.TranslatePoint(new Point(0, row.ActualHeight / 2), levels[active].Root);
        return at.Y > 0 && at.Y < levels[active].Root.ActualHeight;
    }
#endif

    // Toute activation, tout déplacement ou clic dans la barre de titre ferme le menu.
    IntPtr Hook(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message is WM_CANCELMODE or WM_NCLBUTTONDOWN or WM_NCRBUTTONDOWN or WM_MOVE or WM_SIZE || message == WM_ACTIVATEAPP
            && w == IntPtr.Zero)
            Close();
        return IntPtr.Zero;
    }

    static IntPtr Quiet(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message != WM_MOUSEACTIVATE)
            return IntPtr.Zero;
        handled = true;
        return MA_NOACTIVATE;
    }

    // ---- niveaux ---------------------------------------------------------------------------------------------

    sealed class Level
    {
        internal HwndSource Source = null!;
        internal Root Root = null!;
        internal Rect Area;                       // pixels
        internal readonly List<Row?> Rows = new();   // null : séparateur
        internal char?[] Keys = Array.Empty<char?>();
        internal int At = -1;
        internal Row? Current => At < 0 ? null : Rows[At];
    }

    Level Open(IReadOnlyList<NativeMenu.Item?> items, IReadOnlyDictionary<uint, string>? icons, Func<Size, Rect> place)
    {
        var level = new Level();
        int index = levels.Count;
        string? Icon(NativeMenu.Item? item) => item == null ? null : item.Checked ? "\uE73E" : item.Icon
            ?? icons?.GetValueOrDefault(item.Id);
        bool column = items.Any(i => Icon(i) != null);
        var stack = new StackPanel { Margin = new Thickness(Metrics.MenuPad) };
        int count = items.Count(i => i != null), rank = 0;
        foreach (var item in items)
        {
            if (item == null)
            {
                level.Rows.Add(null);
                stack.Children.Add(new Border
                {
                    Height = 1,
                    Background = UI.Hairline,
                    Margin = new Thickness(Metrics.MenuInset, Metrics.MenuPad, Metrics.MenuInset, Metrics.MenuPad)
                });
                continue;
            }
            var row = new Row(this, index, level.Rows.Count, item, Icon(item), column, icons) { Rank = ++rank, Count = count };
            level.Rows.Add(row);
            stack.Children.Add(row);
        }
        level.Keys = level.Rows.Select(r => r?.Key).ToArray();
        var scroll = new ScrollViewer
        {
            Content = stack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false
        };
        var brush = new ImageBrush { ViewportUnits = BrushMappingMode.Absolute, TileMode = TileMode.FlipXY, Stretch = Stretch.Fill };
        var edge = new GlassEdge();
        var layers = new Grid();
        layers.Children.Add(edge);   // sous le voile : sa bande opaque dessinerait sinon un cadre au milieu du texte
        layers.Children.Add(new Border { Background = GlassSurface.Active });
        layers.Children.Add(scroll);
        var root = level.Root = new Root
        {
            Child = layers,
            Background = UI.T(M3Role.SurfaceContainer),
            UseLayoutRounding = true,
            SnapsToDevicePixels = true
        };
        if (look != null)
            root.Resources = look;
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);
        root.Measure(new Size(Metrics.MenuMax, work.Height / scale));
        var size = new Size(Math.Ceiling(Math.Max(Metrics.MenuMin, root.DesiredSize.Width) * scale),
            Math.Ceiling(root.DesiredSize.Height * scale));
        var area = level.Area = place(size);
        bool glass = GlassBackdrop.Lay(brush, edge, area, scale);
#if WINLESTIA_SELFTEST
        BenchGlass = glass;
#endif
        if (glass)
            root.Background = brush;
        else
            edge.Visibility = Visibility.Collapsed;
        level.Source = new HwndSource(new HwndSourceParameters("Winlestia menu")
        {
            ParentWindow = owner,
            WindowStyle = WS_POPUP | WS_CLIPCHILDREN,
            ExtendedWindowStyle = WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST,
            PositionX = (int)area.X,
            PositionY = (int)area.Y,
            Width = (int)area.Width,
            Height = (int)area.Height,
            HwndSourceHook = Quiet
        });
        level.Source.CompositionTarget!.BackgroundColor = Theme.Current.Role(M3Role.SurfaceContainer);
        level.Source.RootVisual = root;
        int round = 2, border = -2;   // coins et ombre de DWM, comme la fenêtre ; pas de trait par-dessus le liseré
        DwmSetWindowAttribute(level.Source.Handle, 33, ref round, 4);
        if (glass)
            DwmSetWindowAttribute(level.Source.Handle, 34, ref border, 4);
        levels.Add(level);
        ShowWindow(level.Source.Handle, SW_SHOWNOACTIVATE);
        GetCursorPos(out var now);
        last = new Point(now.X, now.Y);
        Announce(root, AutomationEvents.MenuOpened);
        return level;
    }

    // Ferme les sous-menus au-delà de `keep` niveaux.
    void Trim(int keep)
    {
        while (levels.Count > keep)
        {
            var level = levels[^1];
            levels.RemoveAt(levels.Count - 1);
            level.Current?.Paint(false);
            Announce(level.Root, AutomationEvents.MenuClosed);
            level.Source.Dispose();
        }
        active = Math.Min(active, Math.Max(0, levels.Count - 1));
    }

    void Move(int index, int to)
    {
        if (index >= levels.Count)
            return;
        var level = levels[index];
        active = index;
        if (level.At == to)
            return;
        level.Current?.Paint(false);
        level.At = to;
        if (level.Current is not { } row)
            return;
        row.Paint(true);
        row.BringIntoView();
        Announce(row, AutomationEvents.AutomationFocusChanged);
    }

    void OpenSub(Row row, bool enter)
    {
        hover.Stop();
        if (row.Item.Sub is not { Count: > 0 } sub || row.Item.Disabled)
            return;
        bool there = levels.Count == row.Level + 2 && levels[row.Level + 1].Root.Tag == row;
        if (!there)
        {
            Trim(row.Level + 1);
            double top = row.PointToScreen(new Point(0, 0)).Y - Metrics.MenuPad * scale;
            var parent = levels[row.Level].Area;
            Open(sub, row.Icons, size => MenuModel.PlaceSub(parent, top, size, work, Metrics.MenuPad * scale)).Root.Tag = row;
        }
        if (enter)
            Move(row.Level + 1, MenuModel.Next(levels[row.Level + 1].Keys, -1, 1));
    }

    void Run(Row row, bool keyboard)
    {
        if (row.Item.Disabled)
            return;
        if (row.Item.Sub != null)
            OpenSub(row, keyboard);
        else
            Choose(row.Item.Id);
    }

    // La souris s'est posée : ouvre le sous-menu de l'entrée survolée, ferme celui des autres.
    void Follow()
    {
        if (active >= levels.Count || levels[active].Current is not { } row)
            return;
        if (row.Item.Sub != null)
            OpenSub(row, false);
        else
            Trim(active + 1);
    }

    void Over(Row row)
    {
        GetCursorPos(out var now);
        var at = new Point(now.X, now.Y);
        if (at == last)
            return;
        last = at;
        bool changed = row.Level != active || levels[row.Level].At != row.Index;
        Move(row.Level, row.Index);
        if (!changed)
            return;
        hover.Stop();
        hover.Start();
    }

    // ---- clavier et souris -----------------------------------------------------------------------------------

    void OnInput(object sender, PreProcessInputEventArgs e)
    {
        switch (e.StagingItem.Input)
        {
            case KeyEventArgs k when k.RoutedEvent == Keyboard.PreviewKeyDownEvent || k.RoutedEvent == Keyboard.PreviewKeyUpEvent:
                var key = k.Key == Key.System ? k.SystemKey : k.Key == Key.ImeProcessed ? k.ImeProcessedKey : k.Key;
                if (key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl)
                    return;
                // Une lettre continue son chemin jusqu'à devenir du texte, mais aucun raccourci de la fenêtre ne la voit.
                if (IsText(key) && k.Key != Key.System)
                    e.Cancel();
                else
                    k.Handled = true;
                if (k.RoutedEvent == Keyboard.PreviewKeyDownEvent)
                    Press(key, k.IsRepeat);
                break;
            case TextCompositionEventArgs t when t.RoutedEvent == TextCompositionManager.PreviewTextInputEvent:
                e.Cancel();
                if (t.Text is { Length: 1 } text)
                    Type(text[0]);
                break;
            case MouseButtonEventArgs m when m.RoutedEvent == Mouse.PreviewMouseDownEvent && !Inside():
                Close();   // le clic lui-même suit son cours, comme avec un menu de Windows
                break;
            case MouseWheelEventArgs w when w.RoutedEvent == Mouse.PreviewMouseWheelEvent && !Inside():
                w.Handled = true;
                break;
        }
    }

    static bool IsText(Key key) => key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9
        or >= Key.Oem1 and <= Key.OemBackslash or Key.Space;

    bool Inside() => Mouse.DirectlyOver is Visual v && PresentationSource.FromVisual(v) is { } s && levels.Exists(l => l.Source == s);

    internal void Press(Key key, bool repeat = false)
    {
        if (!frame.Continue || active >= levels.Count)
            return;
        var level = levels[active];
        hover.Stop();
        switch (key)
        {
            case Key.Down:
                Step(MenuModel.Next(level.Keys, level.At, 1));
                break;
            case Key.Up:
                Step(MenuModel.Next(level.Keys, level.At, -1));
                break;
            case Key.Home or Key.PageUp:
                Step(MenuModel.Next(level.Keys, -1, 1));
                break;
            case Key.End or Key.PageDown:
                Step(MenuModel.Next(level.Keys, -1, -1));
                break;
            case Key.Right when level.Current is { } row:
                OpenSub(row, true);
                break;
            case Key.Left when active > 0:
                Trim(active);
                break;
            case Key.Enter when level.Current is { } row && !repeat:
                Run(row, true);
                break;
            case Key.Escape when active > 0:
                Trim(active);
                break;
            case Key.Escape:
                Close();
                break;
            case Key.Apps or Key.F10 or Key.LeftAlt or Key.RightAlt or Key.Tab when !repeat:
                Close();
                break;
        }
        void Step(int to)
        {
            Trim(active + 1);
            Move(active, to);
        }
    }

    internal void Type(char letter)
    {
        if (!frame.Continue || active >= levels.Count)
            return;
        var level = levels[active];
        var (to, only) = MenuModel.Find(level.Keys, level.At, letter);
        if (to < 0)
            return;
        Trim(active + 1);
        Move(active, to);
        if (only && level.Current is { } row)
            Run(row, true);
    }

    static void Announce(UIElement element, AutomationEvents what)
    {
        if (AutomationPeer.ListenerExists(what))
            UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(what);
    }
}
