// Interception de l'Explorateur et Win+E : décisions pures (aucune fenêtre, aucun registre).
using System;
using System.Collections.Generic;
using System.Linq;
using PanneauxGlass;

namespace Winlestia.Tests;

public class FilesRoutingTests
{
    static readonly string[] Dirs = { @"C:\Dossier", @"C:\Dossier\Sous", @"\\serveur\partage" };
    static readonly string[] Files = { @"C:\Dossier\a.txt", @"C:\Dossier\z.zip" };
    static ExplorerView View(string? folder, int tabs = 1, params string[] selected) => new(folder, selected, tabs);
    static FilesTarget? Target(ExplorerView? view) => ExplorerRedirectPolicy.Target(view,
        p => Dirs.Contains(p), p => Files.Contains(p));

    [Theory]
    [InlineData(true, true, false, false, true)]
    [InlineData(false, true, false, false, false)]   // option inactive
    [InlineData(true, false, false, false, false)]   // pas une fenêtre de dossier
    [InlineData(true, true, true, false, false)]     // ouverte avant Winlestia ou déjà vue
    [InlineData(true, true, false, true, false)]     // ouverture volontaire (évènement de passage)
    public void InspectDecision(bool enabled, bool folder, bool seen, bool pass, bool expected) =>
        Assert.Equal(expected, ExplorerRedirectPolicy.ShouldInspect(enabled, folder, seen, pass));

    [Theory]
    [InlineData("::{26EE0668-A00A-44D7-9371-BEB064C98683}")]
    [InlineData(@"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}\\\?\usb#vid")]
    [InlineData(@"\\?\Volume{1}\x")]
    [InlineData("search-ms:query=a")]
    [InlineData(@"C:\Absent")]
    [InlineData("")]
    public void VirtualOrMissingFoldersStayInExplorer(string folder) => Assert.Null(Target(View(folder)));

    [Fact]
    public void FolderSelectionUncAndZip()
    {
        Assert.Equal(new FilesTarget(@"C:\Dossier", false), Target(View(@"C:\Dossier")));
        Assert.Equal(new FilesTarget(@"C:\Dossier\a.txt", true), Target(View(@"C:\Dossier", 1, @"C:\Dossier\a.txt")));
        Assert.Equal(new FilesTarget(@"\\serveur\partage", false), Target(View(@"\\serveur\partage")));
        Assert.Equal(new FilesTarget(@"C:\Dossier\z.zip", false), Target(View(@"C:\Dossier\z.zip")));
        Assert.Null(Target(View(@"C:\Dossier", 2)));
        Assert.Null(Target(null));
    }

    [Theory]
    [InlineData(ExplorerRedirectPolicy.ThisPc)]
    [InlineData(ExplorerRedirectPolicy.RecycleBin)]
    public void ThisPcAndRecycleBinGoToFiles(string folder) => Assert.Equal(new FilesTarget(folder, false), Target(View(folder)));

    [Fact]
    public void NavigatedOrTabbedWindowIsNeverClosed()
    {
        var first = View(@"C:\Dossier");
        Assert.True(ExplorerRedirectPolicy.MayClose(first, View(@"c:\dossier\")));
        Assert.False(ExplorerRedirectPolicy.MayClose(first, View(@"C:\Dossier\Sous")));
        Assert.False(ExplorerRedirectPolicy.MayClose(first, View(@"C:\Dossier", 2)));
        Assert.False(ExplorerRedirectPolicy.MayClose(first, null));
    }

    [Fact]
    public void SameRequestRightAfterIsLeftToExplorer()
    {
        var a = new FilesTarget(@"C:\Dossier", false);
        Assert.True(ExplorerRedirectPolicy.IsRecent(a, 1000, a, 2000));
        Assert.False(ExplorerRedirectPolicy.IsRecent(a, 1000, a, 1000 + ExplorerRedirectPolicy.RecentMs));
        Assert.False(ExplorerRedirectPolicy.IsRecent(a, 1000, a with { Select = true }, 2000));
        Assert.False(ExplorerRedirectPolicy.IsRecent(null, 0, a, 100));
    }

    [Fact]
    public void PassEventIsSeenOnlyWhileHeld()
    {
        string name = @"Local\WinlestiaExplorerPassTest-" + Guid.NewGuid().ToString("N");
        Assert.False(ExplorerPass.Active(name));
        using (new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.ManualReset, name))
            Assert.True(ExplorerPass.Active(name));
        Assert.False(ExplorerPass.Active(name));
    }

    [Fact]
    public void WinEOpensFilesOnceAndSwallowsTheKey()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false, 0);
        var e = policy.Feed(0x45, false, 10, files: () => true);
        Assert.True(e.Consume && e.Files);
        Assert.Equal(0, e.Down);
        var repeat = policy.Feed(0x45, false, 40, files: () => true);
        Assert.True(repeat.Consume && !repeat.Files);
        Assert.True(policy.Feed(0x45, true, 60, files: () => true).Consume);
        var win = policy.Feed(0x5B, true, 80);
        Assert.False(win.Reveal);
        Assert.Equal(0, win.Up);
    }

    [Fact]
    public void WinEPassesWhenInactiveOrModified()
    {
        var off = new DockKeyPolicy();
        off.Feed(0x5B, false, 0);
        var e = off.Feed(0x45, false, 10, files: () => false);
        Assert.False(e.Consume || e.Files);
        Assert.Equal(0x5B, e.Down);

        var shifted = new DockKeyPolicy();
        shifted.Feed(0x5B, false, 0);
        Assert.False(shifted.Feed(0x45, false, 10, down: k => k == 0x10 || k == 0x5B, files: () => true).Files);

        var alone = new DockKeyPolicy();
        Assert.False(alone.Feed(0x45, false, 0, files: () => true).Consume);
    }

    [Fact]
    public void WinEWorksWhenTheWindowsKeyIsLeftToWindows()
    {
        var e = new DockKeyPolicy().Feed(0x45, false, 0, files: () => true, systemWin: true);
        Assert.True(e.Consume && e.Files);
    }
}
