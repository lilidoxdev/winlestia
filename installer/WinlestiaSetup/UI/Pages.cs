using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WinlestiaSetup;

static class Pages
{
    public static FrameworkElement Build(MainWindow w, string id) => id switch
    {
        "welcome" => Welcome(w),
        "location" => Location(w),
        "appearance" => Appearance(w),
        "desktop" => DesktopPage(),
        "system" => SystemPage(),
        "summary" => Summary(w),
        "license" => License(),
        "progress" => Progress(),
        "done" => Done(),
        "uconfirm" => UConfirm(),
        _ => new Grid(),
    };

    static Grid Page(string title, string? sub, UIElement body, bool scroll = true)
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());
        g.Children.Add(Ui.Title(title, sub));
        if (scroll) body = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
            Padding = new Thickness(3, 3, 8, 3), Margin = new Thickness(-3, -3, -8, 0) };
        Grid.SetRow(body, 1); g.Children.Add(body);
        return g;
    }

    // Les langues de l'application.
    public static readonly (string Id, string Label)[] Languages =
        { ("fr", "Français"), ("en", "English"), ("es", "Español"), ("ru", "Русский") };

    // ---- accueil ------------------------------------------------------------------------------------------------------------------
    static FrameworkElement Welcome(MainWindow w)
    {
        var body = new StackPanel();
        var langs = Ui.Chips("lang", Languages, Loc.Lang,
            id => w.Dispatcher.BeginInvoke(new Action(() => w.SetLanguage(id))));
        AutomationProperties.SetName(langs, Loc.T("welcome.language"));
        body.Children.Add(langs);

        var found = Session.Found;
        // Les choix, puis l'aperçu du bureau dans la place qui reste.
        Grid Layout(string title, string sub)
        {
            var area = new Grid();
            area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); area.RowDefinitions.Add(new RowDefinition());
            area.Children.Add(body);
            var view = new Viewbox { Child = Preview.Desktop(690, 240, Session.Options), StretchDirection = StretchDirection.DownOnly,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 6, 0, 0) };
            Grid.SetRow(view, 1); area.Children.Add(view);
            return Page(title, sub, area, false);
        }
        void Action(Flow flow, string glyph, string title, string desc, bool primary = false)
        {
            var s = new StackPanel();
            s.Children.Add(Ui.Tx(title, 15.5, "TextBrush", FontWeights.SemiBold));
            var d = Ui.Tx(desc, 12.5, "TextDimBrush"); d.Margin = new Thickness(0, 2, 0, 0); s.Children.Add(d);
            var row = new DockPanel();
            var icon = Ui.Icon(glyph, 20); icon.Width = 36; DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon); row.Children.Add(s);
            var b = new Button { Style = Ui.Style("ActionButton"), Content = row, Tag = primary ? "primary" : null,
                Margin = new Thickness(0, 0, 0, 8), HorizontalContentAlignment = HorizontalAlignment.Stretch, IsDefault = primary };
            AutomationProperties.SetName(b, title); AutomationProperties.SetHelpText(b, desc);
            b.Click += (_, _) => w.Start(flow);
            body.Children.Add(b);
        }

        // Refus annoncé dès l'accueil ; seule la désinstallation reste offerte.
        if (Session.Offline ? Session.ShowRefusal : !Session.SystemSupported)
        {
            var refusal = Ui.Card(Ui.Bullet("\uE7BA", Loc.T("err.os"), 13.5));
            refusal.Margin = new Thickness(0, 6, 0, 12); body.Children.Add(refusal);
            if (found != null) Action(Flow.Uninstall, "\uE74D", Loc.T("action.uninstall"), Loc.T("action.uninstall.d"));
            return Layout(Loc.T(found == null ? "welcome.title" : "welcome.title.installed"), "");
        }

        if (found == null)
        {
            var state = Ui.Tx(Loc.F("welcome.new", Session.Version), 13.5, "TextDimBrush");
            state.Margin = new Thickness(0, 6, 0, 14); body.Children.Add(state);
            Action(Flow.Install, "\uE896", Loc.T("action.install"), Loc.T("action.install.d"), true);
            Action(Flow.Quick, "\uE945", Loc.T("action.quick"), Loc.T("action.quick.d"));
            Action(Flow.Custom, "\uE713", Loc.T("action.custom"), Loc.T("action.custom.d"));
            return Layout(Loc.T("welcome.title"), Loc.T("welcome.sub"));
        }

        var info = new StackPanel();
        string status = found.Relation switch
        {
            VersionRelation.Same => Loc.F("state.same", found.Version),
            VersionRelation.Newer => Loc.F("state.newer", found.Version, Session.Version),
            VersionRelation.Older => Loc.F("state.older", found.Version, Session.Version),
            _ => Loc.F("state.unknown", Session.Version),
        };
        info.Children.Add(Ui.Tx(status, 16, "TextBrush", FontWeights.SemiBold));
        info.Children.Add(Ui.Tx(Loc.F("welcome.found", found.Path), 12.5, "TextDimBrush"));
        if (found.Relation == VersionRelation.Newer)
        {
            var warn = Ui.Bullet("\uE7BA", Loc.T("state.newer.warn")); warn.Margin = new Thickness(0, 8, 0, 0); info.Children.Add(warn);
        }
        var card = Ui.Card(info); card.Margin = new Thickness(0, 6, 0, 12); body.Children.Add(card);

        if (found.Relation is VersionRelation.Older or VersionRelation.Unknown)
            Action(Flow.Update, "\uE895", Loc.T("action.update"), Loc.T("action.update.d"), true);
        if (found.Relation == VersionRelation.Newer)
            Action(Flow.Update, "\uE7A7", Loc.F("action.downgrade", Session.Version), Loc.T("action.downgrade.d"));
        else
            Action(Flow.Repair, "\uE90F", Loc.T("action.repair"), Loc.T("action.repair.d"), found.Relation == VersionRelation.Same);
        Action(Flow.Uninstall, "\uE74D", Loc.T("action.uninstall"), Loc.T("action.uninstall.d"));
        return Layout(Loc.T("welcome.title.installed"), Loc.T("welcome.sub.installed"));
    }

    // ---- emplacement --------------------------------------------------------------------------------------------------------------
    public static bool FolderAccepted = true;

    static string Size(long bytes) => bytes >= 1L << 30 ? Loc.F("size.gb", (bytes / (double)(1L << 30)).ToString("0.#"))
        : Loc.F("size.mb", Math.Ceiling(bytes / (double)(1L << 20)).ToString("0"));

    public static (bool Ok, string Message, string Space) Judge(string dir)
    {
        var check = Session.CheckFolder(dir);
        var space = Session.Disk(dir);
        string sizes = space == null ? "" : Loc.F("location.space", Size(space.Required),
            space.Free is { } f ? Size(f) : Loc.T("location.unknown"));
        if (!check.Ok)
        {
            var key = "folder." + check.Problem;
            return (false, Loc.T(key) == key ? check.Reason : Loc.T(key), sizes);
        }
        if (space != null && !space.Enough) return (false, Loc.T("folder.space"), sizes);
        return (true, Loc.T("location.ok"), sizes);
    }

    static FrameworkElement Location(MainWindow w)
    {
        bool fixedDir = Session.Found != null;
        var body = new StackPanel();
        body.Children.Add(Ui.Heading(Loc.T("location.folder"), 0));
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var box = new TextBox { Style = Ui.Style("FieldStyle"), Text = Session.Options.InstallDir, IsReadOnly = fixedDir };
        AutomationProperties.SetName(box, Loc.T("location.folder"));
        row.Children.Add(box);
        var space = Ui.Tx("", 13.5); space.Margin = new Thickness(0, 14, 0, 6);
        var verdict = new StackPanel();
        AutomationProperties.SetLiveSetting(verdict, AutomationLiveSetting.Polite);
        void Check()
        {
            var (ok, message, sizes) = Judge(box.Text.Trim());
            Session.Options.InstallDir = box.Text.Trim();
            FolderAccepted = ok || fixedDir;
            space.Text = sizes;
            verdict.Children.Clear();
            verdict.Children.Add(Ui.Bullet(ok ? "\uE73E" : "\uE783", fixedDir ? Loc.T("location.fixed") : message));
            w.Refresh();
        }
        if (!fixedDir)
        {
            var browse = Ui.Button(Loc.T("location.browse"), "SecondaryButton", () =>
            {
                var d = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("location.folder") };
                if (d.ShowDialog(w) != true) return;
                var pick = d.FolderName.TrimEnd('\\');
                box.Text = Path.GetFileName(pick).Equals("Winlestia", StringComparison.OrdinalIgnoreCase) ? pick
                    : pick + "\\Winlestia";
            });
            browse.Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(browse, 1); row.Children.Add(browse);
        }
        body.Children.Add(row); body.Children.Add(space); body.Children.Add(verdict);
        var note = Ui.Tx(Loc.T("location.note"), 12.5, "TextDimBrush"); note.Margin = new Thickness(0, 10, 0, 0); body.Children.Add(note);
        box.TextChanged += (_, _) => Check();
        Check();
        return Page(Loc.T("location.title"), Loc.T("location.sub"), body);
    }

    // ---- apparence ----------------------------------------------------------------------------------------------------------------
    public static string ThemeName(InstallOptions o) => o.AutoTheme ? Loc.T("theme.auto") : o.Theme switch
    {
        "shell" => Loc.T("theme.shell"), "nuit" => Loc.T("theme.nuit"), _ => Loc.T("theme.keep"),
    };

    static string initialTheme = "";

    static FrameworkElement Appearance(MainWindow w)
    {
        var o = Session.Options;
        if (o.Theme is not ("shell" or "nuit")) initialTheme = o.Theme;
        var body = new StackPanel();
        var host = new Border { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        void Draw() => host.Child = Preview.Desktop(690, 250, o);
        var themes = new List<(string, string)> { ("auto", Loc.T("theme.auto")), ("shell", Loc.T("theme.shell")),
            ("nuit", Loc.T("theme.nuit")) };
        if (initialTheme.Length > 0) themes.Add((initialTheme, Loc.T("theme.keep")));
        var note = Ui.Tx("", 12.5, "TextDimBrush");
        var glass = Ui.Chips("glass", InstallOptions.GlassStyles.Select(s => (s, Loc.T("glass." + s))), o.GlassStyle, id =>
        {
            o.GlassStyle = id; note.Text = Loc.T("glass." + id + ".d"); w.ApplyLook(); Draw();
        });
        void Sync()
        {
            glass.IsEnabled = Session.GlassApplies;
            glass.Opacity = Session.GlassApplies ? 1 : .45;
            note.Text = Loc.T(Session.GlassApplies ? "glass." + o.GlassStyle + ".d" : "glass.off");
        }
        body.Children.Add(Ui.Heading(Loc.T("appearance.theme"), 0));
        body.Children.Add(Ui.Chips("theme", themes, o.AutoTheme ? "auto" : o.Theme, id =>
        {
            o.AutoTheme = id == "auto";
            if (!o.AutoTheme) o.Theme = id;
            Sync(); w.ApplyLook(); Draw();
        }));
        body.Children.Add(Ui.Heading(Loc.T("appearance.glass"), 4));
        body.Children.Add(glass);
        body.Children.Add(note);
        Sync(); Draw();
        body.Children.Add(host);
        return Page(Loc.T("appearance.title"), Loc.T("appearance.sub"), body);
    }

    // ---- bureau -------------------------------------------------------------------------------------------------------------------
    static FrameworkElement DesktopPage()
    {
        var o = Session.Options;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        var list = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        var host = new Border { VerticalAlignment = VerticalAlignment.Top };
        void Draw() => host.Child = Preview.Desktop(280, 200, o);
        void Row(string glyph, string key, bool on, Action<bool> set) =>
            list.Children.Add(Ui.Toggle(glyph, Loc.T("opt." + key), Loc.T("opt." + key + ".d"), on, v => { set(v); Draw(); }));
        Row("\uE7C4", "taskbar", o.ReplaceTaskbar, v => o.ReplaceTaskbar = v);
        Row("\uE90E", "dock", o.Dock, v => o.Dock = v);
        Row("\uE767", "pill", o.Pill, v => o.Pill = v);
        Row("\uE716", "social", o.SocialRail, v => o.SocialRail = v);
        Row("\uE8A4", "bookmarks", o.BookmarksRail, v => o.BookmarksRail = v);
        Row("\uE8B7", "files", o.FilesReplacesExplorer, v =>
        {
            o.FilesReplacesExplorer = v;
            o.FilesChosen = true;
        });
        Draw();
        Grid.SetColumn(host, 1); g.Children.Add(list); g.Children.Add(host);
        return Page(Loc.T("desktop.title"), Loc.T("desktop.sub"), g);
    }

    // ---- système ------------------------------------------------------------------------------------------------------------------
    static FrameworkElement SystemPage()
    {
        var o = Session.Options;
        var body = new StackPanel();
        void Row(string glyph, string key, bool on, Action<bool> set) =>
            body.Children.Add(Ui.Toggle(glyph, Loc.T("opt." + key), Loc.T("opt." + key + ".d"), on, set));
        Row("\uE7E8", "startup", o.StartWithWindows, v => o.StartWithWindows = v);
        Row("\uE7F4", "desktopsc", o.DesktopShortcut, v => o.DesktopShortcut = v);
        Row("\uE80F", "startsc", o.StartMenuShortcut, v => o.StartMenuShortcut = v);
        Row("\uE756", "cli", o.AddCliToPath, v => o.AddCliToPath = v);
        Row("\uE790", "terminal", o.IntegrateTerminal, v => o.IntegrateTerminal = v);
        body.Children.Add(Ui.Heading(Loc.T("opt.name"), 8));
        var name = new TextBox { Style = Ui.Style("FieldStyle"), Text = o.UserName, MaxLength = 40, Width = 320,
            HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(name, Loc.T("opt.name"));
        name.TextChanged += (_, _) => o.UserName = name.Text.Trim();
        body.Children.Add(name);
        var hint = Ui.Tx(Loc.T("opt.name.d"), 12, "TextDimBrush"); hint.Margin = new Thickness(0, 6, 0, 0); body.Children.Add(hint);
        return Page(Loc.T("system.title"), Loc.T("system.sub"), body);
    }

    // ---- récapitulatif ------------------------------------------------------------------------------------------------------------
    public static List<(string Glyph, string Text)> SummaryLines()
    {
        var o = Session.Options;
        var found = Session.Found;
        var l = new List<(string, string)>();
        l.Add(("\uE896", Session.Flow switch
        {
            Flow.Repair => Loc.F("sum.repair", Session.Version, o.InstallDir),
            Flow.Update or Flow.Custom when found != null => Loc.F("sum.update", found.Version, Session.Version, o.InstallDir),
            _ => Loc.F("sum.install", Session.Version, o.InstallDir),
        }));
        l.Add(("\uE790", Session.GlassApplies ? Loc.F("sum.look", ThemeName(o), Loc.T("glass." + o.GlassStyle))
            : Loc.F("sum.theme", ThemeName(o))));
        l.Add(("\uE7C4", Loc.T(o.ReplaceTaskbar ? "sum.taskbar.on" : "sum.taskbar.off")));
        var parts = new[] { (o.Dock, "part.dock"), (o.Pill, "part.pill"), (o.SocialRail, "part.social"),
            (o.BookmarksRail, "part.bookmarks") };
        string Join(bool on) => string.Join(", ", parts.Where(p => p.Item1 == on).Select(p => Loc.T(p.Item2)));
        var shown = Join(true); var hidden = Join(false);
        var text = (shown.Length > 0 ? Loc.F("sum.shown", shown) : "") + " " + (hidden.Length > 0 ? Loc.F("sum.hidden", hidden) : "");
        l.Add(("\uE71D", text.Trim()));
        l.Add(("\uE8B7", Loc.T(o.FilesReplacesExplorer ? "sum.files.on" : "sum.files.off")));
        l.Add(("\uE7E8", Loc.T(o.StartWithWindows ? "sum.startup.on" : "sum.startup.off")));
        l.Add(("\uE71B", Loc.T(o.DesktopShortcut ? o.StartMenuShortcut ? "sum.sc.both" : "sum.sc.desktop"
            : o.StartMenuShortcut ? "sum.sc.start" : "sum.sc.none")));
        var extra = new List<string> { Loc.T(o.AddCliToPath ? "sum.cli.on" : "sum.cli.off"),
            Loc.T(o.IntegrateTerminal ? "sum.terminal.on" : "sum.terminal.off") };
        l.Add(("\uE756", string.Join(" ", extra)));
        if (o.UserName.Length > 0) l.Add(("\uE77B", Loc.F("sum.name", o.UserName)));
        if (found != null) l.Add(("\uE81C", Loc.T("sum.backup")));
        return l;
    }

    static FrameworkElement Summary(MainWindow w)
    {
        var body = new StackPanel();
        var s = new StackPanel();
        foreach (var (glyph, text) in SummaryLines()) s.Children.Add(Ui.Bullet(glyph, text));
        body.Children.Add(Ui.Card(s, 12, new Thickness(16, 14, 16, 6)));
        var links = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (Session.Flow is Flow.Quick or Flow.Update or Flow.Repair)
            links.Children.Add(Ui.Button(Loc.T("sum.change"), "SecondaryButton", () => w.Start(Flow.Custom)));
        var lic = Ui.Button(Loc.T("sum.license"), "GhostButton", w.ShowLicense);
        lic.Margin = new Thickness(8, 0, 0, 0); links.Children.Add(lic);
        body.Children.Add(links);
        return Page(Loc.T("summary.title"), Loc.T("summary.sub"), body);
    }

    static string? licenseText;
    static FrameworkElement License()
    {
        if (licenseText == null)
        {
            using var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENSE");
            licenseText = s == null ? "GNU General Public License v3.0 - https://www.gnu.org/licenses/gpl-3.0.html"
                : new StreamReader(s).ReadToEnd();
        }
        var tb = new TextBox
        {
            Text = licenseText, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, BorderThickness = new Thickness(0),
            Background = Brushes.Transparent, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        tb.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        AutomationProperties.SetName(tb, Loc.T("license.title"));
        return Page(Loc.T("license.title"), Loc.T("license.sub"), Ui.Card(tb), false);
    }

    // ---- progression --------------------------------------------------------------------------------------------------------------
    static StackPanel? stepRows; static Grid? track; static TextBlock? percent, hint;

    static FrameworkElement Progress()
    {
        var b = new StackPanel();
        track = new Grid { Height = 8 };
        track.ColumnDefinitions.Add(new ColumnDefinition()); track.ColumnDefinitions.Add(new ColumnDefinition());
        var back = new Border { CornerRadius = new CornerRadius(4) };
        back.SetResourceReference(Border.BackgroundProperty, "OutlineBrush"); Grid.SetColumnSpan(back, 2);
        var fill = new Border { CornerRadius = new CornerRadius(4) };
        fill.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        track.Children.Add(back); track.Children.Add(fill);
        AutomationProperties.SetName(track, Loc.T("progress.title"));
        percent = Ui.Tx("", 13, "TextDimBrush", null, false); percent.Margin = new Thickness(0, 8, 0, 0);
        AutomationProperties.SetLiveSetting(percent, AutomationLiveSetting.Polite);
        stepRows = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        hint = Ui.Tx("", 13, "TextDimBrush"); hint.Margin = new Thickness(0, 4, 0, 0);
        b.Children.Add(track); b.Children.Add(percent); b.Children.Add(hint); b.Children.Add(stepRows);
        OnProgress(new InstallProgress(Session.Steps[0], 0, false));
        return Page(Loc.T(Session.Uninstalling ? "progress.title.u" : "progress.title"),
            null, b);
    }

    public static void OnProgress(InstallProgress p)
    {
        if (stepRows == null || track == null || percent == null || hint == null) return;
        hint.Text = Loc.T(Session.Uninstalling ? "progress.sub.u" : p.CanCancel ? "progress.sub" : "progress.sub.locked");
        double f = Math.Clamp(p.Fraction, 0, 1);
        track.ColumnDefinitions[0].Width = new GridLength(f, GridUnitType.Star);
        track.ColumnDefinitions[1].Width = new GridLength(1 - f, GridUnitType.Star);
        var steps = Session.Steps;
        int i = Array.IndexOf(steps, p.Step);
        var name = Loc.T("step." + p.Step);
        percent.Text = (int)Math.Round(f * 100) + " %  ·  " + name;
        if (i < 0) return;
        stepRows.Children.Clear();
        for (int k = 0; k < steps.Length; k++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7) };
            var ic = Ui.Icon(k < i ? "\uE73E" : k == i ? "\uEA3B" : "\uEA3A", 12, k <= i ? "AccentBrush" : "TextDimBrush");
            ic.Width = 24; row.Children.Add(ic);
            var label = Ui.Tx(Loc.T("step." + steps[k]), 13.5, k == i ? "TextBrush" : "TextDimBrush",
                k == i ? FontWeights.SemiBold : FontWeights.Normal, false);
            AutomationProperties.SetName(label, label.Text + ", " + Loc.T(k < i ? "progress.done" : k == i ? "progress.current"
                : "progress.pending"));
            row.Children.Add(label);
            stepRows.Children.Add(row);
        }
    }

    // ---- fin ----------------------------------------------------------------------------------------------------------------------
    static FrameworkElement Done()
    {
        var r = Session.Result!;
        var b = new StackPanel();
        if (Session.Simulated) { var n = Ui.Card(Ui.Tx(Loc.T("done.simulated"), 13)); n.Margin = new Thickness(0, 0, 0, 10);
            b.Children.Add(n); }
        string title, sub;
        if (r.Ok)
        {
            title = Loc.T(Session.Uninstalling ? "done.u.title" : Session.Flow == Flow.Repair ? "done.repair"
                : Session.Found != null ? "done.update" : "done.title");
            sub = Loc.T(Session.Uninstalling ? "done.u.sub" : "done.sub");
        }
        else
        {
            var op = Session.Uninstalling ? "u" : "i";
            title = Loc.T(r.Outcome == InstallOutcome.Cancelled ? "done.cancelled." + op : "done.failed." + op);
            sub = Loc.T(r.Outcome switch
            {
                InstallOutcome.Cancelled => "done.cancelled.sub",
                _ when r.Code == "err.busy" => "done.cancelled.sub",
                InstallOutcome.FailedRestored when Session.Uninstalling => "done.cancelled.sub",
                InstallOutcome.FailedRestored => Session.Found != null ? "done.restored" : "done.cleaned",
                _ => "done.partial",
            });
            if (r.Outcome != InstallOutcome.Cancelled)
            {
                var what = new StackPanel();
                what.Children.Add(Ui.Tx(Loc.T("done.what"), 13, "TextDimBrush", FontWeights.SemiBold));
                what.Children.Add(Ui.Tx(Loc.T(r.Code) == r.Code ? r.Message : Loc.T(r.Code), 13.5));
                if (r.Detail.Length > 0) what.Children.Add(Ui.Tx(r.Detail, 12, "TextDimBrush"));
                b.Children.Add(Ui.Card(what));
            }
        }
        foreach (var warning in r.Warnings)
        {
            var c = Ui.Card(Ui.Bullet("\uE7BA", warning, 13), 8, new Thickness(14, 10, 14, 2));
            c.Margin = new Thickness(0, 0, 0, 8); b.Children.Add(c);
        }
        if (r.Ok)
        {
            var s = new StackPanel();
            if (Session.Uninstalling)
            {
                var removed = Session.Options.RemoveData;
                s.Children.Add(Ui.Bullet(removed ? "\uE74D" : "\uE74E",
                    Loc.T(removed ? "done.u.data.removed" : "done.u.data.kept")));
                if (removed) s.Children.Add(Ui.Bullet("\uE777", Loc.T("done.u.bin")));
            }
            else
            {
                s.Children.Add(Ui.Tx(Loc.T("safety.title"), 14.5, "TextBrush", FontWeights.SemiBold));
                ((TextBlock)s.Children[0]).Margin = new Thickness(0, 0, 0, 8);
                s.Children.Add(Ui.Bullet("\uE765", Loc.T("safety.s1")));
                if (Session.Options.StartMenuShortcut) s.Children.Add(Ui.Bullet("\uE71D", Loc.T("safety.s2")));
                s.Children.Add(Ui.Bullet("\uE756", Loc.F("safety.s3",
                    "\"" + Path.Combine(Session.Dir, @"Glass-v5\Winlestia.exe") + "\" --restore-taskbar")));
                s.Children.Add(Ui.Bullet("\uE713", Loc.T("safety.s4")));
            }
            b.Children.Add(Ui.Card(s, 12, new Thickness(16, 14, 16, 6)));
            if (!Session.Uninstalling)
            {
                var discord = Ui.Button(Loc.T("discord.btn"), "GhostButton", () => Ui.Open(Ui.DiscordUrl));
                discord.HorizontalAlignment = HorizontalAlignment.Left; discord.Margin = new Thickness(0, 8, 0, 0);
                b.Children.Add(discord);
            }
        }
        return Page(title, sub, b);
    }

    // ---- désinstallation ----------------------------------------------------------------------------------------------------------
    static FrameworkElement UConfirm()
    {
        var o = Session.Options;
        var b = new StackPanel();
        var g = new StackPanel();
        g.Children.Add(Ui.Bullet("\uE7C4", Loc.T("uconfirm.g1")));
        g.Children.Add(Ui.Bullet("\uE74D", Loc.T("uconfirm.g2")));
        g.Children.Add(Ui.Bullet("\uE8B7", Loc.F("uconfirm.g3", Session.Dir)));
        g.Children.Add(Ui.Bullet("\uE946", Loc.T("uconfirm.g4")));
        b.Children.Add(Ui.Card(g, 12, new Thickness(16, 14, 16, 6)));
        b.Children.Add(Ui.Heading(Loc.T("uconfirm.data")));
        void Opt(bool remove, string title, string desc)
        {
            var r = new RadioButton { Style = Ui.Style("OptionStyle"), GroupName = "data", IsChecked = o.RemoveData == remove,
                Margin = new Thickness(0, 0, 0, 8) };
            var s = new StackPanel(); s.Children.Add(Ui.Tx(title, 14, "TextBrush", FontWeights.SemiBold));
            s.Children.Add(Ui.Tx(desc, 12, "TextDimBrush"));
            r.Content = s; AutomationProperties.SetName(r, title); AutomationProperties.SetHelpText(r, desc);
            r.Checked += (_, _) => o.RemoveData = remove; b.Children.Add(r);
        }
        Opt(false, Loc.T("uconfirm.keep"), Loc.T("uconfirm.keep.d"));
        Opt(true, Loc.T("uconfirm.remove"), Loc.T("uconfirm.remove.d"));
        return Page(Loc.T("uconfirm.title"), Loc.T("uconfirm.sub"), b);
    }
}
