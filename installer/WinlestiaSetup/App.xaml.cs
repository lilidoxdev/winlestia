using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace WinlestiaSetup;

public partial class App : Application
{
    Mutex? single;

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Mode silencieux et exécutable sans contenu : traités avant toute fenêtre.
        if (SetupEntry.Handle(e.Args) is { } code) { Shutdown(code); return; }
        var o = Options.Parse(e.Args);
        Ctx.O = o; Ctx.Screenshot = Session.Offline = o.Screenshots != null; Ctx.LoadVersion();
        Loc.Init(o.Lang);
        if (!Pages.Languages.Any(l => l.Id == Loc.Lang)) Loc.Set("en");
        if (!Session.Offline) Log.File = Path.Combine(Path.GetTempPath(), "WinlestiaSetup-"
            + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
        Log.Write("WinlestiaSetup " + Session.Version + " args: " + string.Join(" ", e.Args));

        string? wall = o.Wallpaper ?? (Session.Offline ? RepoWallpaper() : Native.WallpaperPath());
        Theme.UseWallpaper(wall);
        Glass.Load(wall);

        if (Session.Offline)
        {
            Theme.Apply(Resources, true, "profond");
            var shot = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0,
                ShowInTaskbar = false, ShowActivated = false };
            shot.Show();
            _ = Shots.Run(shot, o.Screenshots!).ContinueWith(t =>
            {
                if (t.IsFaulted) File.WriteAllText(Path.Combine(o.Screenshots!, "error.txt"), t.Exception!.ToString());
                Dispatcher.Invoke(Shutdown);
            });
            return;
        }

        Session.Load();
        Ctx.Info = InstallInfo.Detect();
        // Le setup ne doit jamais s'exécuter depuis le dossier qu'il remplace ou supprime (le balayage du shell l'arrêterait).
        if (Ctx.Info.Exists)
        {
            try { if (Uninstaller.RelocateIfNeeded(e.Args)) { Shutdown(); return; } }
            catch (Exception ex) { Log.Write("Relocation failed: " + ex.Message); }
        }

        // Une seule instance : la seconde ramène la première au premier plan.
        single = new Mutex(true, @"Local\WinlestiaSetup", out bool first);
        if (!first) { BringOther(); Shutdown(); return; }

        Session.Simulated = o.DryRun || (!o.Uninstall && !Session.HasPayload());
        if (o.DataChosen) Session.Options.RemoveData = o.RemoveData;
        if (Session.Found == null)
        {
            Session.Options.AutoTheme = true;
            Session.Options.Theme = Theme.SystemPrefersDark() ? "nuit" : "shell";
        }
        Theme.Apply(Resources, true, Session.Options.GlassStyle);

        var win = new MainWindow();
        SessionEnding += (_, a) => { if (win.Running) { a.Cancel = true; win.RequestStop(); } };
        win.Closed += (_, _) => { if (o.Uninstall || Session.Uninstalling) Uninstaller.CleanTempCopy(); };
        win.Show();
    }

    static void BringOther()
    {
        var me = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcessesByName(me.ProcessName))
            if (p.Id != me.Id && p.MainWindowHandle != IntPtr.Zero)
            {
                ShowWindow(p.MainWindowHandle, 9);
                SetForegroundWindow(p.MainWindowHandle);
            }
    }

    static string? RepoWallpaper()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var w = Path.Combine(d.FullName, "assets", "wallpapers");
            if (Directory.Exists(w)) return Directory.GetFiles(w).Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f).FirstOrDefault();
        }
        return null;
    }
}
