// Tout ce que le moteur touche hors de lui-même. Les tests remplacent les racines et ISystem par le constructeur interne.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace WinlestiaSetup;

interface ISystem
{
    (int Code, string Output) Run(string file, string args, int timeoutMs);
    int RunElevated(string file, string args);
    void Start(string file, string args, string workDir);
    /// <summary>Lance et attend la fin, sans canal hérité par les processus qu'il démarre. Rend le code de sortie.</summary>
    int RunWait(string file, string args, string workDir);
    void Shortcut(string lnk, string target, string args, string workDir);
    string ShortcutTarget(string lnk);
    bool Recycle(string path);
    long? FreeSpace(string dir);
    bool IsLocalFixed(string dir);
    void EnvironmentChanged();
    /// <summary>Faux si la barre des tâches n'est pas revenue.</summary>
    bool EnsureExplorer();
    /// <summary>Vrai si le moteur de Winlestia installé dans ce dossier tourne.</summary>
    bool IsRunning(string dir);
    bool IsElevated { get; }
}

/// <summary>Coupure de courant simulée : jamais rattrapée, donc ni retour arrière ni nettoyage.</summary>
sealed class PowerCutException : Exception { }

sealed partial class SystemEnv
{
    public required string LocalAppData { get; init; }
    public required string StartMenuPrograms { get; init; }
    public required string Desktop { get; init; }
    public required string Temp { get; init; }
    public required string ProgramFiles { get; init; }
    public required string UserName { get; init; }
    public required string SelfExe { get; init; }
    public required string Version { get; init; }
    public required RegistryKey Hkcu { get; init; }
    public required ISystem Sys { get; init; }
    public required Func<Stream?> Payload { get; init; }
    public string TaskName { get; init; } = "WinlestiaShell";
    public string[] ForbiddenRoots { get; init; } = Array.Empty<string>();
    /// <summary>Un seul installateur à la fois : mutex nommé, propre à l'utilisateur.</summary>
    public string LockName { get; init; } = @"Global\WinlestiaSetupEngine-" + Environment.UserName;
    /// <summary>Dossiers personnels : refusés eux-mêmes comme dossier d'installation, même vides.</summary>
    public string[] PersonalFolders { get; init; } = Array.Empty<string>();
    /// <summary>Point d'injection de pannes (tests) : "step:close", "extract:rel", "swap:12", "verify".</summary>
    public Action<string>? Fault { get; init; }
    public Version OsVersion { get; init; } = Environment.OSVersion.Version;
    /// <summary>Architecture du système, pas du processus : un ARM64 qui émule x64 répond Arm64.</summary>
    public Architecture OsArchitecture { get; init; } = RuntimeInformation.OSArchitecture;
    public Func<string, string> Label { get; set; } =
        key => key switch
        {
            "sc.restore" => "Restaurer la barre Windows",
            "warn.kept" => "La Corbeille a refusé les anciens fichiers, gardés dans {0} ({1} Mo) : vous pouvez les supprimer.",
            _ => "Désinstaller Winlestia",
        };

    public string DefaultDir => Path.Combine(LocalAppData, "Programs", "Winlestia");
    public string DataDir => Path.Combine(LocalAppData, "Panneaux");
    public string PrefsPath => Path.Combine(DataDir, "preferences-glass.json");

    static partial void Localize(SystemEnv env);

    public static SystemEnv Real()
    {
        string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var asm = Assembly.GetExecutingAssembly();
        var version = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? asm.GetName().Version!.ToString(3);
        var env = new SystemEnv
        {
            LocalAppData = Folder(Environment.SpecialFolder.LocalApplicationData),
            StartMenuPrograms = Folder(Environment.SpecialFolder.Programs),
            Desktop = Folder(Environment.SpecialFolder.DesktopDirectory),
            Temp = Path.GetTempPath(),
            ProgramFiles = Folder(Environment.SpecialFolder.ProgramFiles),
            UserName = Environment.UserName,
            SelfExe = Environment.ProcessPath!,
            Version = version,
            Hkcu = Registry.CurrentUser,
            Sys = new RealSystem(),
            Payload = () => asm.GetManifestResourceStream("payload.zip"),
            PersonalFolders = new[] { Folder(Environment.SpecialFolder.UserProfile), Folder(Environment.SpecialFolder.MyDocuments),
                Folder(Environment.SpecialFolder.MyPictures), Folder(Environment.SpecialFolder.MyMusic),
                Folder(Environment.SpecialFolder.MyVideos),
                Path.Combine(Folder(Environment.SpecialFolder.UserProfile), "Downloads") },
            ForbiddenRoots = new[] { Folder(Environment.SpecialFolder.Windows), Folder(Environment.SpecialFolder.ProgramFiles),
                Folder(Environment.SpecialFolder.ProgramFilesX86), Folder(Environment.SpecialFolder.CommonApplicationData) },
        };
        Localize(env);
        return env;
    }
}

