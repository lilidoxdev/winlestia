using System.Reflection;

namespace WinlestiaSetup;

internal enum Flow { Install, Quick, Custom, Update, Repair, Uninstall }

// Ce que l'interface sait et ce qu'elle demande au moteur. Tout appel au moteur passe par ici ; en capture et en simulation, aucun.
internal static class Session
{
    public static InstallOptions Options = new();
    public static DetectedInstall? Found;
    public static Flow Flow = Flow.Install;
    public static InstallResult? Result;
    public static bool LanguagePicked;    // langue choisie à l'écran d'accueil
    public static bool ShowRefusal;        // captures : écran de refus (système non pris en charge)
    public static bool Offline;            // captures : données d'exemple, moteur jamais appelé
    public static bool Simulated;          // --dry-run ou aucune charge utile : rien n'est écrit
    public static string? JournalPath;
    static InstallEngine? engine;
    static InstallEngine Engine => engine ??= new InstallEngine();

    public static readonly string Version = (Assembly.GetExecutingAssembly()
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    public static bool Uninstalling => Flow == Flow.Uninstall;
    public static string Dir => Options.InstallDir;

    public static void Load()
    {
        try { Found = Engine.Detect(); Options = Engine.ReadOptions(); }
        catch (Exception e) { Log.Write("Detection failed: " + e.Message); }
        if (Options.InstallDir.Length == 0) Options.InstallDir = Found?.Path ?? Ctx.DefaultDir;
    }

    public static FolderCheck CheckFolder(string dir)
    {
        if (Offline) return dir.StartsWith(@"C:\Windows", StringComparison.OrdinalIgnoreCase)
            ? new FolderCheck(FolderProblem.ProtectedLocation, Loc.T("folder.ProtectedLocation"))
            : new FolderCheck(FolderProblem.None, "");
        try { return Engine.ValidateFolder(dir); }
        catch (Exception e) { return new FolderCheck(FolderProblem.Invalid, e.Message); }
    }

    public static DiskSpace? Disk(string dir)
    {
        if (Offline) return new DiskSpace(412L << 20, 186L << 30);
        try { return Engine.GetDiskSpace(dir); }
        catch (Exception e) { Log.Write("Disk space unreadable: " + e.Message); return null; }
    }

    public static async Task<InstallResult> Run(IProgress<InstallProgress> progress, CancellationToken cancel)
    {
        // En mise à jour, la langue en place ne change que si l'utilisateur en choisit une.
        if (LanguagePicked || Found == null)
            Options.Language = InstallOptions.Languages.Contains(Loc.Lang) ? Loc.Lang : "auto";
        var o = Options with { };
        try
        {
            if (Simulated) return await Simulate(progress, cancel);
            return Flow switch
            {
                Flow.Uninstall => await Engine.UninstallAsync(o, progress, cancel),
                Flow.Repair => await Engine.RepairAsync(o, progress, cancel),
                _ => await Engine.InstallAsync(o, progress, cancel),
            };
        }
        catch (Exception e)
        {
            Log.Write("Run failed: " + e);
            return new InstallResult(InstallOutcome.FailedPartial, "err.unexpected", e.Message, "", Array.Empty<string>(),
                Array.Empty<string>());
        }
    }

    public static string[] Steps => Uninstalling
        ? new[] { "stop", "restore", "utask", "undo", "uregistry", "ushortcuts", "files", "verify" }
        : new[] { "copy", "close", "backup", "config", "terminal", "shortcuts", "registry", "task", "stamp" };

    static async Task<InstallResult> Simulate(IProgress<InstallProgress> progress, CancellationToken cancel)
    {
        var steps = Steps;
        for (int i = 0; i < steps.Length; i++)
        {
            progress.Report(new InstallProgress(steps[i], (double)i / steps.Length, i < 3));
            try { await Task.Delay(380, i < 3 ? cancel : CancellationToken.None); }
            catch (OperationCanceledException)
            {
                return new InstallResult(InstallOutcome.Cancelled, "cancelled", "", "", Array.Empty<string>(), Array.Empty<string>());
            }
            Log.Write("[simulation] " + steps[i]);
        }
        progress.Report(new InstallProgress(steps[^1], 1, false));
        return new InstallResult(InstallOutcome.Succeeded, "ok", "", "", Array.Empty<string>(), Array.Empty<string>());
    }

    // Journal lisible dans le dossier temporaire : lignes du moteur puis lignes de l'installateur.
    public static string WriteJournal()
    {
        if (JournalPath != null) return JournalPath;
        var path = Path.Combine(Path.GetTempPath(), "WinlestiaSetup-journal-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
        var lines = new List<string>(Result?.Journal ?? Array.Empty<string>());
        if (Result != null) lines.Add(Result.Code + " " + Result.Message + " " + Result.Detail);
        lines.AddRange(Log.Lines.ToArray());
        File.WriteAllLines(path, lines);
        return JournalPath = path;
    }

    public static bool HasPayload() => Engine.HasPayload();
    public static bool SystemSupported => Engine.SystemSupported;
    public static void Launch()
    {
        try { Engine.Launch(Dir); }
        catch (Exception e) { Log.Write("Launch failed: " + e.Message); }
    }
    // Le verre n'apparaît dans le shell qu'avec le thème automatique (ou un thème personnalisé).
    public static bool GlassApplies => Options.AutoTheme || Options.Theme == "custom";
}
