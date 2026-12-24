// Outils de secours natifs : la logique (SecoursCore.h, TaskbarRescueCore.h) est compilée par MSVC dans un programme d'essai
// sans effet sur le bureau. Aucun binaire de secours réel n'est lancé.
using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using Winlestia.Shared;
using Xunit;

namespace Winlestia.Tests;

public sealed class RecoveryToolBuild : IDisposable
{
    readonly TempDir dir = new();
    internal readonly string Exe, Log;
    internal static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "Winlestia.sln")))
            d = d.Parent;
        return d!.FullName;
    }
    public RecoveryToolBuild()
    {
        Exe = dir.Combine("RecoveryTests.exe");
        string script = dir.Combine("build.cmd");
        File.WriteAllText(script, "@echo off\r\ncall \"" + Path.Combine(Root(), "src", "backend", "build-env.cmd") + "\" || exit /b 1\r\n"
            + "cl /nologo /std:c++20 /EHsc /MT /utf-8 \"" + Path.Combine(Root(), "tests", "native", "RecoveryTests.cpp") + "\" /Fo\""
            + dir.Combine("RecoveryTests.obj") + "\" /Fe\"" + Exe + "\"\r\n");
        Log = Run("cmd.exe", "/c \"" + script + "\"").output;
    }
    internal static (int code, string output) Run(string file, string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(file, arguments)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output);
    }
    public void Dispose() => dir.Dispose();
}

public class RecoveryNativeTests : IClassFixture<RecoveryToolBuild>
{
    readonly RecoveryToolBuild build;
    public RecoveryNativeTests(RecoveryToolBuild build) => this.build = build;

    [Theory]
    [InlineData("no-shell-window")]
    [InlineData("shell-window-late")]
    [InlineData("empty-desktop")]
    [InlineData("failing-steps")]
    [InlineData("arrange-only")]
    [InlineData("bar-title")]
    [InlineData("bar-state")]
    [InlineData("kill-waits")]
    [InlineData("kill-timeout")]
    [InlineData("guard-frame-only")]
    [InlineData("guard-taskbar")]
    [InlineData("relaunch-crash")]
    [InlineData("relaunch-refused")]
    [InlineData("relaunch-count")]
    [InlineData("icons")]
    [InlineData("session-end")]
    [InlineData("explorer-wait")]
    public void RescueScenario(string scenario)
    {
        Assert.True(File.Exists(build.Exe), build.Log);
        var (code, output) = RecoveryToolBuild.Run(build.Exe, scenario);
        Assert.True(code == 0, output);
    }

    // Sauvegarde écrite par le C# (accents échappés), relue par le C++ sur une racine d'essai.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeRescueGivesFoldersBack(bool moved)
    {
        Assert.True(File.Exists(build.Exe), build.Log);
        using var dir = new TempDir();
        string root = @"Software\WinlestiaTest\Native-" + Guid.NewGuid().ToString("N")[..8];
        string exe = dir.Combine("Winlestia.Files.exe"), backup = dir.Combine("handler-backup.json");
        File.WriteAllText(exe, "x");
        var o = new HandlerOptions { ClassesPath = root + @"\Classes", BackupPath = backup, Notify = false };
        var hkcu = Registry.CurrentUser;
        try
        {
            using (var k = hkcu.CreateSubKey(o.ClassesPath + @"\Directory\shell"))
                k.SetValue("", "%SystemRoot%\\été & \"x\"", RegistryValueKind.ExpandString);
            Assert.True(FilesHandler.Register(o, exe).Ok);
            if (moved)
            {
                using var k = hkcu.CreateSubKey(o.ClassesPath + @"\Drive\shell\winlestia\command");
                k.SetValue("", "\"D:\\autre.exe\" \"%1\"");
            }
            var (code, output) = RecoveryToolBuild.Run(build.Exe, "folders \"" + o.ClassesPath + "\" \"" + backup + "\" \"" + exe + "\"");
            Assert.True(code == 0, output);
            using (var shell = hkcu.OpenSubKey(o.ClassesPath + @"\Directory\shell")!)
            {
                Assert.Equal(RegistryValueKind.ExpandString, shell.GetValueKind(""));
                Assert.Equal("%SystemRoot%\\été & \"x\"", shell.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
                Assert.Null(shell.OpenSubKey("winlestia"));
            }
            using (var drive = hkcu.OpenSubKey(o.ClassesPath + @"\Drive\shell\winlestia"))
                Assert.Equal(moved, drive != null);
            using (var zip = hkcu.OpenSubKey(o.ClassesPath + @"\CompressedFolder"))
                Assert.Null(zip);
            Assert.Equal(moved, File.Exists(backup));
            Assert.True(File.Exists(dir.Combine("handler-rescued.flag")));
        }
        finally { hkcu.DeleteSubKeyTree(root, false); }
    }

    [Fact]
    public void RescueKnowsTheCurrentBarTitle()
    {
        string root = RecoveryToolBuild.Root();
        Assert.Contains("Title = \"Winlestia — barre des tâches\"",
            File.ReadAllText(Path.Combine(root, "src", "backend", "Taskbar", "ShellTaskbar.cs")));
        Assert.Contains("is_winlestia_bar", File.ReadAllText(Path.Combine(root, "src", "backend", "TaskbarRescue.cpp")));
    }
}
