// language: C# 12, file: Program.cs, target: Windows 11 / .NET 8 WPF, point d'entrée et arguments de ligne de commande
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace PanneauxGlass;

internal static class Program
{
    // Un relevé par seconde : la télémétrie PC calcule des taux, il faut un vrai écart entre deux lectures.
    const int PcProbeIntervalMs = 1000;
    // Sondage de l'arrivée des moniteurs du fond (30 tours max, soit 3 s) avant d'écrire la sonde.
    const int WallpaperProbePollMs = 100;

    internal static EventWaitHandle ShowSignal = null!, QuitSignal = null!, TaskbarRestoreSignal = null!;
    internal static bool DockPreview;
    internal static bool QtMode;
    internal static string? QtRoot;
    internal static string? ThemeOverride;
    // Le Coordinator est partagé entre Startup (création) et Exit (libération) : il survit à la méthode qui l'a créé.
    static Coordinator? coordinator;
    [STAThread]
    internal static int Main(string[] args)
    {
        Store.Log("démarrage pid=" + Environment.ProcessId + " args=" + string.Join(' ', args));
        var options = ParseOptions(args);
        // Reprise de la barre des tâches : doit rester avant tout le reste et ne dépendre d'aucun état de démarrage ultérieur,
        // car on l'appelle justement quand le shell est cassé.
        if (HandleRecoveryCommands(args) is int recovery)
            return recovery;
        ConfigureRendering(args);
        if (HandleDiagnosticCommands(args) is int diagnostic)
            return diagnostic;
        return StartShell(args, options);
    }
    // Même valeur que session_end_exit dans TaskbarRescueCore.h.
    internal const int SessionEndExit = 3;
    internal static bool SessionEnding;
    static RunOptions ParseOptions(string[] args)
    {
        Store.Root = AppDomain.CurrentDomain.BaseDirectory;
        QtMode = !args.Contains("--legacy-shell") && (args.Contains("--qt-shell") || File.Exists(Path.Combine(Store.Root,
            "caelestia.enabled")));
        var options = RunOptions.FromArgs(args);
        QtRoot = args.FirstOrDefault(a => a.StartsWith("--qt-root="))?.Split('=', 2)[1];
        DockPreview = args.Contains("--dock-preview");
        return options;
    }
    static int? HandleRecoveryCommands(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--taskbar-guard" && int.TryParse(args[1], out var parentId))
            return TaskbarNative.Guard(parentId, args[2]);
        if (args.Contains("--restore-taskbar"))
        {
            try
            {
                using var recovery = EventWaitHandle.OpenExisting(@"Local\PanneauxGlassTaskbarRestore");
                recovery.Set();
            }
            catch (Exception)
            {
                // Pas d'événement de reprise ouvert : la barre des tâches n'est pas à réveiller.
            }
            TaskbarLeasePolicy.RunSteps(TaskbarNative.RestoreSaved, () => ModifiedWindows.RestoreOrphaned(), () =>
                Winlestia.Shared.FilesHandler.RestoreRequested(Winlestia.Shared.HandlerOptions.FromEnvironment()));
            return 0;
        }
        if (args.Contains("--restore-windows"))
        {
            ModifiedWindows.RestoreOrphaned();
            return 0;
        }
        return null;
    }
    static void ConfigureRendering(string[] args)
    {
        Native.Layered = !args.Contains("--legacy-glass");
        ThemeOverride = args.FirstOrDefault(a => a.StartsWith("--theme=", StringComparison.OrdinalIgnoreCase))?.Split('=', 2)[1];
    }
    // Sondes et vérifications en ligne de commande : elles s'exécutent sans instance unique ni fenêtre.
    static int? HandleDiagnosticCommands(string[] args)
    {
        if (args.Contains("--taskbar-state"))
        {
            var snapshot = TaskbarNative.Snapshot();
            File.WriteAllText(Path.Combine(Store.Root, "taskbar-state.json"), JsonSerializer.Serialize(new
            {
                At = DateTimeOffset.Now,
                snapshot.State,
                Visible = snapshot.Visible.Count,
                Bars = TaskbarNative.ExplorerBars().Select(h => new { Hwnd = h.ToInt64(), Visible = TaskbarNative.IsWindowVisible(h) }),
                WorkAreas = Forms.Screen.AllScreens.Select(s => new { Screen = s.DeviceName, s.Bounds, s.WorkingArea })
            }, Store.Json));
            return 0;
        }
        if (args.Contains("--probe-pc"))
        {
            using var pc = new PcTelemetrySource();
            var readings = new List<PcReading>();
            for (int i = 0; i < 4; i++)
            {
                readings.Add(pc.Read());
                Thread.Sleep(PcProbeIntervalMs);
            }
            File.WriteAllText(Path.Combine(Store.Root, "probe-pc.json"), JsonSerializer.Serialize(readings, Store.Json));
            return 0;
        }
        if (args.Length >= 2 && args[0] == "--capture-frames")
            return WgcCapture.Cli(args);
        if (args.Length >= 3 && args[0] == "--extract-frames")
            return WallpaperMedia.ExtractFramesCli(args);
        if (args.Contains("--probe-wallpaper"))
        {
            using var wallpaper = new WindowsWallpaper();
            for (int i = 0; i < 30 && wallpaper.Monitors.Length == 0; i++)
                Thread.Sleep(WallpaperProbePollMs);
            File.WriteAllText(Path.Combine(Store.Root, "wallpaper-probe.json"), JsonSerializer.Serialize(wallpaper.Monitors, Store.Json));
            return 0;
        }
        if (args.Contains("--verify-screen-frame"))
            return FrameVerification.Run();
        if (args.Contains("--verify-tiling-latency"))
            return TilingLatencyVerification.Run();
        if (args.Contains("--verify-social-count"))
            return SocialCountVerification.Run();
        if (args.Contains("--verify-dock-preview"))
            return DockPreviewVerification.Run(args);
        if (args.Contains("--verify-audio-mixer"))
            return AudioMixerVerification.Run();
        if (args.Contains("--verify-qt-keys"))
            return QtShellVerification.Run();
        if (args.Contains("--verify-shortcuts"))
        {
            var verificationApp = new System.Windows.Application();
            return InteractionVerification.Shortcuts();
        }
        if (args.Contains("--verify-controls") || args.Contains("--verify-controls-write"))
            return ControlVerification.Run(args.Contains("--verify-controls-write")).GetAwaiter().GetResult();
        if (args.Contains("--verify-shell"))
            return ShellVerification.Run();
        if (args.Contains("--verify-workspace"))
            return WorkspaceVerification.Run();
        if (args.Contains("--verify-tools"))
            return VerificationTools.Run();
        if (args.Contains("--verify"))
            return Verification.Run();
        if (args.Contains("--verify-web"))
            return Verification.Web();
        if (args.Contains("--restore"))
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Store.Root, "SECOURS_BUREAU.exe"),
                RescueLanguage.Argument())
            {
                UseShellExecute = true
            });
            return 0;
        }
        return null;
    }
    static int StartShell(string[] args, RunOptions options)
    {
        bool first;
        using var mutex = new Mutex(true, @"Local\PanneauxGlassV5", out first);
        ShowSignal = new(false, EventResetMode.AutoReset, @"Local\PanneauxGlassV5Show");
        QuitSignal = new(false, EventResetMode.AutoReset, @"Local\PanneauxGlassV5Quit");
        TaskbarRestoreSignal = new(false, EventResetMode.AutoReset, @"Local\PanneauxGlassTaskbarRestore");
        Store.Log("Args " + Environment.CommandLine + " · pid=" + Environment.ProcessId + " · premier=" + first);
        if (!first)
        {
            if (args.Contains("--quit"))
                QuitSignal.Set();
            else
                ShowSignal.Set();
            return 0;
        }
        if (args.Contains("--quit"))
            return 0;
        // Un aperçu qui meurt ne doit pas faire lancer le shell par le gardien.
        RecoveryMarkers.Set(RecoveryMarkers.Stop, args.Contains("--preview"));
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (args.Contains("--diagnostic"))
            return RunDiagnosticWindow(app);
        app.DispatcherUnhandledException += (_, e) =>
        {
            Store.Log("UI: " + e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Store.Log("FATAL: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Store.Log("Tâche: " + e.Exception);
            e.SetObserved();
        };
        app.Startup += (_, _) =>
        {
            try
            {
                StartCoordinator(args, options);
            }
            catch (Exception ex)
            {
                Store.Log("Démarrage: " + ex);
                System.Windows.MessageBox.Show(
                    "Winlestia n’a pas démarré. Le secours reste disponible dans Documents\\SECOURS_BUREAU.exe.\n\n" + ex.Message,
                                               "Winlestia");
                app.Shutdown(1);
            }
        };
        // Fin de session (jamais annulée ni retardée) : une autre application peut encore l'annuler après notre sortie. Le gardien,
        // gardé en vie, relancera alors Winlestia.
        app.SessionEnding += (_, _) =>
        {
            SessionEnding = true;
            RecoveryGuard.Shared.Seal();
        };
        app.Exit += (_, e) =>
        {
            // Toute autre sortie par WPF est voulue (--quit, menu, mise à jour) : témoin posé avant la libération, qui pourrait planter.
            if (SessionEnding)
                e.ApplicationExitCode = SessionEndExit;
            else
                RecoveryMarkers.Set(RecoveryMarkers.Stop, true);
            FilesPreload.Quit();
            coordinator?.Dispose();
        };
        app.Startup += (_, _) =>
        {
            FilesPreload.Start();
            FilesDefaultHandler.Start();
        };
        int code = app.Run();
        mutex.ReleaseMutex();
        return code;
    }
    static int RunDiagnosticWindow(System.Windows.Application app)
    {
        var test =
            new Window
            {
                Title = "Winlestia — diagnostic WPF",
                Width = 600,
                Height = 360,
                Background = Brushes.SteelBlue,
                Content = UI.Text("Rendu WPF", 36),
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };
        test.Closed += (_, _) => app.Shutdown();
        app.Run(test);
        return 0;
    }
    static void StartCoordinator(string[] args, RunOptions options)
    {
        if (args.Contains("--corner-proof"))
        {
            CornerProof.Show();
            return;
        }
        bool offscreen = args.Contains("--render-themes") || args.Contains("--render-palette");
        if (offscreen)
        {
            GlassWindow.CaptureOffset = new Vector(-40000, -40000);
            if (!args.Contains("--qa-ui"))
                args = args.Append("--qa-ui").ToArray();
            if (!args.Contains("--preview"))
                args = args.Append("--preview").ToArray();
        }
        coordinator = new Coordinator(
            args.Contains("--preview"), args.Contains("--qa-ui"), args.Contains("--export-preview"), options);
        if (offscreen)
        {
            string? only = args.FirstOrDefault(a => a.StartsWith("--only=", StringComparison.OrdinalIgnoreCase))?.Split('=', 2)[1];
            if (args.Contains("--render-themes"))
                ThemeRender.Themes(coordinator, only);
            else
                ThemeRender.Palette(
                coordinator,
                args.FirstOrDefault(a => a.StartsWith("--query=", StringComparison.OrdinalIgnoreCase))?.Split('=',
                    2)[1] ?? "chrome");
        }
        RunOpenActions(coordinator, args);
        RunPreviewActions(coordinator, args);
    }
    static void RunOpenActions(Coordinator coordinator, string[] args)
    {
        if (args.Contains("--show") && !args.Contains("--preview"))
            coordinator.Open();
        if (args.Contains("--workspace"))
            coordinator.ShowWorkspace();
        if (args.Contains("--controls"))
        {
            if (!args.Contains("--preview") && !args.Contains("--show"))
                coordinator.Open();
            coordinator.ToggleControls();
        }
        if (args.Contains("--pc"))
        {
            if (!args.Contains("--preview") && !args.Contains("--show"))
                coordinator.Open();
            coordinator.TogglePc();
        }
        if (args.Contains("--verify-shell-live"))
            ShellLiveCheck.Run(coordinator);
        if (args.Contains("--verify-interactions"))
            InteractionVerification.Run(coordinator);
    }
    static void RunPreviewActions(Coordinator coordinator, string[] args)
    {
        if (args.Contains("--preview-palette"))
            coordinator.PreviewPalette();
        if (args.Contains("--preview-notes"))
            coordinator.PreviewNotes();
        if (args.Contains("--preview-focus"))
            coordinator.PreviewFocus();
        if (args.Contains("--preview-tabs"))
            coordinator.PreviewTabs();
        if (args.Contains("--preview-tools"))
            coordinator.OpenTools();
        if (args.Contains("--preview-clipboard"))
            coordinator.OpenClipboard();
        if (args.Contains("--preview-audio"))
            coordinator.OpenAudio();
        if (args.Contains("--preview-workspaces"))
            coordinator.OpenWorkspaces();
        if (args.Contains("--preview-largefiles"))
            coordinator.OpenLargeFiles();
        if (args.Contains("--preview-help"))
            coordinator.OpenHelp();
        if (args.Contains("--preview-settings"))
            coordinator.Settings();
        if (args.Contains("--preview-pipette"))
            coordinator.OpenColorPicker();
        if (args.Contains("--preview-ruler"))
            coordinator.OpenRuler();
        if (args.Contains("--preview-pin"))
            PinWindow.OpenMemo(
                coordinator,
                "Penser à envoyer le devis avant vendredi.\n\nRappeler Zoé pour l’écran secondaire.");
        if (args.Contains("--preview-pin-image"))
        {
            var shot = ScreenShot.Capture(new System.Drawing.Rectangle(0, 0, 520, 320));
            PinWindow.Open(coordinator, shot);
        }
        if (args.Contains("--theme-preview"))
            coordinator.SetTheme(Theme.Current.Id);
        if (args.Contains("--edge-test"))
            coordinator.ProbeRightEdge();
        if (args.Contains("--benchmark-controls"))
            ControlPerformanceProbe.Run(coordinator);
        if (args.Contains("--benchmark-home"))
            PerformanceProbe.Run(coordinator, "motion-home-5.2.json");
        if (args.Contains("--benchmark-workspace"))
            PerformanceProbe.Run(coordinator, "motion-workspace-5.2.json", true);
        if (args.Contains("--benchmark"))
            PerformanceProbe.Run(coordinator,
                                                               args.Contains("--baseline")
                                                                   ? "motion-before.json"
                                                                   : "motion-after.json");
    }
}
