// Relecture du moteur : coupures pendant la purge, fichiers livrés « protégés », verrou, anciens fichiers, relance, capteurs.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using WinlestiaSetup;

namespace Winlestia.Tests;

public partial class InstallerEngineTests
{
    static async Task Recover(Sandbox box)
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Equal(InstallOutcome.Cancelled, (await box.Install(c: cancel.Token)).Outcome);
    }

    static bool Somewhere(string dir, string name) =>
        Directory.Exists(dir) && Directory.EnumerateFiles(dir, name, SearchOption.AllDirectories).Any();

    static void NoLeftover(string dir) => Assert.Empty(Directory.GetDirectories(dir, ".winlestia-*"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Power_cut_at_every_deletion_keeps_the_outcome(bool rolledBack)
    {
        for (var n = 0; ; n++)
        {
            using var box = new Sandbox();
            var dir = box.Old("wpf");
            var before = Sandbox.Snapshot(dir);
            var cut = false;
            box.Fault = name =>
            {
                if (rolledBack && name == "verify") throw new IOException("x");
                if (!cut && name == "delete:" + n) { cut = true; throw new PowerCutException(); }
            };
            try { await box.Install(); }
            catch (PowerCutException) { }
            if (!cut) { Assert.True(n > 5, "deletions: " + n); return; }
            box.Fault = null;
            await Recover(box);
            NoLeftover(dir);
            if (rolledBack) Assert.Equal(before, Sandbox.Snapshot(dir));
            else
            {
                foreach (var rel in Sandbox.Files.Where(f => f.EndsWith(".exe")))
                    Assert.Equal(rel + " 2.0.0", box.Read(dir, rel));
            }
        }
    }

    [Fact]
    public async Task Shipped_runtime_files_leave_with_the_program_and_the_folder_can_be_reused()
    {
        using var box = new Sandbox();
        var dir = box.P(@"Ici\Winlestia");
        Assert.True((await box.Install(dir: dir)).Ok);
        var u = box.Engine.ReadOptions();
        Assert.True((await box.Engine.UninstallAsync(u, null, default)).Ok);
        Assert.False(Directory.Exists(dir));
        var again = await box.Install(dir: dir);
        Assert.True(again.Ok, again.Code + " " + again.Detail);
    }

    [Fact]
    public async Task Shipped_files_are_updated_unless_the_user_changed_them()
    {
        using var box = new Sandbox();
        var dir = box.P(@"Ici\Winlestia");
        Assert.True((await box.Install(dir: dir)).Ok);
        box.Put(dir, @"wallpapers\a.png", "mine");
        box.Put(dir, @"wallpapers\perso.png", "p");
        box.Version = "2.1.0";
        Assert.True((await box.Install()).Ok);
        Assert.Equal("mine", box.Read(dir, @"wallpapers\a.png"));
        Assert.Equal(@"wallpapers\b.jpg 2.1.0", box.Read(dir, @"wallpapers\b.jpg"));
        Assert.True((await box.Engine.UninstallAsync(box.Engine.ReadOptions(), null, default)).Ok);
        Assert.False(File.Exists(Path.Combine(dir, @"wallpapers\b.jpg")));
        Assert.Equal("mine", box.Read(dir, @"wallpapers\a.png"));
        Assert.Equal("p", box.Read(dir, @"wallpapers\perso.png"));
        var again = await box.Install(dir: dir);
        Assert.True(again.Ok, again.Code + " " + again.Detail);
    }

    [Fact]
    public async Task Inno_wallpapers_are_refreshed_and_the_old_ones_recycled()
    {
        using var box = new Sandbox();
        var dir = box.Old("inno");
        Assert.True((await box.Install()).Ok);
        Assert.Equal(@"wallpapers\b.jpg 2.0.0", box.Read(dir, @"wallpapers\b.jpg"));
        Assert.True(Somewhere(box.Sys.Bin, "b.jpg"));
    }

    [Fact]
    public async Task A_second_installer_touches_nothing()
    {
        using var box = new Sandbox();
        var dir = box.Old("wpf");
        box.Put(dir, @".winlestia-tx\new\x", "other installer at work");
        box.Put(dir, @"Setup\WinlestiaSetup.exe", "setup");
        var before = Sandbox.Snapshot(dir);
        using var held = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        var name = box.Env.LockName;
        var other = new Thread(() =>
        {
            using var mutex = new Mutex(false, name);
            mutex.WaitOne();
            held.Set();
            done.Wait();
            mutex.ReleaseMutex();
        });
        other.Start();
        held.Wait();
        try
        {
            Assert.Equal("err.busy", (await box.Install()).Code);
            Assert.Equal("err.busy", (await box.Engine.RepairAsync(box.Engine.ReadOptions(), null, default)).Code);
            Assert.Equal("err.busy", (await box.Engine.UninstallAsync(box.Engine.ReadOptions(), null, default)).Code);
            Assert.Equal(ExitCodes.Busy, Silent(box, "/S"));
            Assert.Equal(before, Sandbox.Snapshot(dir));
            // La désinstallation lancée depuis le dossier ne fait que copier puis relancer : elle ne prend pas le verrou.
            var env = box.EnvFrom(Path.Combine(dir, @"Setup\WinlestiaSetup.exe"));
            Assert.Equal(ExitCodes.Ok, SetupEntry.Run(new InstallEngine(env), env, SilentArgs.Parse(new[] { "--uninstall", "/S" })));
            Assert.Contains(box.Sys.Calls, c => c.StartsWith("wait WinlestiaSetup.exe --uninstall --silent --relocated"));
        }
        finally { done.Set(); other.Join(); }
        Assert.True((await box.Install()).Ok);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Old_files_that_could_not_be_recycled_are_never_deleted(bool powerCut)
    {
        using var box = new Sandbox();
        var dir = box.Old("inno");
        box.Put(dir, @"Glass-v5\perso.dll", "p");
        box.Sys.RecycleCut = powerCut;
        box.Sys.RecycleRefused = !powerCut;
        try { await box.Engine.UninstallAsync(box.Engine.ReadOptions(), null, default); }
        catch (PowerCutException) { }
        box.Sys.RecycleCut = false;
        box.Sys.RecycleRefused = true;
        var result = await box.Install(dir: dir);
        Assert.True(result.Ok, result.Code + " " + result.Detail);
        Assert.True(Somewhere(dir, "perso.dll"));
        if (powerCut) Assert.Contains("Winlestia-anciens-fichiers", string.Join(" | ", result.Warnings));
    }

    static bool Started(Sandbox box) => box.Sys.Calls.Any(c => c == "start Winlestia.exe --qt-shell");
    static string StopMark(Sandbox box) => box.P(@"Local\Panneaux\arret-voulu");

    [Theory]
    [InlineData("cancel")]
    [InlineData("failure")]
    [InlineData("locked")]
    [InlineData("close")]
    [InlineData("success")]
    public async Task A_running_shell_is_started_again_whatever_happens(string how)
    {
        using var box = new Sandbox();
        var dir = box.Old("wpf");
        box.Sys.Running = dir;
        using var cancel = new CancellationTokenSource();
        box.Fault = n =>
        {
            if (how == "failure" && n == "verify") throw new IOException("x");
            if (how == "cancel" && n == "step:backup") cancel.Cancel();
        };
        if (how == "close") box.Sys.CloseCode = 1;
        using (how == "locked" ? new FileStream(ExePath(dir), FileMode.Open, FileAccess.Read, FileShare.Read) : null)
            await box.Install(c: cancel.Token);
        // Fermeture refusée : le moteur tourne encore, on ne le double pas.
        if (how != "close") Assert.True(Started(box), string.Join(" | ", box.Sys.Calls));
        Assert.False(File.Exists(StopMark(box)));
    }

    [Fact]
    public void A_stopped_shell_is_not_started_by_a_silent_install()
    {
        using var box = new Sandbox();
        box.Old("wpf");
        Assert.Equal(ExitCodes.Ok, Silent(box, "/S"));
        Assert.False(Started(box));
        Assert.False(File.Exists(StopMark(box)));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task Only_the_program_files_sensors_copy_is_elevated(bool silent, bool admin, bool asked)
    {
        using var box = new Sandbox();
        Assert.True((await box.Install()).Ok);
        var installed = box.Write(@"PF\Winlestia\Sensors\Winlestia.Sensors.exe", "s");
        box.Sys.Elevated = admin;
        if (silent) Silent(box, "--uninstall", "/S");
        else await box.Engine.UninstallAsync(box.Engine.ReadOptions(), null, default);
        Assert.Equal(asked ? new[] { installed } : Array.Empty<string>(), box.Sys.ElevatedFiles.ToArray());
    }

    [Fact]
    public void Personal_folders_are_refused_even_when_empty()
    {
        using var box = new Sandbox();
        Directory.CreateDirectory(box.P("Docs perso"));
        Assert.Equal(FolderProblem.ProtectedLocation, box.Engine.ValidateFolder(box.P("Docs perso")).Problem);
        Assert.True(box.Engine.ValidateFolder(box.P(@"Docs perso\Winlestia")).Ok);
    }

    [Theory]
    [InlineData("ru", "ru")]
    [InlineData("de", "auto")]
    public async Task The_app_language_is_one_the_app_ships(string stored, string expected)
    {
        using var box = new Sandbox();
        box.Old("wpf");
        box.Put(box.P(@"Local\Panneaux\Caelestia"), "language.json", "{\"language\":\"" + stored + "\"}");
        Assert.Equal(expected, box.Engine.ReadOptions().Language);
        Assert.True((await box.Install()).Ok);
        Assert.Contains("\"" + expected + "\"", box.Read(box.P(@"Local\Panneaux\Caelestia"), "language.json"));
    }

    static string Flag(Sandbox box) => box.P(@"Local\Winlestia\Files\handler-rescued.flag");
    static bool Called(Sandbox box, string part) => box.Sys.Calls.Any(c => c.Contains(part));
    const string RunOnce = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    static string? Pending(Sandbox box)
    {
        using var key = box.Hkcu.OpenSubKey(RunOnce);
        return key?.GetValue("!WinlestiaSetupResume") as string;
    }

    [Theory]
    [InlineData("cancel", true, false)]
    [InlineData("failure", true, false)]
    [InlineData("failure", false, false)]
    [InlineData("failure", true, true)]
    [InlineData("close", true, false)]
    public async Task A_failed_update_leaves_taskbar_handler_and_flag_as_they_were(string how, bool running, bool cannotStart)
    {
        foreach (var rescuedBefore in new[] { false, true })
        {
            using var box = new Sandbox();
            var dir = box.Old("wpf");
            if (running) box.Sys.Running = dir;
            box.Sys.StartFails = cannotStart;
            if (rescuedBefore) box.Put(box.P(@"Local\Winlestia\Files"), "handler-rescued.flag", "avant");
            using var cancel = new CancellationTokenSource();
            box.Fault = n =>
            {
                if (how == "failure" && n == "verify") throw new IOException("x");
                if (how == "cancel" && n == "step:backup") cancel.Cancel();
            };
            if (how == "close") box.Sys.CloseCode = 1;
            Assert.False((await box.Install(c: cancel.Token)).Ok);
            Assert.False(Called(box, "--restore-taskbar"));
            Assert.False(Called(box, "Restore-FolderHandler"));
            Assert.Equal(rescuedBefore, File.Exists(Flag(box)));
            // Relance impossible : le secours natif rend la barre, sans toucher à Fichiers.
            Assert.Equal(cannotStart, Called(box, "RETABLIR_BARRE_WINDOWS.exe"));
        }
    }

    [Fact]
    public async Task A_half_restored_install_gives_folders_back_to_Explorer()
    {
        using var box = new Sandbox();
        var dir = box.Old("wpf");
        box.Sys.Running = dir;
        FileStream? held = null;
        box.Fault = n =>
        {
            if (n != "verify") return;
            held = new FileStream(ExePath(dir), FileMode.Open, FileAccess.Read, FileShare.Read);
            throw new IOException("x");
        };
        var result = await box.Install();
        held?.Dispose();
        Assert.Equal(InstallOutcome.FailedPartial, result.Outcome);
        Assert.True(Called(box, "Restore-FolderHandler"));
    }

    [Theory]
    [InlineData("close")]
    [InlineData("locked")]
    public async Task A_refused_uninstall_changes_nothing(string how)
    {
        using var box = new Sandbox();
        Assert.True((await box.Install()).Ok);
        var dir = box.DefaultDir;
        box.Sys.Calls.Clear();
        var tasks = box.Sys.Tasks.ToArray();
        if (how == "close") box.Sys.CloseCode = 1;
        using var run = box.Hkcu.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        run.SetValue("Panneaux", "x");
        InstallResult result;
        using (how == "locked" ? new FileStream(ExePath(dir), FileMode.Open, FileAccess.Read, FileShare.Read) : null)
            result = await box.Engine.UninstallAsync(box.Engine.ReadOptions(), null, default);
        Assert.Equal((InstallOutcome.FailedRestored, "err." + how), (result.Outcome, result.Code));
        Assert.Equal(tasks, box.Sys.Tasks.ToArray());
        Assert.Equal("x", run.GetValue("Panneaux"));
        Assert.False(Called(box, "--restore-taskbar"));
        Assert.False(Called(box, "schtasks.exe /delete"));
    }

    [Theory]
    [InlineData("task")]
    [InlineData("registry")]
    public void A_silent_run_with_warnings_has_its_own_exit_code(string what)
    {
        using var box = new Sandbox();
        if (what == "task") box.Sys.TaskCreateCode = 1;
        else box.Fault = n => { if (n == "step:registry") throw new UnauthorizedAccessException("x"); };
        Assert.Equal(9, Silent(box, "/S"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_silent_uninstall_from_the_folder_waits_for_the_real_result(bool refused)
    {
        using var box = new Sandbox();
        Assert.True((await box.Install()).Ok);
        var dir = box.DefaultDir;
        var env = box.EnvFrom(Path.Combine(dir, @"Setup\WinlestiaSetup.exe"));
        box.Sys.CloseCode = refused ? 1 : 0;
        box.Sys.Child = (file, args) =>
        {
            var child = box.EnvFrom(file);
            // L'installateur parent tourne encore depuis le dossier : son exe est tenu ouvert.
            using var parent = new FileStream(env.SelfExe, FileMode.Open, FileAccess.Read, FileShare.Read);
            return SetupEntry.Run(new InstallEngine(child), child, SilentArgs.Parse(args.Split(' ')));
        };
        var code = SetupEntry.Run(new InstallEngine(env), env, SilentArgs.Parse(new[] { "--uninstall", "/S" }));
        Assert.Equal(refused ? ExitCodes.FailedRestored : ExitCodes.Ok, code);
        Assert.Equal(refused, File.Exists(ExePath(dir)));
        if (refused) return;
        Assert.False(File.Exists(Path.Combine(dir, "winlestia-restes.txt")));
        Assert.True(Called(box, "-ExcludeParent " + Environment.ProcessId));
        Assert.Contains(box.Sys.Calls, c => c.StartsWith("start cmd.exe") && c.Contains(env.SelfExe) && c.Contains("del /f /q"));
    }

    [Fact]
    public async Task A_cut_during_the_swap_is_resumed_at_the_next_logon()
    {
        using var box = new Sandbox();
        var dir = box.Old("wpf");
        var before = Sandbox.Snapshot(dir);
        box.Fault = n => { if (n == "swap:5") throw new PowerCutException(); };
        await Assert.ThrowsAsync<PowerCutException>(() => box.Install());
        var command = Pending(box);
        Assert.NotNull(command);
        Assert.StartsWith("\"" + box.P("self.exe") + "\" --resume --silent /D=", command);
        box.Fault = null;
        box.WithPayload = false;
        Assert.Equal(ExitCodes.Ok, Silent(box, command![(command.IndexOf("--resume", StringComparison.Ordinal))..].Split(' ')));
        Assert.Equal(before, Sandbox.Snapshot(dir));
        Assert.Null(Pending(box));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_resume_entry_is_gone_once_the_run_ends(bool fails)
    {
        using var box = new Sandbox();
        box.Old("wpf");
        var seen = false;
        box.Fault = n =>
        {
            if (n == "swap:1") seen = Pending(box) != null;
            if (fails && n == "verify") throw new IOException("x");
        };
        Assert.Equal(!fails, (await box.Install()).Ok);
        Assert.True(seen);
        Assert.Null(Pending(box));
    }

    [Fact]
    public async Task Kept_old_files_are_named_with_their_size_and_may_be_deleted()
    {
        using var box = new Sandbox();
        var dir = box.Old("inno");
        box.Sys.RecycleRefused = true;
        var result = await box.Install(dir: dir);
        var warning = Assert.Single(result.Warnings, w => w.Contains("Winlestia-anciens-fichiers"));
        Assert.Matches(@"\(1 Mo\)", warning);
        Assert.Contains("supprimer", warning);
        var strings = Path.Combine(Repo(), @"installer\WinlestiaSetup\Strings");
        foreach (var lang in new[] { "fr", "en", "es", "ru" })
        {
            var line = File.ReadAllLines(Path.Combine(strings, lang + ".json")).Single(l => l.Contains("\"warn.kept\""));
            Assert.True(line.Contains("{0}") && line.Contains("{1}"), line);
        }
    }

    static string Repo()
    {
        var at = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(at.FullName, "Directory.Build.props"))) at = at.Parent!;
        return at.FullName;
    }

    [Fact]
    public async Task A_full_temp_folder_is_refused_before_any_change()
    {
        using var box = new Sandbox();
        var dir = box.Old("wpf");
        var before = Sandbox.Snapshot(dir);
        box.Sys.FreeFor = d => d.StartsWith(box.P("Temp"), StringComparison.OrdinalIgnoreCase) ? 1024 : long.MaxValue;
        Assert.False(box.Engine.GetDiskSpace(dir).Enough);
        Assert.Equal("err.space", (await box.Install()).Code);
        Assert.Equal(before, Sandbox.Snapshot(dir));
        // La copie temporaire de désinstallation n'a pas la place non plus.
        var env = box.EnvFrom(box.Write(@"Local\Programs\Winlestia\Setup\WinlestiaSetup.exe", "stub"));
        Assert.Equal(ExitCodes.DiskSpace,
            SetupEntry.Run(new InstallEngine(env), env, SilentArgs.Parse(new[] { "--uninstall", "/S" })));
    }

    static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            "/c mklink /J \"" + link + "\" \"" + target + "\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    [Fact]
    public async Task Uninstall_never_follows_a_junction()
    {
        using var box = new Sandbox();
        var dir = box.P(@"Ici\Winlestia");
        Assert.True((await box.Install(dir: dir)).Ok);
        box.Write(@"Dehors\a\precieux.txt", "x");
        box.Write(@"Dehors\b\Winlestia.Sensors.exe", "x");
        Directory.CreateDirectory(box.P(@"Dehors\vide"));
        Junction(Path.Combine(dir, @"Glass-v5\lien"), box.P("Dehors"));
        // Un dossier livré remplacé par une jonction : ses « fichiers du manifeste » sont ailleurs.
        Directory.Delete(Path.Combine(dir, @"Glass-v5\Sensors"), true);
        Junction(Path.Combine(dir, @"Glass-v5\Sensors"), box.P(@"Dehors\b"));
        var before = Sandbox.Snapshot(box.P("Dehors"));
        var u = box.Engine.ReadOptions();
        u.RemoveData = true;
        await box.Engine.UninstallAsync(u, null, default);
        Assert.Equal(before, Sandbox.Snapshot(box.P("Dehors")));
        Directory.Delete(Path.Combine(dir, @"Glass-v5\lien"));
        Directory.Delete(Path.Combine(dir, @"Glass-v5\Sensors"));
    }

    [Fact]
    public async Task A_long_expandable_path_survives_install_and_uninstall()
    {
        using var box = new Sandbox();
        var original = string.Join(";", Enumerable.Range(0, 120).Select(i => @"%USERPROFILE%\outil numero " + i));
        using (var env = box.Hkcu.CreateSubKey("Environment")) env.SetValue("Path", original, RegistryValueKind.ExpandString);
        Assert.True((await box.Install()).Ok);
        Assert.True((await box.Engine.UninstallAsync(box.Engine.ReadOptions(), null, default)).Ok);
        using var key = box.Hkcu.OpenSubKey("Environment")!;
        Assert.Equal(RegistryValueKind.ExpandString, key.GetValueKind("Path"));
        Assert.Equal(original, key.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames));
    }

    [Fact]
    public async Task A_failed_update_never_touches_the_folder_verb()
    {
        using var box = new Sandbox();
        box.Old("wpf");
        box.Fault = n => { if (n == "verify") throw new IOException("x"); };
        await box.Install();
        Assert.DoesNotContain(box.Sys.Calls, c => c.Contains("--register") || c.Contains("Winlestia.Files.exe --restore")
            || c.Contains("Restore-FolderHandler"));
    }

    [Fact]
    public async Task Update_from_1_0_0_layout_keeps_settings_and_data()
    {
        using var box = new Sandbox();
        var dir = box.DefaultDir;
        foreach (var rel in new[] { @"Glass-v5\Panneaux.Glass.exe", @"Glass-v5\winlestia.dll", "unins000.exe", "unins000.dat",
            @"Glass-v5\lyrics\a.lrc", @"Winlestia-Terminal\backups\b.txt" }) box.Put(dir, rel, rel);
        using (var key = box.Hkcu.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\"
            + "{8E2B7C41-5F1A-4F7B-9C3D-6A2E0D5B7C18}_is1"))
        {
            key.SetValue("DisplayVersion", "1.0.2");
            key.SetValue("Inno Setup: App Path", dir);
        }
        using (var run = box.Hkcu.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            run.SetValue("Panneaux", "\"" + Path.Combine(dir, @"Glass-v5\Panneaux.Glass.exe") + "\"");
        using (var env = box.Hkcu.CreateSubKey("Environment")) env.SetValue("Path", @"C:\x;" + Path.Combine(dir, "Glass-v5"));
        box.Put(box.P(@"Local\Panneaux"), "preferences-glass.json", "{\"Pill\":false}");
        var o = box.Engine.ReadOptions();
        Assert.True(o.StartWithWindows && o.AddCliToPath && !o.Pill);
        var result = await box.Install(o);
        Assert.True(result.Ok, result.Code + " " + result.Detail);
        foreach (var rel in new[] { @"Glass-v5\Panneaux.Glass.exe", @"Glass-v5\winlestia.dll", "unins000.exe", "unins000.dat" })
            Assert.False(File.Exists(Path.Combine(dir, rel)), rel);
        Assert.True(File.Exists(Path.Combine(dir, @"Glass-v5\lyrics\a.lrc")));
        Assert.True(File.Exists(Path.Combine(dir, @"Winlestia-Terminal\backups\b.txt")));
        Assert.Equal("{\"Pill\":false}", box.Read(box.P(@"Local\Panneaux"), "preferences-glass.json"));
        using var path = box.Hkcu.OpenSubKey("Environment")!;
        Assert.Equal(@"C:\x;" + Path.Combine(dir, @"Glass-v5\cli"), path.GetValue("Path"));
    }

    [Fact]
    public void Real_shortcuts_accept_names_and_targets_in_any_alphabet()
    {
        using var box = new Sandbox();
        var dir = box.P("Иван é 日本");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, "Winlestia.exe");
        File.WriteAllText(target, "x");
        var link = Path.Combine(dir, "Удалить Winlestia.lnk");
        var real = new RealSystem();
        real.Shortcut(link, target, "--uninstall", dir);
        Assert.True(File.Exists(link));
        Assert.Equal(target, real.ShortcutTarget(link));
        File.Delete(target);
        Assert.Equal(target, real.ShortcutTarget(link));
        File.WriteAllText(link, "abîmé");
        Assert.Equal("", real.ShortcutTarget(link));
    }

    [Fact]
    public void Real_scripts_accept_odd_and_short_paths()
    {
        using var box = new Sandbox();
        var dir = box.P("L'été $x & co (1)");
        Directory.CreateDirectory(dir);
        foreach (var name in new[] { "Close-Winlestia.ps1", "Restore-FolderHandler.ps1" })
            File.Copy(Path.Combine(Repo(), "installer", name), Path.Combine(dir, name));
        var real = new RealSystem();
        const string run = "-NoProfile -ExecutionPolicy Bypass -File \"";
        // -ListOnly ne fait que lister : rien n'est fermé.
        foreach (var root in new[] { dir, @"C:\Wl" })
        {
            var (code, output) = real.Run("powershell.exe",
                run + Path.Combine(dir, "Close-Winlestia.ps1") + "\" -AppRoot \"" + root + "\" -ListOnly", 60000);
            Assert.True(code == 0, output);
        }
        var classes = @"Software\WinlestiaTest\verb-" + Guid.NewGuid().ToString("N");
        var exe = Path.Combine(dir, @"Glass-v5\Winlestia.Files.exe");
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(classes + @"\Directory\shell\winlestia\command"))
                k.SetValue("", "\"" + exe + "\" \"%1\"");
            var (code, output) = real.Run("powershell.exe", run + Path.Combine(dir, "Restore-FolderHandler.ps1") + "\" -Exe \""
                + exe + "\" -ClassesRoot \"" + classes + "\" -Backup \"" + box.P("aucune.json") + "\"", 60000);
            Assert.True(code == 0, output);
            using var verb = Registry.CurrentUser.OpenSubKey(classes + @"\Directory\shell\winlestia");
            Assert.Null(verb);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(classes, false); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Uninstall_leaves_only_a_rescue_flag_that_was_there_before(bool rescued)
    {
        using var box = new Sandbox();
        var dir = box.P(@"Ici\Winlestia");
        Assert.True((await box.Install(dir: dir)).Ok);
        if (rescued) Rescue(box);
        Assert.True((await box.Engine.UninstallAsync(box.Engine.ReadOptions(), null, default)).Ok);
        Assert.True(Called(box, "--restore-taskbar"));
        Assert.Equal(rescued, File.Exists(Flag(box)));
    }

    [Theory]
    [InlineData(false, true, false, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, true)]
    public async Task Only_an_explicit_choice_of_Files_lifts_the_rescue_flag(bool chosen, bool files, bool repair, bool kept)
    {
        using var box = new Sandbox();
        var dir = box.P(@"Ici\Winlestia");
        Assert.True((await box.Install(dir: dir)).Ok);
        Rescue(box);
        var o = box.Engine.ReadOptions();
        o.FilesReplacesExplorer = files;
        o.FilesChosen = chosen;
        var result = repair ? await box.Engine.RepairAsync(o, null, default) : await box.Engine.InstallAsync(o, null, default);
        Assert.True(result.Ok, result.Code + " " + result.Detail);
        Assert.Equal(kept, File.Exists(Flag(box)));
    }

    [Fact]
    public void A_silent_install_names_its_shortcuts_with_real_words()
    {
        using var box = new Sandbox();
        var env = box.Env;
        // Le branchement du vrai installateur, tel que le mode silencieux le reçoit : aucun texte chargé au préalable.
        env.Label = SystemEnv.Real().Label;
        Assert.Equal(ExitCodes.Ok, SetupEntry.Run(new InstallEngine(env), env, SilentArgs.Parse(new[] { "/S" })));
        var names = Directory.GetFiles(box.P("Menu"), "*.lnk").Select(Path.GetFileNameWithoutExtension).ToArray();
        Assert.Contains("Winlestia", names);
        Assert.True(names.Length >= 2, string.Join(", ", names));
        Assert.DoesNotContain(names, n => n!.StartsWith("sc."));
    }

    [Theory]
    [InlineData(19045, "X64", false)]
    [InlineData(22000, "X64", true)]
    [InlineData(26100, "Arm64", false)]
    [InlineData(26100, "X86", false)]
    public async Task Only_Windows_11_x64_is_accepted(int build, string arch, bool accepted)
    {
        using var box = new Sandbox();
        box.Os = new Version(10, 0, build);
        box.Arch = Enum.Parse<System.Runtime.InteropServices.Architecture>(arch);
        var dir = box.P(@"Ici\Winlestia");
        Assert.Equal(accepted, box.Engine.SystemSupported);
        var result = await box.Install(dir: dir);
        Assert.Equal(accepted ? "ok" : "err.os", result.Code);
        Assert.Equal(accepted, Directory.Exists(dir));
        var silent = SetupEntry.Run(box.Engine, box.Env, SilentArgs.Parse(new[] { "/S", "/D=" + dir }));
        Assert.Equal(accepted ? ExitCodes.Ok : ExitCodes.UnsupportedSystem, silent);
    }

    [Fact]
    public async Task Uninstall_works_on_any_Windows_but_repair_does_not()
    {
        using var box = new Sandbox();
        var dir = box.P(@"Ici\Winlestia");
        Assert.True((await box.Install(dir: dir)).Ok);
        box.Os = new Version(10, 0, 19045);
        Assert.Equal("err.os", (await box.Engine.RepairAsync(box.Engine.ReadOptions(), null, default)).Code);
        Assert.True((await box.Engine.UninstallAsync(box.Engine.ReadOptions(), null, default)).Ok);
        Assert.False(Directory.Exists(dir));
    }

    [Theory]
    [InlineData("en", "delet", "Recycle")]
    [InlineData("fr", "supprim", "Corbeille")]
    [InlineData("es", "elimin", "Papelera")]
    [InlineData("ru", "удал", "Корзин")]
    public void Uninstall_texts_tell_what_the_code_does(string lang, string deleted, string bin)
    {
        var t = System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(Repo(), "installer", "WinlestiaSetup", "Strings", lang + ".json")))!;
        Assert.Contains(deleted, t["uconfirm.g2"], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(bin, t["step.files"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("22000", t["err.os"]);
        Assert.Contains("x64", t["err.os"]);
    }

    static void Rescue(Sandbox box)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Flag(box))!);
        File.WriteAllText(Flag(box), "");
    }
}

public class RecycleBinTests
{
    // Seul essai qui touche la vraie Corbeille : un fichier et un dossier créés ici.
    [Fact]
    public void A_file_and_a_folder_go_to_the_bin_without_any_window()
    {
        var root = Path.Combine(Path.GetTempPath(), "wl-setup-tests", "bin-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(root, "dossier é"));
        File.WriteAllText(Path.Combine(root, "dossier é", "a.txt"), "a");
        File.WriteAllText(Path.Combine(root, "b.txt"), "b");
        var real = new RealSystem();
        Assert.True(real.Recycle(Path.Combine(root, "b.txt")));
        Assert.True(real.Recycle(Path.Combine(root, "dossier é")));
        Assert.Empty(Directory.GetFileSystemEntries(root));
        Directory.Delete(root);
    }
}
