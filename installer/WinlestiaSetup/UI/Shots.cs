using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WinlestiaSetup;

// --screenshots <dir> : rend chaque écran en PNG avec RenderTargetBitmap, fenêtre hors écran. Données d'exemple : le moteur
// n'est jamais appelé et rien n'est écrit hors de <dir>.
static class Shots
{
    const double W = 1040, H = 680;

    static async Task Flush(MainWindow w)
    {
        for (int i = 0; i < 2; i++) await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
    }

    static async Task Snap(MainWindow w, string path, double scale)
    {
        await Flush(w);
        w.UpdateLayout();
        var rtb = new RenderTargetBitmap((int)(W * scale), (int)(H * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        // Viewbox fixe : sans elle, un élément qui déborde (aperçu, flou) élargit la source et écrase la capture.
        var brush = new VisualBrush(w.RenderRoot) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, W, H) };
        using (var dc = dv.RenderOpen()) dc.DrawRectangle(brush, null, new Rect(0, 0, W, H));
        rtb.Render(dv);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path); enc.Save(fs);
    }

    static InstallResult Outcome(InstallOutcome o, string code, string detail = "", params string[] warnings) =>
        new(o, code, "", detail, warnings, Array.Empty<string>());

    // Bascule chaque interrupteur de la page et vérifie que l'aperçu change, puis revient.
    static void CheckToggles(MainWindow w, string dir)
    {
        static IEnumerable<T> Find<T>(DependencyObject d) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var child = VisualTreeHelper.GetChild(d, i);
                if (child is T t) yield return t;
                foreach (var x in Find<T>(child)) yield return x;
            }
        }
        byte[] Pixels()
        {
            w.UpdateLayout();
            var rtb = new RenderTargetBitmap((int)W, (int)H, 96, 96, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            var view = Find<System.Windows.Controls.Canvas>(w.RenderRoot).First();
            using (var dc = dv.RenderOpen()) dc.DrawRectangle(new VisualBrush(view), null, new Rect(0, 0, view.Width, view.Height));
            rtb.Render(dv);
            var px = new byte[(int)W * (int)H * 4]; rtb.CopyPixels(px, (int)W * 4, 0);
            return px;
        }
        w.UpdateLayout();
        var report = new List<string>();
        foreach (var box in Find<System.Windows.Controls.CheckBox>(w.RenderRoot).ToList())
        {
            var before = Pixels(); box.IsChecked = !box.IsChecked; var after = Pixels(); box.IsChecked = !box.IsChecked;
            report.Add(System.Windows.Automation.AutomationProperties.GetName(box) + " : "
                + (before.SequenceEqual(after) ? "APERCU INCHANGE" : "change"));
        }
        File.WriteAllLines(Path.Combine(dir, "apercu-interrupteurs.txt"), report);
    }

    public static async Task Run(MainWindow w, string dir)
    {
        Directory.CreateDirectory(dir);
        const string defaultDir = @"C:\Users\Alex\AppData\Local\Programs\Winlestia";

        void Reset(Flow flow, VersionRelation? installed = null, bool dark = true)
        {
            Session.Found = installed is { } r ? new DetectedInstall(r == VersionRelation.Same ? Session.Version
                : r == VersionRelation.Newer ? "9.0.0" : "1.0.0", defaultDir, InstallOrigin.Wpf, r) : null;
            Session.Options = new InstallOptions { InstallDir = defaultDir, AutoTheme = true };
            Session.Result = null;
            Session.Flow = flow;
            w.ForcedDark = dark;
            w.Start(flow, false);
            w.ApplyLook();
        }

        async Task All(string lang, bool dark, double scale, bool busyOnly)
        {
            Loc.Set(lang);
            string P(string n) => Path.Combine(dir, $"{lang}-{(dark ? "sombre" : "clair")}-{(int)(scale * 100)}-{n}.png");
            async Task Page(string name, string id) { w.GoTo(id); await Snap(w, P(name), scale); }

            if (!busyOnly) { Reset(Flow.Install, null, dark); await Page("01-accueil-neuf", "welcome"); }
            Reset(Flow.Update, VersionRelation.Older, dark); await Page("02-accueil-maj", "welcome");
            if (!busyOnly)
            {
                Reset(Flow.Repair, VersionRelation.Same, dark); await Page("03-accueil-meme", "welcome");
                Reset(Flow.Update, VersionRelation.Newer, dark); await Page("04-accueil-retour", "welcome");
                Session.ShowRefusal = true;
                Reset(Flow.Install, null, dark); await Page("04b-refus-neuf", "welcome");
                Reset(Flow.Update, VersionRelation.Older, dark); await Page("04c-refus-installe", "welcome");
                Session.ShowRefusal = false;
                Reset(Flow.Custom, null, dark); await Page("05-emplacement", "location");
                Session.Options.InstallDir = @"C:\Windows\Winlestia"; await Page("06-emplacement-refus", "location");
            }
            Reset(Flow.Custom, null, dark); await Page("07-apparence", "appearance");
            if (!busyOnly)
            {
                Session.Options.GlassStyle = "clair"; w.ApplyLook(); await Page("07b-apparence-clair", "appearance");
                Session.Options.AutoTheme = false; Session.Options.Theme = dark ? "nuit" : "shell"; w.ApplyLook();
                await Page("07c-apparence-sans-verre", "appearance");
            }
            Reset(Flow.Custom, null, dark); await Page("08-bureau", "desktop");
            if (!busyOnly)
            {
                Session.Options.ReplaceTaskbar = false; Session.Options.Dock = false; await Page("08b-bureau-barre-windows", "desktop");
                Reset(Flow.Custom, null, dark); await Page("09-systeme", "system");
            }
            Reset(Flow.Custom, VersionRelation.Older, dark); Session.Options.UserName = "Alex"; await Page("10-recapitulatif", "summary");
            if (!busyOnly)
            {
                w.ShowLicense(); await Snap(w, P("11-licence"), scale);
                Reset(Flow.Custom, null, dark); w.GoTo("progress");
                w.Report(new InstallProgress("copy", .42, true)); await Snap(w, P("12-progression"), scale);
                w.Report(new InstallProgress("registry", .94, false)); w.Explain("close.refused");
                await Snap(w, P("12b-progression-refus"), scale);
            }
            Reset(Flow.Custom, null, dark); Session.Result = Outcome(InstallOutcome.Succeeded, "ok"); await Page("13-fin", "done");
            if (!busyOnly)
            {
                Reset(Flow.Update, VersionRelation.Older, dark);
                Session.Result = Outcome(InstallOutcome.FailedRestored, "err.locked", defaultDir + @"\Glass-v5\Winlestia.exe");
                await Page("14-echec-restaure", "done");
                Session.Result = Outcome(InstallOutcome.FailedPartial, "err.partial"); await Page("15-echec-partiel", "done");
                Session.Result = Outcome(InstallOutcome.Cancelled, "cancelled"); await Page("16-annule", "done");
                Reset(Flow.Uninstall, VersionRelation.Same, dark); await Page("17-desinstaller", "uconfirm");
                w.GoTo("progress"); w.Report(new InstallProgress("files", .75, false));
                await Snap(w, P("18-desinstallation"), scale);
                Session.Result = Outcome(InstallOutcome.Succeeded, "ok"); await Page("19-desinstalle", "done");
            }
        }

        if (Path.GetFileName(dir.TrimEnd('\\', '/')) == "readme")
        {
            foreach (var dark in new[] { false, true }) await All("en", dark, 1.5, false);
            return;
        }
        Reset(Flow.Custom); w.GoTo("desktop");
        CheckToggles(w, dir);
        foreach (var dark in new[] { false, true })
        {
            await All("fr", dark, 1, false);
            await All("en", dark, 1, false);
        }
        await All("es", false, 1, true);
        await All("ru", true, 1, false);
        // Échelles : 1,04 = fenêtre réduite sur 1366x768 à 150 %.
        foreach (var scale in new[] { 1.04, 1.5, 2.0 }) await All("ru", true, scale, true);
    }
}
