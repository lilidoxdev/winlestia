using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WinlestiaSetup;

internal partial class MainWindow : Window
{
    List<string> flow = new();
    int idx;
    bool license;
    CancellationTokenSource? cancel;
    bool canCancel;
    FrameworkElement? current;
    public bool Running { get; private set; }
    public string PageId => license ? "license" : flow.Count > idx ? flow[idx] : "";

    static bool Motion => SystemParameters.ClientAreaAnimation && !Ctx.O.NoMotion && !Session.Offline;

    public MainWindow()
    {
        InitializeComponent();
        if (!Session.Offline) FitToWorkArea();
        MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed && e.GetPosition(this).Y < 56) try {
            DragMove(); } catch (InvalidOperationException) { } };
        SourceInitialized += (s, e) => { if (!Session.Offline) Round(); };
        LocationChanged += (_, _) => PlaceBackdrop();
        KeyDown += (s, e) => { if (e.Key != Key.Escape) return; e.Handled = true; if (license) HideLicense(); else Close(); };
        Start(Ctx.O.Uninstall ? Flow.Uninstall : Session.Found != null ? Flow.Update : Flow.Install, false);
        ApplyLook();
        Loaded += (s, e) => { PlaceBackdrop(); FocusPage(); };
    }

    // Design 1040x680 DIP. Zone de travail du moniteur sous le curseur : fenêtre réduite de façon uniforme (le Viewbox met le contenu
    // à l'échelle) seulement si elle ne tient pas ; taille en DIP posée avant le HWND, position en pixels physiques (SetWindowPos)
    // dès que le HWND existe, car un Left/Top en DIP avant création est converti avec un DPI qui n'est pas celui du moniteur cible.
    // Aux grandes tailles : identique à avant (même taille, centrée).
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct Pt { public int X, Y; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct Rc { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MonInfo { public int Size; public Rc Monitor, Work; public uint Flags; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Pt p, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    static extern bool GetMonitorInfo(IntPtr m, ref MonInfo i);
    [System.Runtime.InteropServices.DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    void FitToWorkArea()
    {
        FitPlan plan;
        try
        {
            var m = GetCursorPos(out var p) ? MonitorFromPoint(p, 2) : IntPtr.Zero;
            var info = new MonInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonInfo>() };
            if (m == IntPtr.Zero || !GetMonitorInfo(m, ref info))
                return;
            uint dpi = GetDpiForMonitor(m, 0, out var x, out _) == 0 ? x : 96;
            plan = FitMath.Plan(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom, dpi);
        }
        catch (Exception) { return; }
        Width = plan.WidthDip; Height = plan.HeightDip;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SourceInitialized += (s, e) => SetWindowPos(new System.Windows.Interop.WindowInteropHelper(this).Handle, IntPtr.Zero,
            plan.X, plan.Y, plan.WidthPx, plan.HeightPx, 0x0014);   // SWP_NOZORDER | SWP_NOACTIVATE
    }

    // ---- apparence ----------------------------------------------------------------------------------------------------------------
    // Thème de l'installateur : celui que l'utilisateur choisit, sinon celui des applications Windows.
    public void ApplyLook()
    {
        var o = Session.Options;
        bool dark = o.AutoTheme || o.Theme is not ("shell" or "nuit") ? Theme.SystemPrefersDark() : o.Theme == "nuit";
        if (ForcedDark is { } f) dark = f;
        Theme.Apply(Application.Current.Resources, dark, Session.GlassApplies ? o.GlassStyle : "givre");
        PlaceBackdrop();
    }

    public bool? ForcedDark;

    void PlaceBackdrop()
    {
        var image = Glass.Backdrop(Theme.Dark, Theme.Style);
        if (image == null) { Backdrop.Background = null; return; }
        // Le fond d'écran couvre l'écran : la fenêtre en montre exactement la partie qu'elle recouvre.
        double sw = Session.Offline ? 1920 : SystemParameters.PrimaryScreenWidth,
            sh = Session.Offline ? 1080 : SystemParameters.PrimaryScreenHeight;
        double k = Math.Max(sw / image.PixelWidth, sh / image.PixelHeight), iw = image.PixelWidth * k, ih = image.PixelHeight * k;
        double w = Width, h = Height, x = Session.Offline || double.IsNaN(Left) ? (sw - w) / 2 : Left,
            y = Session.Offline || double.IsNaN(Top) ? (sh - h) / 2 : Top;
        Backdrop.Background = new ImageBrush(image)
        {
            Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
            Viewbox = new Rect((x + (iw - sw) / 2) / iw, (y + (ih - sh) / 2) / ih, w / iw, h / ih),
        };
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool ShutdownBlockReasonCreate(IntPtr h, string reason);
    [DllImport("user32.dll")] static extern bool ShutdownBlockReasonDestroy(IntPtr h);

    IntPtr Handle => new WindowInteropHelper(this).Handle;

    void Round() { int v = 2; DwmSetWindowAttribute(Handle, 33, ref v, 4); }   // DWMWA_WINDOW_CORNER_PREFERENCE

    public void SetLanguage(string lang)
    {
        if (lang == Loc.Lang) return;
        Session.LanguagePicked = true;
        Loc.Set(lang);
        Show(false);
    }

    // ---- déroulement --------------------------------------------------------------------------------------------------------------
    static List<string> FlowFor(Flow f) => f switch
    {
        Flow.Install => new() { "welcome", "location", "appearance", "summary", "progress", "done" },
        Flow.Custom => new() { "welcome", "location", "appearance", "desktop", "system", "summary", "progress", "done" },
        Flow.Uninstall => Ctx.O.Uninstall ? new() { "uconfirm", "progress", "done" }
            : new() { "welcome", "uconfirm", "progress", "done" },
        _ => new() { "welcome", "summary", "progress", "done" },
    };

    // `advance` : passer à l'écran qui suit l'accueil.
    public void Start(Flow f, bool advance = true)
    {
        Session.Flow = f; license = false;
        flow = FlowFor(f);
        idx = advance && flow[0] == "welcome" ? 1 : 0;
        Show(advance);
    }

    public void GoTo(string id) { license = false; var i = flow.IndexOf(id); if (i >= 0) { idx = i; Show(false); } }
    public void ShowLicense() { license = true; Show(true); }
    void HideLicense() { license = false; Show(true); }

    void Show(bool animate)
    {
        VersionText.Text = Loc.F("version", Session.Version);
        SimText.Visibility = Session.Simulated ? Visibility.Visible : Visibility.Collapsed;
        SimText.Text = Loc.T(Ctx.O.DryRun ? "badge.dry" : "badge.demo");
        Notice.Visibility = Visibility.Collapsed;
        BuildSidebar();
        var next = Pages.Build(this, PageId);
        PageHost.Children.Clear();
        PageHost.Children.Add(next);
        current = next;
        UpdateButtons();
        if (animate && Motion)
        {
            var t = new TranslateTransform(); next.RenderTransform = t;
            var d = TimeSpan.FromMilliseconds(180); var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            next.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = ease });
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(16, 0, d) { EasingFunction = ease });
        }
        if (IsLoaded) FocusPage();
    }

    // Le clavier repart du haut de la page : premier contrôle de la page, sinon le bouton principal.
    void FocusPage() => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (PageId is "summary" or "done" && NextButton.IsVisible) NextButton.Focus();
        else if (current == null || !current.MoveFocus(new TraversalRequest(FocusNavigationDirection.First))) NextButton.Focus();
    }), System.Windows.Threading.DispatcherPriority.Input);

    void BuildSidebar()
    {
        StepsPanel.Children.Clear();
        var shown = license ? "summary" : PageId;
        foreach (var id in flow)
        {
            bool on = id == shown;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            var dot = new Border { Width = 4, Height = 16, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 1, 10, 0) };
            if (on) dot.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            var t = Ui.Tx(Loc.T(id == "progress" && Session.Uninstalling ? "nav.uprogress" : "nav." + id), 13.5,
                on ? "TextBrush" : "TextDimBrush", on ? FontWeights.SemiBold : FontWeights.Normal);
            t.MaxWidth = 170;
            row.Children.Add(dot); row.Children.Add(t); StepsPanel.Children.Add(row);
        }
    }

    // ---- boutons ------------------------------------------------------------------------------------------------------------------
    static void Set(Button b, string? key)
    {
        b.Visibility = key == null ? Visibility.Collapsed : Visibility.Visible;
        if (key == null) return;
        b.Content = Loc.T(key);
        AutomationProperties.SetName(b, Loc.T(key));
    }

    public void Refresh() => UpdateButtons();

    void UpdateButtons()
    {
        var id = PageId;
        bool ok = Session.Result?.Ok == true;
        Set(BackButton, id is "welcome" or "progress" || (idx == 0 && !license) ? null
            : id == "done" ? (ok ? null : "btn.journal") : "btn.back");
        Set(AltButton, id == "progress" && !Session.Uninstalling ? "btn.cancel"
            : id == "done" && !(ok && Session.Uninstalling) ? "btn.close" : null);
        Set(NextButton, id switch
        {
            "welcome" or "progress" or "license" => null,
            "summary" => Session.Flow == Flow.Repair ? "btn.repair" : Session.Found != null ? "btn.update" : "btn.install",
            "uconfirm" => "btn.uninstall",
            "done" => !ok ? "btn.retry" : Session.Uninstalling ? "btn.close" : "btn.launch",
            _ => "btn.next",
        });
        NextButton.IsEnabled = id != "location" || Pages.FolderAccepted;
        NextButton.IsDefault = NextButton.IsVisible || NextButton.Visibility == Visibility.Visible;
        AltButton.IsEnabled = id != "progress" || canCancel;
        AutomationProperties.SetName(CloseButton, Loc.T("btn.close"));
        AutomationProperties.SetName(MinButton, Loc.T("btn.minimize"));
    }

    void OnMinimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnClose(object s, RoutedEventArgs e) => Close();

    void OnBack(object s, RoutedEventArgs e)
    {
        if (license) HideLicense();
        else if (PageId == "done") OpenJournal();
        else if (idx > 0) { idx--; Show(true); }
    }

    void OnAlt(object s, RoutedEventArgs e) { if (PageId == "progress") RequestStop(); else Close(); }

    void OnNext(object s, RoutedEventArgs e)
    {
        switch (PageId)
        {
            case "done" when Session.Result?.Ok != true: Run(); break;
            case "done":
                if (!Session.Uninstalling && !Session.Simulated) Session.Launch();
                Close(); break;
            case "summary" or "uconfirm": Run(); break;
            default: if (idx < flow.Count - 1) { idx++; Show(true); } break;
        }
    }

    void OpenJournal()
    {
        try { Ui.Open(Session.WriteJournal()); }
        catch (Exception e) { Say(e.Message); }
    }

    void Say(string text) { Notice.Text = text; Notice.Visibility = Visibility.Visible; }

    // ---- exécution et fermeture ---------------------------------------------------------------------------------------------------
    public async void Run()
    {
        if (Running) return;
        Running = true; canCancel = false;
        cancel = new CancellationTokenSource();
        Session.Result = null; Session.JournalPath = null;
        idx = flow.IndexOf("progress"); Show(true);
        ShutdownBlockReasonCreate(Handle, Loc.T("close.session"));
        var progress = new Progress<InstallProgress>(p =>
        {
            if (Running) Report(p);
        });
        try { Session.Result = await Session.Run(progress, cancel.Token); }
        finally { Running = false; ShutdownBlockReasonDestroy(Handle); }
        idx = flow.IndexOf("done"); Show(true);
    }

    // Le bouton Annuler et la phrase de la page suivent ce que le moteur accepte à cet instant.
    public void Report(InstallProgress p)
    {
        canCancel = p.CanCancel && cancel?.IsCancellationRequested != true;
        Pages.OnProgress(p);
        AltButton.IsEnabled = canCancel;
    }

    // Annulation propre tant que le moteur l'accepte, sinon refus expliqué. Jamais de copie interrompue.
    public void RequestStop()
    {
        if (!Running) return;
        if (canCancel)
        {
            canCancel = false; AltButton.IsEnabled = false;
            cancel!.Cancel();
            Say(Loc.T("close.cancelling"));
        }
        else Say(Loc.T(cancel!.IsCancellationRequested ? "close.cancelling" : "close.refused"));
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (Running) { e.Cancel = true; RequestStop(); }
        base.OnClosing(e);
    }

    // ---- captures -----------------------------------------------------------------------------------------------------------------
    public FrameworkElement RenderRoot => Chrome;
    public void Explain(string key) => Say(Loc.T(key));
}
