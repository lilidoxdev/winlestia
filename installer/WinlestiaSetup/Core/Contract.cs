// Contrat entre le moteur d'installation et l'interface. Sans WPF : les tests compilent ces fichiers par lien.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WinlestiaSetup;

sealed record InstallOptions
{
    public static readonly string[] GlassStyles = { "clair", "givre", "profond", "actuel" };
    public static readonly string[] Themes =
    {
        "shell", "shell-dark", "nuit", "amethyste", "emeraude", "cuivre", "graphite", "sakura", "calque",
        "encre", "affiche", "brume", "bento", "neon", "retro", "suisse", "zen", "custom",
    };
    public static readonly string[] Languages = { "auto", "fr", "en", "es", "ru" };

    public string InstallDir { get; set; } = "";
    public bool StartWithWindows { get; set; } = true;
    public bool FilesReplacesExplorer { get; set; } = true;
    /// <summary>L'utilisateur a actionné lui-même ce choix : il lève le témoin d'un secours antérieur.</summary>
    public bool FilesChosen { get; set; }
    public string GlassStyle { get; set; } = "profond";
    public string Theme { get; set; } = "nuit";
    public string Language { get; set; } = "auto";
    public bool DesktopShortcut { get; set; } = true;
    public bool StartMenuShortcut { get; set; } = true;
    public bool AddCliToPath { get; set; } = true;
    public bool IntegrateTerminal { get; set; }
    public string UserName { get; set; } = "";
    public bool ReplaceTaskbar { get; set; } = true;
    public bool Dock { get; set; } = true;
    public bool Pill { get; set; } = true;
    public bool SocialRail { get; set; } = true;
    public bool BookmarksRail { get; set; } = true;
    /// <summary>Thème automatique (couleurs du fond d'écran) ; le verre n'apparaît qu'avec lui.</summary>
    public bool AutoTheme { get; set; }
    /// <summary>Désinstallation seulement : envoie aussi les données à la Corbeille.</summary>
    public bool RemoveData { get; set; }
}

enum InstallOrigin { Inno, Wpf, DeployLocal }

/// <summary>Version installée comparée à celle du paquet.</summary>
enum VersionRelation { Older, Same, Newer, Unknown }

sealed record DetectedInstall(string Version, string Path, InstallOrigin Origin, VersionRelation Relation);

/// <summary>Octets. Free est nul si le volume est illisible.</summary>
sealed record DiskSpace(long Required, long? Free)
{
    public bool Enough => Free is null || Free >= Required;
}

enum FolderProblem { None, Invalid, NotLocalFixed, TooShallow, ProtectedLocation, NotEmpty, NotWritable, TooLong }

sealed record FolderCheck(FolderProblem Problem, string Reason)
{
    public bool Ok => Problem == FolderProblem.None;
}

/// <summary>Step : close, backup, copy, config, terminal, task, shortcuts, registry, stamp,
/// restore, utask, stop, undo, uregistry, ushortcuts, files, verify. Fraction : 0 à 1, sur l'ensemble.</summary>
sealed record InstallProgress(string Step, double Fraction, bool CanCancel);

enum InstallOutcome { Succeeded, Cancelled, FailedRestored, FailedPartial }

/// <summary>Code : clé stable ("ok", "cancelled", "err.locked"...) ; Detail : chemin ou texte technique.</summary>
sealed record InstallResult(InstallOutcome Outcome, string Code, string Message, string Detail,
    IReadOnlyList<string> Warnings, IReadOnlyList<string> Journal)
{
    public bool Ok => Outcome == InstallOutcome.Succeeded;
}

sealed partial class InstallEngine
{
    public DetectedInstall? Detect() => DetectCore();
    /// <summary>Valeurs initiales : celles en place, sinon les défauts.</summary>
    public InstallOptions ReadOptions() => ReadOptionsCore();
    public bool SystemSupported => _env.OsVersion.Build >= 22000
        && _env.OsArchitecture == System.Runtime.InteropServices.Architecture.X64;

    public bool HasPayload()
    {
        using var s = _env.Payload();
        return s != null;
    }
    public void Launch(string installDir) => LaunchCore(installDir);
    public FolderCheck ValidateFolder(string dir) => ValidateFolderCore(dir);
    public DiskSpace GetDiskSpace(string dir) => DiskSpaceCore(dir);

    public Task<InstallResult> InstallAsync(InstallOptions options, IProgress<InstallProgress>? progress,
        CancellationToken cancel) => Task.Run(() => Install(options, progress, cancel, repair: false));
    public Task<InstallResult> RepairAsync(InstallOptions options, IProgress<InstallProgress>? progress,
        CancellationToken cancel) => Task.Run(() => Install(options, progress, cancel, repair: true));
    public Task<InstallResult> UninstallAsync(InstallOptions options, IProgress<InstallProgress>? progress,
        CancellationToken cancel) => Task.Run(() => Uninstall(options, progress, cancel));
}
