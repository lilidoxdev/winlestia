using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace WinlestiaFiles;

public partial class App : Application
{
    // Cède le tour au thread UI entre deux routes en file pour que l'ouverture reste fluide.
    const int RouteYieldMs = 5;
    // Résident = se cache au lieu de quitter quand le dernier onglet se ferme. Posé par --background (préchargé, démarre caché) ou
    // --resident.
    internal static bool Resident, Quitting, Recycling;
    // Recyclage : un résident qui a construit plus de RecycleMenus menus contextuels natifs (chacun fuit un thread de shell suspendu,
    // voir ShellMenu.Builds) quitte avec RecycleExitCode une fois caché et inactif ; le backend le relance. WINLESTIA_FILES_RECYCLE_MENUS
    // surcharge le seuil (tests).
    internal const int RecycleExitCode = 75;
    internal static readonly int RecycleMenus = int.TryParse(Environment.GetEnvironmentVariable("WINLESTIA_FILES_RECYCLE_MENUS"),
        out var rm) && rm >= 0 ? rm : 200;
    internal static int ProcessExitCode;
    SingleInstance? server;

    internal static bool IsFlag(string a) => a.Equals("--background", StringComparison.OrdinalIgnoreCase) || a.Equals("--resident",
        StringComparison.OrdinalIgnoreCase);

