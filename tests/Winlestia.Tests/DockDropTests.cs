// C#12 / Fichiers déposés sur une icône du dock : validation des chemins, arguments sans concaténation, refus des interpréteurs, activation
// d'un paquet par substitut. Aucun programme n'est lancé.
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using PanneauxGlass;
namespace Winlestia.Tests;
public class DockDropTests
{
    static string Make(BridgeRig r, string name)
    {
        string path = r.Dir.Combine(name);
        File.WriteAllText(path, "x");
        return path;
    }

    static string Args(string id, params string[] paths) => JsonSerializer.Serialize(new { id, action = "openFiles", paths });

    [Fact]
    public void ClassicApplicationReceivesEachPathAsOneArgument() => BridgeHandlerTests.With(r =>
    {
        string exe = Make(r, "viewer.exe"), file = Make(r, "a b & c.txt");
        r.Bridge.DockEntries["d1"] = r.AddEntry("d1", target: exe);
        r.Bridge.DockEntries["d1"].Arguments = "--profile \"my one\"";
        Assert.Null(r.Run("dockApp", Args("d1", file, r.Dir.Path)).Call.Notice);
        var start = Assert.Single(r.Sys.Calls);
        Assert.Equal("Start:" + exe + " --profile my one " + file + " " + r.Dir.Path, start);
        var info = DockDrop.StartInfo(exe, "", new[] { file });
        Assert.Equal("", info.Arguments);
        Assert.Equal(file, Assert.Single(info.ArgumentList));
    });

    // Vrai raccourci dans le dossier temporaire du test : rien n'est lancé, rien n'est écrit ailleurs.
    static string Link(BridgeRig r, string name, string target, string arguments)
    {
        string path = r.Dir.Combine(name + ".lnk");
        var type = Type.GetTypeFromProgID("WScript.Shell")!;
        object shell = Activator.CreateInstance(type)!;
        object link = type.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { path })!;
        void Set(string property, string value)
            => link.GetType().InvokeMember(property, System.Reflection.BindingFlags.SetProperty, null, link, new object[] { value });
        Set("TargetPath", target);
        Set("Arguments", arguments);
        link.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, link, null);
        return path;
    }

    [Theory]
    [InlineData("viewer.exe", "", "")]
    [InlineData("viewer.exe", "--profile \"my one\"", "--profile my one ")]
    public void AShortcutKeepsItsArgumentsBeforeTheFiles(string program, string arguments, string expected) => BridgeHandlerTests.With(r =>
    {
        string exe = Make(r, program), file = Make(r, "a.txt");
        r.Bridge.DockEntries["l"] = r.AddEntry("l", target: Link(r, "pin", exe, arguments));
        Assert.Null(r.Run("dockApp", Args("l", file)).Call.Notice);
        Assert.Equal("Start:" + exe + " " + expected + file, Assert.Single(r.Sys.Calls), ignoreCase: true);
    });

    [Theory]
    [InlineData("Update.exe", "--processStart Discord.exe")]
    [InlineData("chrome_proxy.exe", "--profile-directory=Default --app-id=abcdef")]
    [InlineData("msedge.exe", "--app=https://example.com")]
    public void LaunchersThatIgnoreFilesAreRefused(string program, string arguments) => BridgeHandlerTests.With(r =>
    {
        string exe = Make(r, program);
        r.Bridge.DockEntries["l"] = r.AddEntry("l", target: Link(r, "pin", exe, arguments));
        Assert.StartsWith("Ce raccourci ne sait pas recevoir de fichiers.", r.Run("dockApp", Args("l", Make(r, "a.txt"))).Call.Notice);
        Assert.Empty(r.Sys.Calls);
    });

    [Fact]
    public void PackagedApplicationUsesFileActivationAndSaysSoWhenRefused() => BridgeHandlerTests.With(r =>
    {
        string file = Make(r, "a.txt");
        r.Bridge.DockEntries["p"] = r.AddEntry("p", target: @"shell:AppsFolder\Editor_abc!App");
        Assert.Null(r.Run("dockApp", Args("p", file)).Call.Notice);
        r.Sys.PackageAccepts = false;
        Assert.Equal("Cette application ne peut pas ouvrir de fichiers de cette façon.", r.Run("dockApp", Args("p", file)).Call.Notice);
        Assert.Equal(new[] { "OpenWithPackage:Editor_abc!App " + file, "OpenWithPackage:Editor_abc!App " + file }, r.Sys.Calls);
    });

    [Theory]
    [InlineData("relative.txt")]
    [InlineData(@"C:\absent\nothing.txt")]
    [InlineData(@"\\?\C:\Windows\win.ini")]
    [InlineData("https://example.com/a.txt")]
    [InlineData("")]
    public void InvalidPathsStartNothing(string path) => BridgeHandlerTests.With(r =>
    {
        r.Bridge.DockEntries["d1"] = r.AddEntry("d1", target: Make(r, "viewer.exe"));
        Assert.Equal("Ces fichiers ne peuvent pas être ouverts.", r.Run("dockApp", Args("d1", path)).Call.Notice);
        Assert.Empty(r.Sys.Calls);
    });

    [Theory]
    [InlineData("powershell.exe")]
    [InlineData("cmd.exe")]
    [InlineData("explorer.exe")]
    [InlineData("tool.bat")]
    public void ProgramsThatWouldRunTheDroppedFileAreRefused(string name) => BridgeHandlerTests.With(r =>
    {
        r.Bridge.DockEntries["d1"] = r.AddEntry("d1", target: Make(r, name));
        Assert.NotNull(r.Run("dockApp", Args("d1", Make(r, "script.ps1"))).Call.Notice);
        Assert.Empty(r.Sys.Calls);
    });

    [Fact]
    public void TooManyPathsAreRefusedAsAWhole() => BridgeHandlerTests.With(r =>
    {
        string file = Make(r, "a.txt");
        Assert.Null(DockDrop.Validate(Enumerable.Repeat(file, DockDrop.MaxPaths + 1).ToArray()));
        Assert.Equal(DockDrop.MaxPaths, DockDrop.Validate(Enumerable.Repeat(file, DockDrop.MaxPaths).ToArray())!.Length);
    });

    [Fact]
    public void TheShellBuildsAnItemArrayForExistingFiles() => BridgeHandlerTests.With(r =>
    {
        IntPtr items = DockDrop.ItemArray(new[] { Make(r, "a.txt"), Make(r, "b.txt") });
        Assert.NotEqual(IntPtr.Zero, items);
        System.Runtime.InteropServices.Marshal.Release(items);
    });
}
