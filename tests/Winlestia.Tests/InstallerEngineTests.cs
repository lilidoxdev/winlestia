// Banc de l'installateur, entièrement en bac à sable : dossiers sous %TEMP%, clé HKCU\Software\WinlestiaTest, faux système.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using WinlestiaSetup;

namespace Winlestia.Tests;

sealed class FakeSystem : ISystem
{
    public readonly List<string> Calls = new();
    public readonly HashSet<string> Tasks = new();
    public string Bin = "", TerminalState = "", StopMark = "";
    public long? Free = long.MaxValue;
    public int CloseCode, TaskCreateCode;
    public string? Running;
    public bool Elevated;
    public bool IsElevated => Elevated;
    public bool RecycleRefused, RecycleCut, StartFails;
    public string RescuedFlag = "";
    public Func<string, string, int>? Child;
    public Func<string, long?>? FreeFor;
    public int RunWait(string file, string args, string workDir)
    {
        Calls.Add("wait " + Path.GetFileName(file) + " " + args);
        return Child?.Invoke(file, args) ?? 0;
    }
    public readonly List<string> ElevatedFiles = new();
    public bool IsRunning(string dir) => dir == Running;

    public (int Code, string Output) Run(string file, string args, int timeoutMs)
    {
        Calls.Add(Path.GetFileName(file) + " " + args);
        // Comme le vrai backend : la restauration demandée retire Fichiers et pose le témoin.
        if (args == "--restore-taskbar" && RescuedFlag.Length > 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RescuedFlag)!);
            File.WriteAllText(RescuedFlag, "");
        }
        if (file == "schtasks.exe")
        {
            var name = args.Split(' ')[2];
            if (args.StartsWith("/query")) return (Tasks.Contains(name) ? 0 : 1, "");
            if (args.StartsWith("/delete")) { Tasks.Remove(name); return (0, ""); }
            if (TaskCreateCode == 0) Tasks.Add(name);
            return (TaskCreateCode, "refused");
        }
        if (args.Contains("Close-Winlestia"))
        {
            if (StopMark.Length > 0) { Directory.CreateDirectory(Path.GetDirectoryName(StopMark)!); File.WriteAllText(StopMark, ""); }
            if (CloseCode == 0) Running = null;
            return (CloseCode, CloseCode == 0 ? "" : "still running");
        }
        if (args.Contains("install.py"))
        {
            if (args.Contains("--restore")) File.Delete(TerminalState);
            else { Directory.CreateDirectory(Path.GetDirectoryName(TerminalState)!); File.WriteAllText(TerminalState, "{}"); }
        }
        return (0, "");
    }
    public int RunElevated(string file, string args) { ElevatedFiles.Add(file);
        Calls.Add("elevated " + Path.GetFileName(file) + " " + args); return 0; }
    public void Start(string file, string args, string workDir)
    {
        if (StartFails) throw new System.ComponentModel.Win32Exception(2);
        Calls.Add("start " + Path.GetFileName(file) + " " + args);
    }
    public void Shortcut(string lnk, string target, string args, string workDir)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
        File.WriteAllText(lnk, target);
    }
    public string ShortcutTarget(string lnk) => File.ReadAllText(lnk);
    public bool Recycle(string path)
    {
        if (RecycleCut) throw new PowerCutException();
        if (RecycleRefused) return false;
        Directory.CreateDirectory(Bin);
        var to = Path.Combine(Bin, Guid.NewGuid().ToString("N"));
        if (Directory.Exists(path)) Directory.Move(path, to); else if (File.Exists(path)) File.Move(path, to);
        return true;
    }
    public long? FreeSpace(string dir) => FreeFor != null ? FreeFor(dir) : Free;
    public bool IsLocalFixed(string dir) => !dir.StartsWith(@"\\");
    public void EnvironmentChanged() => Calls.Add("environment");
    public bool EnsureExplorer() => true;
}