    protected override void OnStartup(StartupEventArgs e)
    {
        Perf.Mark("OnStartup");
        base.OnStartup(e);
        bool background = e.Args.Any(a => a.Equals("--background", StringComparison.OrdinalIgnoreCase));
        Resident = background || e.Args.Any(a => a.Equals("--resident", StringComparison.OrdinalIgnoreCase));
        string arg = string.Join(" ", e.Args.Where(a => !IsFlag(a)));
        PathRouter.OpenInside = path =>
        {
            if (MainWindow is not MainWindow { IsVisible: true } w)
                return false;
            w.Navigate(path);
            return true;
        };
        try
        {
            if (background)
            {
                var hidden = new MainWindow(null);
                MainWindow = hidden;
                server = SingleInstance.TryStart(OnRequest, CrashLog);
                if (server == null)
                {
                    Shutdown(0);
                    return;
                }     // une autre instance possède déjà le pipe
                hidden.Preload();
                Perf.Mark("preloaded (hidden)");
                ArmHealthyStart();
                ArchiveTemp.PurgeInBackground();
                return;
            }
            var route = PathRouter.Route(arg);
            if (!route.IsOwn)
            {
                if (ClaimExplorer(route.Value))
                    PathRouter.FallbackToExplorer(route.Value, background);
                ExplorerFallback.Linger();     // le laissez-passer disparaît avec ce processus
                Shutdown(0);
                return;
            }
            var saved = Bare(arg) ? WinlestiaFiles.MainWindow.SavedTabs() : null;
            var window = new MainWindow(saved?[0].TrimStart('|') ?? StartTarget(arg, route.Value));
            MainWindow = window;
            Perf.Mark("ctor done, Show()");
            window.Show();
            window.SelectWhenReady(route.Select);
            window.RestoreTabs(saved);
            Perf.Mark("Show() returned");
            ArmHealthyStart();
            ArchiveTemp.PurgeInBackground();
            // Après le travail de la première image : la première instance avec une fenêtre héberge aussi le serveur, les lancements
            // suivants lui transmettent leur demande.
            Dispatcher.BeginInvoke(() => { server = SingleInstance.TryStart(OnRequest, CrashLog); },
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        catch (Exception ex)
        {
            CrashLog(ex);
            if (Winlestia.Shared.FilesHandlerGuard.CountsAsCrash(ex))
                RecordStartupCrash();      // accès refusé / chemin manquant : repli explorer ci-dessous, pas un crash
            bool shown = false;
            try
            {
                if (ClaimExplorer(arg))
                {
                    // --background / sans chemin : journal et sortie, jamais d'Explorateur
                    PathRouter.FallbackToExplorer(arg, background);
                    shown = !background && !Bare(arg) && !PathRouter.IsArchiveArg(arg);
                }
                if (!background && PathRouter.IsArchiveArg(arg))
                    MessageBox.Show(L.T("zip.startfail", ex.Message), L.T("app.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                ExplorerFallback.Linger();
            }
            catch (Exception inner) { CrashLog(inner); }
            ProcessExitCode = shown ? 0 : 1;
            Shutdown(ProcessExitCode);
        }
    }

    // Sans argument : le dossier d'ouverture des réglages (Ce PC si absent ou disparu).
    static bool Bare(string arg) => string.IsNullOrWhiteSpace(PathRouter.Clean(arg));

    static string StartTarget(string arg, string routed) =>
        Bare(arg) ? FilesSettings.StartPath() : routed;

    internal void ReleasePipe()
    {
        server?.Dispose();
        server = null;
    }   // instance mourante : aucun nouveau client ne doit se connecter avant le démarrage du processus de remplacement

    internal static bool CanOpenWindow => !Quitting && !Recycling;

    // Thread UI, fenêtre cachée et inactive. Le canal est fermé EN PREMIER (aucun nouveau client ne peut se connecter ; celui qui est
    // en pleine négociation échoue et retombe sur un lancement à froid),
    // puis l'arrêt est mis en file derrière tout ce qui est déjà posté. Si une demande a quand même obtenu une fenêtre entre-temps,
    // cette instance devient simplement une instance ordinaire.
    internal void BeginRecycle()
    {
        if (Recycling)
            return;
        Recycling = true;
        server?.Dispose();
        server = null;
        Dispatcher.BeginInvoke(() =>
        {
            if (WinlestiaFiles.MainWindow.Windows().Any(w => w.IsVisible))
            {
                Resident = false;
                Recycling = false;
                return;
            }
            Quitting = true;
            ProcessExitCode = RecycleExitCode;
            Shutdown(RecycleExitCode);
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    // S'exécute sur un thread du pool (gestionnaire du canal). Les demandes ne touchent pas directement l'UI : elles passent par une file
    // bornée et fusionnante servie par UN SEUL consommateur qui
    // attend la fin de chaque changement de fenêtre, pour qu'un déluge de clients (ou une UI bloquée) ne puisse jamais empiler un
    // travail illimité de dispatcher ou de processus.
    readonly OpenQueue queue = new();
    long lastDropLog;

    // Vrai = demande prise en charge ; pour une ouverture, seulement une fois l'onglet visible.
    Task<bool> OnRequest(SingleInstance.Request r)
    {
        try
        {
            if (r.Cmd == "quit")
            {
                Dispatcher.BeginInvoke(() => { Quitting = true; server?.Dispose(); Shutdown(0); });
                return Task.FromResult(true);
            }
            if (r.Cmd == "palette")
            {
                PaletteLoader.Refresh(Dispatcher, () => WinlestiaFiles.MainWindow.Windows().ForEach(w => w.RepaintChrome()));
                return Task.FromResult(true);
            }   // backend : palette / fond d'écran / clair-sombre modifié
            if (r.Cmd == "ping" || r.Args.Any(a => a.Equals("--background", StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult(true);
            Perf.Log("pipe request received");
            if (Recycling)
                return Task.FromResult(false);   // accepté un instant avant la fermeture du tube : le client s'en charge
            string arg = string.Join(" ", r.Args.Where(a => !IsFlag(a)));
            bool select = PathRouter.TrySelect(arg, out var wanted);
            string v = (select ? wanted : arg).Trim().Trim('"').Trim();
            if (v.Length > 0 && !Path.IsPathRooted(v) && Path.IsPathRooted(r.Cwd) && !v.StartsWith("shell:",
                StringComparison.OrdinalIgnoreCase) && !v.StartsWith("::{", StringComparison.Ordinal))
                arg = (select ? "--select " : "") + Path.GetFullPath(v, r.Cwd);
            return Enqueue(r, arg);
        }
        catch (Exception ex)
        {
            CrashLog(ex);
            return Task.FromResult(false);
        }
    }

    Task<bool> Enqueue(SingleInstance.Request r, string arg)
    {
        var (reply, begun, start) = queue.Add(arg, Environment.TickCount64);
        r.Begun = begun;
        if (reply.IsCompleted && !reply.Result && Environment.TickCount64 - lastDropLog > 5000)
        {
            lastDropLog = Environment.TickCount64;
            LogLine($"pipe: queue full ({OpenQueue.MaxPending} pending), request refused");
        }
        if (start)
            _ = Task.Run(Drain);
        return reply;
    }

    async Task Drain()
    {
        while (queue.Next(Quitting) is { } item)
        {
            try
            {
                var route = PathRouter.Route(item.Arg);
                if (!route.IsOwn)
                {
                    item.Complete(false);   // pas pour Fichiers : le client fait son propre repli vers l'Explorateur
                    continue;
                }
                await await Dispatcher.InvokeAsync(() => item.Run(() => Present(item.Arg, route), Environment.TickCount64),
                    System.Windows.Threading.DispatcherPriority.Normal);
                await Task.Delay(RouteYieldMs).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                CrashLog(ex);
                item.Complete(false);
            }
        }
    }

    async Task<bool> Present(string arg, RouteDecision route)
    {
        if (MainWindow is not MainWindow window)
            return false;
        // Fenêtre cachée ouverte sans dossier demandé : les onglets de la dernière fois, si le réglage le veut.
        var saved = Bare(arg) && !window.IsVisible ? WinlestiaFiles.MainWindow.SavedTabs() : null;
        bool shown = await window.ShowAt(saved?[0].TrimStart('|') ?? StartTarget(arg, route.Value), route.Select);
        if (shown)
            window.RestoreTabs(saved);
        return shown;
    }

    // Compteur de plantages au démarrage (3 en 60 s : Files restaure lui-même le gestionnaire de dossiers et le backend désactive
    // l'option). .NET pur, aucun type WPF.
    internal static void RecordStartupCrash()
    {
        try
        {
            Winlestia.Shared.FilesHandlerGuard.RecordStartupCrash(Winlestia.Shared.FilesHandler.DataDir,
                Winlestia.Shared.FilesHandlerGuard.NowMs());
        }
        catch (Exception err)
        {
            App.LogLine("App.RecordStartupCrash : " + err.GetType().Name + ": " + err.Message);
        }
    }

    // Démarrage sain : fenêtre principale construite et processus vivant au-delà de la fenêtre EarlyDeath (15 s) -> on efface le
    // marqueur startup-crashes.txt (une seule fois, minuteur à déclenchement unique).
    static System.Threading.Timer? healthyTimer;
    internal static void ArmHealthyStart()
    {
        try
        {
            int ms = (int)Math.Max(0, 15000 - Program.Uptime.TotalMilliseconds) + 250;
            healthyTimer = new System.Threading.Timer(_ => Winlestia.Shared.FilesHandlerGuard.ClearCrashes(
                Winlestia.Shared.FilesHandler.DataDir), null, ms, System.Threading.Timeout.Infinite);
        }
        catch (Exception err)
        {
            App.LogLine("App.ArmHealthyStart : " + err.GetType().Name + ": " + err.Message);
        }
    }

    // Pendant les 15 premières secondes du processus, exception non gérée : on la compte (vrais plantages seulement) et on confie le
    // dossier demandé à explorer.exe avant de mourir. Au mieux.
    internal static string RequestedArg = "";
    internal static void EarlyDeath(Exception? ex)
    {
        try
        {
            if (Program.Uptime.TotalSeconds >= 15)
                return;
            if (ex == null || Winlestia.Shared.FilesHandlerGuard.CountsAsCrash(ex))
                RecordStartupCrash();
            bool background = Resident && RequestedArg.Length == 0;
            if (!ClaimExplorer(RequestedArg))
                return;
            PathRouter.FallbackToExplorer(RequestedArg, background);
            if (ex != null && !background && !Bare(RequestedArg) && !PathRouter.IsArchiveArg(RequestedArg))
            {
                ExplorerFallback.Linger();
                Environment.Exit(Winlestia.Shared.FilesHandlerGuard.ExplorerShownExitCode);
            }
        }
        catch (Exception err)
        {
            App.LogLine("App.EarlyDeath : " + err.GetType().Name + ": " + err.Message);
        }
    }

    static bool ClaimExplorer(string arg) => Winlestia.Shared.FilesHandlerGuard.ClaimExplorer(Winlestia.Shared.FilesHandler.DataDir,
        arg, Winlestia.Shared.FilesHandlerGuard.NowMs());

    internal void StopServer()
    {
        Safe.Dispose(server);
        server = null;
    }

    // Une ligne de diagnostic (même fichier et même plafond de 200 lignes que CrashLog).
    internal static void LogLine(string text) => CrashLog(new InvalidOperationException(text));

    // Au démarrage seulement, donc le synchrone convient. Plafonné à 200 lignes.
    static readonly object logGate = new();
    internal static void CrashLog(Exception ex)
    {
        try
        {
            lock (logGate)
            {
                string dir = WinlestiaFiles.FilesSettings.Dir;
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "crash.log");
                var lines = File.Exists(file) ? File.ReadAllLines(file).ToList() : new System.Collections.Generic.List<string>();
                lines.AddRange((DateTimeOffset.Now.ToString("O") + " " + (ex is InvalidOperationException && ex.StackTrace == null
                    ? ex.Message : ex.ToString())).Split('\n').Select(l => l.TrimEnd('\r')));
                if (lines.Count > 200)
                    lines = lines.Skip(lines.Count - 200).ToList();
                File.WriteAllLines(file, lines);
            }
        }
        catch (Exception)
        {
            // Le journal ne peut pas se journaliser lui-même.
        }
    }
}

// Point d'entrée propre (le Main généré est App.Main). Pas de thread de préchauffage WPF parallèle : l'initialisation WPF au premier
// usage sur deux threads se bloque dans WPF
// (le thread A dans ContentPresenter..cctor attend le verrou de WpfSharedBamlSchemaContext, le thread B tient ce verrou et attend le même
// initialiseur de type). Il gagnait ~80 ms à froid et coûtait un blocage définitif occasionnel : tout le travail WPF reste donc sur
// l'unique thread UI. Une instance résidente est essayée d'abord, avant de toucher à un type WPF : transmission par le canal puis
// sortie (<150 ms au pire).
internal static class Program
{
    static readonly long born = System.Diagnostics.Stopwatch.GetTimestamp();
    internal static TimeSpan Uptime => System.Diagnostics.Stopwatch.GetElapsedTime(born);
    [System.Runtime.InteropServices.DllImport("shell32.dll",
        CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    static extern int GetCurrentProcessExplicitAppUserModelID([System.Runtime
        .InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] out string appId);
    internal const string AppId = "Winlestia.Files";
    internal static string? CurrentAppId()
    {
        try
        {
            return GetCurrentProcessExplicitAppUserModelID(out var id) == 0 ? id : null;
        }
        catch { return null; }
    }
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            SetCurrentProcessExplicitAppUserModelID(AppId);
        }
        catch (Exception)
        {
            // Identité de barre des tâches facultative.
        }
        if (args.Length == 1 && args[0] == "--probe")
            return 0;   // sonde du backend : le runtime et l'exe démarrent
        // Ligne de commande seule (installeur, désinstalleur, tests) : ni fenêtre, ni tube, ni WPF. --register "<exe>" | --restore
        if (args.Length > 0 && (args[0].Equals("--register", StringComparison.OrdinalIgnoreCase) || args[0].Equals("--restore",
            StringComparison.OrdinalIgnoreCase)))
            return Winlestia.Shared.FilesHandler.RunCli(args);
        App.RequestedArg = string.Join(" ", args.Where(a => !App.IsFlag(a)));
        AppDomain.CurrentDomain.UnhandledException += (_, e) => App.EarlyDeath(e.ExceptionObject as Exception);
        if (Forwarded(args))
            return 0;
        return Run();
    }

    static bool Forwarded(string[] args)
    {
        try
        {
            return Winlestia.Shared.FilesPipe.Request(Winlestia.Shared.FilesPipe.Build(args, Environment.CurrentDirectory, null), 150)
                == Winlestia.Shared.PipeReply.Accepted;
        }
        catch { return false; }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Run()
    {
        App.Main();
        return App.ProcessExitCode;
    }
}