sealed class RealSystem : ISystem
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, string l, int flags, int timeout, out IntPtr result);

    static string System32(string name) => Path.Combine(Environment.SystemDirectory, name);

    public (int Code, string Output) Run(string file, string args, int timeoutMs)
    {
        if (file is "schtasks.exe") file = System32(file);
        if (file is "powershell.exe") file = System32(@"WindowsPowerShell\v1.0\powershell.exe");
        var info = new ProcessStartInfo(file, args)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(info)!;
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) return (-1, "timeout");
        return (p.ExitCode, (output.Result + error.Result).Trim());
    }

    public bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public bool IsRunning(string dir)
    {
        var glass = Path.GetFullPath(Path.Combine(dir, "Glass-v5"));
        return new[] { "Winlestia", "Panneaux.Glass" }.SelectMany(Process.GetProcessesByName).Any(p =>
        {
            // Même nom pour cli\winlestia.exe : seul le moteur, directement dans Glass-v5, compte.
            try { return string.Equals(Path.GetDirectoryName(p.MainModule!.FileName), glass, StringComparison.OrdinalIgnoreCase); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
        });
    }

    public int RunElevated(string file, string args)
    {
        var elevated = IsElevated;
        var info = new ProcessStartInfo(file, args) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
        if (!elevated) info.Verb = "runas";
        using var p = Process.Start(info)!;
        return p.WaitForExit(120000) ? p.ExitCode : -1;
    }

    public void Start(string file, string args, string workDir) =>
        Process.Start(new ProcessStartInfo(file, args)
        { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workDir });

    public int RunWait(string file, string args, string workDir)
    {
        using var p = Process.Start(new ProcessStartInfo(file, args)
        { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workDir })!;
        p.WaitForExit();
        return p.ExitCode;
    }

    static dynamic Link(string lnk)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        return shell.CreateShortcut(lnk);
    }

    public void Shortcut(string lnk, string target, string args, string workDir)
    {
        var s = Link(lnk);
        s.TargetPath = target; s.Arguments = args; s.WorkingDirectory = workDir; s.IconLocation = target + ",0"; s.Save();
    }

    public string ShortcutTarget(string lnk)
    {
        try { return (string)Link(lnk).TargetPath; } catch (Exception) { return ""; }
    }

    public bool IsLocalFixed(string dir)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dir));
            return !string.IsNullOrEmpty(root) && !root.StartsWith(@"\\") && new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    public long? FreeSpace(string dir)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    public bool Recycle(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) return true;
        return IsLocalFixed(path) && RecycleBin.TryRecycle(path);
    }

    public void EnvironmentChanged() =>
        SendMessageTimeout((IntPtr)0xFFFF, 0x1A, IntPtr.Zero, "Environment", 2, 3000, out _);

    // Shell_TrayWnd est la fenêtre de la barre des tâches : si elle manque, le shell n'est pas revenu, donc explorer.exe est relancé.
    public bool EnsureExplorer()
    {
        static bool Wait(int ms)
        {
            var end = DateTime.UtcNow.AddMilliseconds(ms);
            while (FindWindow("Shell_TrayWnd", null) == IntPtr.Zero && DateTime.UtcNow < end) System.Threading.Thread.Sleep(250);
            return FindWindow("Shell_TrayWnd", null) != IntPtr.Zero;
        }
        if (Wait(6000)) return true;
        foreach (var p in Process.GetProcessesByName("explorer").ToArray())
        {
            try { p.Kill(); p.WaitForExit(3000); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Process.Start(new ProcessStartInfo(Path.Combine(windows, "explorer.exe")) { UseShellExecute = true });
        return Wait(15000);
    }
}