sealed class Sandbox : IDisposable
{
    const string Own = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Winlestia";
    const string Inno = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{8E2B7C41-5F1A-4F7B-9C3D-6A2E0D5B7C18}_is1";
    public readonly string Root = Path.Combine(Path.GetTempPath(), "wl-setup-tests", Guid.NewGuid().ToString("N")[..10]);
    readonly string _key = @"Software\WinlestiaTest\setup-" + Guid.NewGuid().ToString("N");
    public readonly RegistryKey Hkcu;
    public readonly FakeSystem Sys = new();
    public Action<string>? Fault;
    public string Version = "2.0.0";
    public bool WithPayload = true;
    public Version Os = new(10, 0, 26100);
    public System.Runtime.InteropServices.Architecture Arch = System.Runtime.InteropServices.Architecture.X64;

    public Sandbox()
    {
        Directory.CreateDirectory(Root);
        Hkcu = Registry.CurrentUser.CreateSubKey(_key);
        Sys.Bin = P("Bin");
        Sys.RescuedFlag = P(@"Local\Winlestia\Files\handler-rescued.flag");
        Sys.StopMark = P(@"Local\Panneaux\arret-voulu");
        Sys.TerminalState = P(@"Local\Winlestia\terminal-backup\state.json");
    }

    public string P(string rel) => Path.Combine(Root, rel);
    public string DefaultDir => P(@"Local\Programs\Winlestia");
    public SystemEnv Env => new()
    {
        LocalAppData = P("Local"), StartMenuPrograms = P("Menu"), Desktop = P("Desk"), Temp = P("Temp"), ProgramFiles = P("PF"),
        OsVersion = Os, OsArchitecture = Arch, UserName = "testeur", SelfExe = Write("self.exe", "stub"), Version = Version, Hkcu = Hkcu,
        Sys = Sys,
        TaskName = "WinlestiaTest", ForbiddenRoots = new[] { P("Win") },
        LockName = @"Local\WinlestiaTest-" + Path.GetFileName(Root), PersonalFolders = new[] { P("Docs perso") }, Fault = n =>
        Fault?.Invoke(n),
        Payload = () => WithPayload ? Zip(Version) : null,
    };
    public InstallEngine Engine => new(Env);
    /// <summary>Même bac à sable, l'installateur étant lancé depuis ce chemin.</summary>
    public SystemEnv EnvFrom(string self)
    {
        var e = Env;
        return new SystemEnv
        {
            OsVersion = e.OsVersion, OsArchitecture = e.OsArchitecture,
            LocalAppData = e.LocalAppData, StartMenuPrograms = e.StartMenuPrograms, Desktop = e.Desktop, Temp = e.Temp,
            ProgramFiles = e.ProgramFiles, UserName = e.UserName, SelfExe = self, Version = e.Version, Hkcu = e.Hkcu, Sys = e.Sys,
            TaskName = e.TaskName, ForbiddenRoots = e.ForbiddenRoots, LockName = e.LockName, Payload = e.Payload,
        };
    }

    public static readonly string[] Files =
    {
        @"Glass-v5\Winlestia.exe", @"Glass-v5\Winlestia.Files.exe", @"Glass-v5\cli\winlestia.exe",
        @"Glass-v5\RETABLIR_BARRE_WINDOWS.exe", @"Glass-v5\Sensors\Winlestia.Sensors.exe",
        @"Caelestia-Windows\.venv\Scripts\python.exe", @"Caelestia-Windows\app_main.py", @"Winlestia-Terminal\install.py",
        @"Winlestia-Terminal\palette.json", @"Winjets\builtin\a\widget.json",
        @"wallpapers\a.png", @"wallpapers\b.jpg", @"Glass-v5\caelestia.enabled", @"Winlestia-Terminal\clink_settings",
        "Close-Winlestia.ps1", "Restore-FolderHandler.ps1",
    };

