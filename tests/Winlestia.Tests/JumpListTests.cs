// C#12 / Identité des fenêtres (commande de relance, auxiliaires) et lecture des listes de raccourcis natives.
using System;
using System.IO;
using System.Linq;
using PanneauxGlass;
using Xunit;
namespace Winlestia.Tests;
public class JumpListTests
{
    [Theory]
    [InlineData("\"C:\\Program Files (x86)\\Steam\\steam.exe\" -foo", "C:\\Program Files (x86)\\Steam\\steam.exe")]
    [InlineData("C:\\Program Files (x86)\\Steam\\steam.exe -foo bar", "C:\\Program Files (x86)\\Steam\\steam.exe")]
    [InlineData("C:\\Tools\\app.exe", "C:\\Tools\\app.exe")]
    [InlineData("\"C:\\Tools\\app.exe\"", "C:\\Tools\\app.exe")]
    [InlineData("C:\\Windows\\System32\\cmd.exe /c start x", "")]
    [InlineData("app.exe", "")]
    [InlineData("\"C:\\Tools\\readme.txt\" x", "")]
    [InlineData("", "")]
    public void RelaunchExe_ParsesQuotedAndUnquoted(string command, string expected) =>
        Assert.Equal(expected, WindowIdentity.RelaunchExe(command));

    [Theory]
    [InlineData("C:\\Steam\\bin\\cef\\cef.win64\\steamwebhelper.exe", true)]
    [InlineData("C:\\X\\cef\\thing.exe", true)]
    [InlineData("C:\\X\\crashpad_handler.exe", true)]
    [InlineData("C:\\Steam\\steam.exe", false)]
    [InlineData("", false)]
    public void IsHelper_DetectsKnownHelpers(string path, bool expected) => Assert.Equal(expected, WindowIdentity.IsHelper(path));

    [Fact]
    public void SameAppTree_RequiresAncestorFolderToContainHelper()
    {
        string helper = "C:\\Steam\\bin\\cef\\cef.win64\\steamwebhelper.exe";
        Assert.True(WindowIdentity.SameAppTree(helper, "C:\\Steam\\steam.exe"));
        Assert.False(WindowIdentity.SameAppTree(helper, "C:\\Windows\\explorer.exe"));
        Assert.False(WindowIdentity.SameAppTree(helper, "C:\\Stea\\steam.exe"));
    }

    [Fact]
    public void AppIdHash_MatchesWindowsFileName() => Assert.Equal("d356105fac5527ef", JumpListReader.AppIdHash("Valve.Steam.Client"));

    [Fact]
    public void Split_ReadsCategoriesAndEntries()
    {
        byte[] header = { 0x4C, 0, 0, 0, 1, 0x14, 2, 0 }, clsid = new byte[16], footer = { 0xAB, 0xFB, 0xBF, 0xBA };
        byte[] Entry(byte tag) => clsid.Concat(header).Concat(new byte[] { tag, tag }).ToArray();
        var data = new byte[12].Concat(BitConverter.GetBytes(0)).Concat(BitConverter.GetBytes((ushort)2))
            .Concat(System.Text.Encoding.Unicode.GetBytes("Hi")).Concat(BitConverter.GetBytes(2)).Concat(Entry(7)).Concat(Entry(8))
            .Concat(footer).Concat(BitConverter.GetBytes(2)).Concat(BitConverter.GetBytes(1)).Concat(Entry(9)).Concat(footer).ToArray();
        var cats = JumpListReader.Split(data);
        Assert.Equal(2, cats.Count);
        Assert.Equal("Hi", cats[0].Name);
        Assert.Equal(2, cats[0].Entries.Count);
        Assert.Equal(10, cats[0].Entries[0].Length);
        Assert.Equal(2, cats[1].Kind);
        Assert.Single(cats[1].Entries);
    }

    [Fact]
    public void RealSteamFile_WhenPresent_HasTasks()
    {
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Recent",
            "CustomDestinations", "d356105fac5527ef.customDestinations-ms");
        if (!File.Exists(file))
            return;
        var cats = JumpListReader.Parse(File.ReadAllBytes(file));
        Console.WriteLine("JUMP " + string.Join(" | ", cats.Select(c => c.Kind + ":" + c.Name + ":" + string.Join(",",
            c.Items.Select(i => i.Separator ? "--" : i.Title + "=>" + i.Target + " " + i.Arguments)))));
        Assert.Contains(cats, c => c.Kind == 2 && c.Items.Any(i => i.Title.Length > 0));
    }
}