    static Stream Zip(string version)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var rel in Files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(rel.Replace('\\', '/')).Open());
                writer.Write(rel + " " + version);
            }
        stream.Position = 0;
        return stream;
    }

    public string Write(string rel, string text)
    {
        var path = P(rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path)) File.WriteAllText(path, text);
        return path;
    }

    public string Read(string dir, string rel) => File.ReadAllText(Path.Combine(dir, rel));

    public void Put(string dir, string rel, string text)
    {
        var path = Path.Combine(dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>Ancienne installation factice : "inno" ou "wpf", avec des fichiers d'exécution et de l'utilisateur.</summary>
    public string Old(string kind, string? dir = null)
    {
        dir ??= DefaultDir;
        foreach (var rel in Files) Put(dir, rel, rel + " 1.0.0");
        foreach (var rel in new[] { @"Glass-v5\old-only.dll", @"Glass-v5\lyrics\a.lrc", @"Winlestia-Terminal\backups\b.txt",
            @"Winlestia-Terminal\clink_settings", "mes-notes.txt" }) Put(dir, rel, rel);
        Put(dir, @"Winlestia-Terminal\palette.json", "mine");
        using var key = Hkcu.CreateSubKey(kind == "inno" ? Inno : Own);
        key.SetValue("DisplayName", "Winlestia");
        key.SetValue("DisplayVersion", "1.0.0");
        key.SetValue(kind == "inno" ? "Inno Setup: App Path" : "InstallLocation", dir);
        if (kind == "inno") { Put(dir, "unins000.exe", "u"); Put(dir, "unins000.dat", "u"); }
        else File.WriteAllLines(Path.Combine(dir, "install-manifest.txt"), Files.Append(@"Glass-v5\old-only.dll"));
        return dir;
    }

    public static string Snapshot(string dir)
    {
        if (!Directory.Exists(dir)) return "absent";
        var text = new StringBuilder();
        foreach (var path in Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories).OrderBy(p => p))
            text.Append(Path.GetRelativePath(dir, path)).Append(' ')
                .AppendLine(File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : "dir");
        return text.ToString();
    }

    public Task<InstallResult> Install(InstallOptions? o = null, CancellationToken c = default, string? dir = null)
    {
        var engine = Engine;
        o ??= engine.ReadOptions();
        if (dir != null) o.InstallDir = dir;
        return engine.InstallAsync(o, null, c);
    }

    public void Dispose()
    {
        Hkcu.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_key, false);
        if (!Directory.Exists(Root)) return;
        // Les jonctions des essais d'abord : seul le lien part.
        var links = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 };
        foreach (var dir in new DirectoryInfo(Root).EnumerateDirectories("*", links)
            .Where(d => (d.Attributes & FileAttributes.ReparsePoint) != 0).ToList()) dir.Delete();
        Directory.Delete(Root, true);
    }
}

public partial class InstallerEngineTests
{
    const string Own = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Winlestia";
    static string ExePath(string dir) => Path.Combine(dir, @"Glass-v5\Winlestia.exe");

    [Fact]
    public async Task Fresh_install_writes_files_settings_path_task_and_uninstall_entry()
    {
        using var box = new Sandbox();
        using (var env = box.Hkcu.CreateSubKey("Environment"))
            env.SetValue("Path", @"%USERPROFILE%\bin;C:\x", RegistryValueKind.ExpandString);
        var result = await box.Install();
        Assert.True(result.Ok, result.Code + " " + result.Detail);
        Assert.Equal("", string.Join(" | ", result.Warnings));
        var dir = box.DefaultDir;
        Assert.True(File.Exists(ExePath(dir)));
        Assert.True(File.Exists(Path.Combine(dir, @"Setup\WinlestiaSetup.exe")));
        Assert.False(Directory.Exists(Path.Combine(dir, ".winlestia-tx")));
        Assert.Contains("WinlestiaTest", box.Sys.Tasks);
        using var path = box.Hkcu.OpenSubKey("Environment")!;
        Assert.Equal(RegistryValueKind.ExpandString, path.GetValueKind("Path"));
        Assert.Equal(@"%USERPROFILE%\bin;C:\x;" + Path.Combine(dir, @"Glass-v5\cli"),
            path.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames));
        using var key = box.Hkcu.OpenSubKey(Own)!;
        Assert.EndsWith("--uninstall --silent", (string)key.GetValue("QuietUninstallString")!);
        Assert.Contains("testeur", box.Read(box.P(@"Local\Panneaux"), "profil.json"));
        Assert.True(File.Exists(box.P(@"Desk\Winlestia.lnk")));
    }

    [Theory]
    [InlineData("inno")]
    [InlineData("wpf")]
    public async Task Update_keeps_runtime_files_choices_and_preferences(string kind)
    {
        var origin = kind == "inno" ? InstallOrigin.Inno : InstallOrigin.Wpf;
        using var box = new Sandbox();
        var dir = box.Old(kind);
        box.Put(box.P(@"Local\Panneaux"), "preferences-glass.json", "{\"Pill\":false,\"Mine\":1,}");
        var found = box.Engine.Detect()!;
        Assert.Equal((origin, VersionRelation.Older, "1.0.0"), (found.Origin, found.Relation, found.Version));
        var options = box.Engine.ReadOptions();
        Assert.False(options.StartWithWindows);
        Assert.False(options.AddCliToPath);
        Assert.False(options.DesktopShortcut);
        Assert.False(options.Pill);
        var result = await box.Install(options);
        Assert.True(result.Ok, result.Code + " " + result.Detail);
        Assert.Equal(@"Glass-v5\Winlestia.exe 2.0.0", box.Read(dir, @"Glass-v5\Winlestia.exe"));
        Assert.Equal("mine", box.Read(dir, @"Winlestia-Terminal\palette.json"));
        foreach (var rel in new[] { @"Glass-v5\lyrics\a.lrc", @"Winlestia-Terminal\backups\b.txt",
            @"Winlestia-Terminal\clink_settings", "mes-notes.txt" }) Assert.True(File.Exists(Path.Combine(dir, rel)), rel);
        Assert.False(File.Exists(Path.Combine(dir, @"Glass-v5\old-only.dll")));
        Assert.False(File.Exists(Path.Combine(dir, "unins000.exe")));
        Assert.Empty(box.Sys.Tasks);
        Assert.Equal("{\"Pill\":false,\"Mine\":1,}", box.Read(box.P(@"Local\Panneaux"), "preferences-glass.json"));
        Assert.Null(box.Hkcu.OpenSubKey("Environment"));
        Assert.Equal(InstallOrigin.Wpf, box.Engine.Detect()!.Origin);
    }

    [Fact]
    public async Task Changed_choices_are_written_without_losing_other_preferences()
    {
        using var box = new Sandbox();
        box.Old("wpf");
        box.Put(box.P(@"Local\Panneaux"), "preferences-glass.json", "{\"Mine\":1,}");
        var o = box.Engine.ReadOptions();
        (o.Pill, o.FilesReplacesExplorer, o.GlassStyle, o.Theme, o.Language) = (false, false, "givre", "sakura", "es");
        Assert.True((await box.Install(o)).Ok);
        var prefs = box.Read(box.P(@"Local\Panneaux"), "preferences-glass.json");
        foreach (var part in new[] { "\"Mine\": 1", "\"Pill\": false", "\"FilesDefaultHandler\": false",
            "\"FilesDefaultsMigrated\": true", "\"GlassStyle\": \"givre\"", "\"Theme\": \"sakura\"" }) Assert.Contains(part, prefs);
        Assert.Contains("\"es\"", box.Read(box.P(@"Local\Panneaux\Caelestia"), "language.json"));
        Assert.Contains(box.Sys.Calls, c => c.Contains("Winlestia.Files.exe --restore"));
    }

    [Fact]
    public async Task Refused_task_is_a_warning_and_keeps_the_old_autostart()
    {
        using var box = new Sandbox();
        box.Sys.TaskCreateCode = 1;
        var result = await box.Install();
        Assert.True(result.Ok, result.Code + " " + result.Detail);
        Assert.Contains("schtasks", string.Join(" | ", result.Warnings));
    }

    [Fact]
    public async Task Repair_restores_damaged_files_in_an_accented_folder()
    {
        using var box = new Sandbox();
        var dir = box.P(@"Mes programmes é à\Winlestia bureau");
        Assert.True((await box.Install(dir: dir)).Ok);
        File.Delete(ExePath(dir));
        box.Put(dir, @"Caelestia-Windows\app_main.py", "broken");
        box.Put(dir, "perso.txt", "p");
        var result = await box.Engine.RepairAsync(box.Engine.ReadOptions(), null, default);
        Assert.True(result.Ok, result.Code + " " + result.Detail);
        Assert.True(File.Exists(ExePath(dir)));
        Assert.Equal(@"Caelestia-Windows\app_main.py 2.0.0", box.Read(dir, @"Caelestia-Windows\app_main.py"));
        Assert.Equal("p", box.Read(dir, "perso.txt"));
    }

    [Theory]
    [InlineData("inno")]
    [InlineData("wpf")]
    public async Task Cancel_or_disk_full_at_any_point_leaves_the_old_install_identical(string kind)
    {
        var points = new[] { "step:copy", "extract:" + Sandbox.Files[0], "extract:" + Sandbox.Files[^1], "step:close",
            "step:backup", "swap:0", "swap:7", "swap:20", "verify" };
        foreach (var point in points)
            foreach (var full in new[] { false, true })
            {
                using var box = new Sandbox();
                var dir = box.Old(kind);
                var before = Sandbox.Snapshot(dir);
                using var cancel = new CancellationTokenSource();
                var reached = false;
                box.Fault = name =>
                {
                    if (name != point) return;
                    reached = true;
                    if (full) throw new IOException("disk full", unchecked((int)0x80070070));
                    cancel.Cancel();
                    cancel.Token.ThrowIfCancellationRequested();
                };
                var result = await box.Install(c: cancel.Token);
                Assert.True(reached, point);
                Assert.Equal(full ? InstallOutcome.FailedRestored : InstallOutcome.Cancelled, result.Outcome);
                Assert.Equal(before, Sandbox.Snapshot(dir));
            }
    }

    [Fact]
    public async Task Power_cut_at_every_move_is_undone_by_the_next_run()
    {
        for (var move = 0; ; move++)
        {
            using var box = new Sandbox();
            var dir = box.Old("inno");
            var before = Sandbox.Snapshot(dir);
            var cut = false;
            box.Fault = name => { if (name == "swap:" + move) { cut = true; throw new PowerCutException(); } };
            try { await box.Install(); }
            catch (PowerCutException) { }
            if (!cut) { Assert.True(move > 20); return; }
            box.Fault = null;
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            Assert.Equal(InstallOutcome.Cancelled, (await box.Install(c: cancel.Token)).Outcome);
            Assert.Equal(before, Sandbox.Snapshot(dir));
        }
    }

    [Fact]
    public async Task Locked_file_refused_close_and_full_disk_change_nothing()
    {
        using var box = new Sandbox();
        var dir = box.Old("wpf");
        var before = Sandbox.Snapshot(dir);
        using (new FileStream(ExePath(dir), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var locked = await box.Install();
            Assert.Equal(("err.locked", ExePath(dir)), (locked.Code, locked.Detail));
        }
        Assert.Equal(before, Sandbox.Snapshot(dir));
        box.Sys.CloseCode = 1;
        Assert.Equal("err.close", (await box.Install()).Code);
        box.Sys.CloseCode = 0;
        box.Sys.Free = 10;
        Assert.Equal("err.space", (await box.Install()).Code);
        Assert.Equal(before, Sandbox.Snapshot(dir));
    }

    [Fact]
    public async Task Fresh_install_that_fails_leaves_no_folder()
    {
        using var box = new Sandbox();
        box.Fault = n => { if (n == "verify") throw new IOException("x"); };
        Assert.Equal(InstallOutcome.FailedRestored, (await box.Install()).Outcome);
        Assert.False(Directory.Exists(box.DefaultDir));
        Assert.Null(box.Hkcu.OpenSubKey(Own));
    }

    [Fact]
    public void Folders_holding_other_files_system_folders_and_network_paths_are_refused()
    {
        using var box = new Sandbox();
        box.Write(@"Docs\lettre.txt", "x");
        var engine = box.Engine;
        Assert.Equal(FolderProblem.NotEmpty, engine.ValidateFolder(box.P("Docs")).Problem);
        Assert.Equal(FolderProblem.ProtectedLocation, engine.ValidateFolder(box.P(@"Win\Winlestia")).Problem);
        Assert.Equal(FolderProblem.ProtectedLocation, engine.ValidateFolder(box.P("Desk")).Problem);
        Assert.Equal(FolderProblem.NotLocalFixed, engine.ValidateFolder(@"\\serveur\partage\w").Problem);
        Assert.Equal(FolderProblem.TooShallow, engine.ValidateFolder(@"C:\").Problem);
        Assert.Equal(FolderProblem.Invalid, engine.ValidateFolder("relatif").Problem);
        Assert.True(engine.ValidateFolder(box.P(@"Neuf\Winlestia")).Ok);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Uninstall_removes_the_program_and_keeps_or_recycles_data(bool removeData)
    {
        using var box = new Sandbox();
        var dir = box.P(@"Ailleurs\Winlestia");
        var o = box.Engine.ReadOptions();
        o.InstallDir = dir;
        o.IntegrateTerminal = true;
        Assert.True((await box.Install(o)).Ok);
        box.Put(dir, "perso.txt", "p");
        box.Put(dir, @"Glass-v5\perso.dll", "p");
        box.Put(dir, @"Glass-v5\lyrics\a.lrc", "l");
        box.Write(@"PF\Winlestia\Sensors\Winlestia.Sensors.exe", "s");
        box.Write(@"Local\Panneaux\data.json", "{}");
        var u = box.Engine.ReadOptions();
        u.RemoveData = removeData;
        var result = await box.Engine.UninstallAsync(u, null, default);
        Assert.True(result.Ok, result.Code + " " + result.Detail);
        Assert.False(File.Exists(ExePath(dir)));
        Assert.False(Directory.Exists(Path.Combine(dir, "Caelestia-Windows")));
        Assert.True(File.Exists(Path.Combine(dir, "perso.txt")));
        Assert.True(File.Exists(Path.Combine(dir, @"Glass-v5\perso.dll")));
        Assert.Equal(!removeData, File.Exists(Path.Combine(dir, @"Glass-v5\lyrics\a.lrc")));
        Assert.Equal(!removeData, File.Exists(box.P(@"Local\Panneaux\data.json")));
        Assert.Empty(box.Sys.Tasks);
        Assert.Null(box.Hkcu.OpenSubKey(Own));
        Assert.False(File.Exists(box.P(@"Desk\Winlestia.lnk")));
        using var env = box.Hkcu.OpenSubKey("Environment")!;
        Assert.Equal("", env.GetValue("Path"));
        foreach (var call in new[] { "--restore-taskbar", "Winlestia.Files.exe --restore", "install.py\" --restore",
            "elevated Winlestia.Sensors.exe uninstall", "Restore-FolderHandler" })
            Assert.Contains(box.Sys.Calls, c => c.Contains(call));
    }

    [Fact]
    public async Task Uninstall_refuses_a_folder_that_is_not_ours()
    {
        using var box = new Sandbox();
        box.Write(@"Docs\lettre.txt", "x");
        var o = box.Engine.ReadOptions();
        o.InstallDir = box.P("Docs");
        Assert.Equal("err.notours", (await box.Engine.UninstallAsync(o, null, default)).Code);
        Assert.True(File.Exists(box.P(@"Docs\lettre.txt")));
    }

    static int Silent(Sandbox box, params string[] args)
    {
        var env = box.Env;
        return SetupEntry.Run(new InstallEngine(env), env, SilentArgs.Parse(args));
    }

    [Fact]
    public void Silent_mode_returns_documented_exit_codes()
    {
        using var box = new Sandbox();
        var dir = box.P(@"Avec des espaces\Winlestia");
        Assert.Equal(dir, SilentArgs.Parse(("/S /D=" + dir).Split(' ')).Dir);
        Assert.Equal(ExitCodes.BadArguments, Silent(box, "/S", "--nimporte"));
        Assert.Equal(ExitCodes.Ok, Silent(box, ("/S /D=" + dir).Split(' ')));
        Assert.True(File.Exists(ExePath(dir)));
        box.Version = "1.5.0";
        Assert.Equal(ExitCodes.Downgrade, Silent(box, "--silent"));
        Assert.Equal(ExitCodes.Ok, Silent(box, "--silent", "--allow-downgrade"));
        box.WithPayload = false;
        Assert.Equal(ExitCodes.NoPayload, Silent(box, "--silent"));
        Assert.Equal(ExitCodes.Ok, Silent(box, "--uninstall", "--silent"));
        Assert.False(File.Exists(ExePath(dir)));
    }
}
