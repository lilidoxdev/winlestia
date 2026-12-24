// Favoris : résolution du profil Chromium (Local State, repli « Profile N », Bookmarks verrouillé) et commandes de registre.
using System.IO;
using PanneauxGlass;
namespace Winlestia.Tests;
public class BookmarksDetectTests
{
    static void Mark(TempDir dir, params string[] profile)
    {
        string folder = dir.Combine(profile);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Bookmarks"), "{}");
    }

    [Fact]
    public void LocalStateLastUsedWinsWhenItHasBookmarks()
    {
        using var dir = new TempDir();
        Mark(dir, "Default");
        Mark(dir, "Profile 3");
        File.WriteAllText(dir.Combine("Local State"), "{\"profile\":{\"last_used\":\"Profile 3\"}}");
        Assert.Equal(dir.Combine("Profile 3"), BookmarksCore.ResolveChromiumProfile(dir.Path));
    }

    [Fact]
    public void InfoCacheIsUsedWhenLastUsedHasNoBookmarks()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.Combine("Profile 9"));
        Mark(dir, "Profile 2");
        File.WriteAllText(dir.Combine("Local State"), "{\"profile\":{\"last_used\":\"Profile 9\",\"info_cache\":{\"Profile 2\":{}}}}");
        Assert.Equal(dir.Combine("Profile 2"), BookmarksCore.ResolveChromiumProfile(dir.Path));
    }

    [Fact]
    public void ProfileNFolderScanWorksWithoutOrWithBrokenLocalState()
    {
        using var dir = new TempDir();
        Mark(dir, "Profile 10");
        Mark(dir, "Profile 2");
        Assert.Equal(dir.Combine("Profile 2"), BookmarksCore.ResolveChromiumProfile(dir.Path));
        File.WriteAllText(dir.Combine("Local State"), "{ pas du json");
        Assert.Equal(dir.Combine("Profile 2"), BookmarksCore.ResolveChromiumProfile(dir.Path));
    }

    [Fact]
    public void FallsBackToLastUsedOrDefaultWhenNoBookmarksAnywhere()
    {
        using var dir = new TempDir();
        Assert.Equal(dir.Combine("Default"), BookmarksCore.ResolveChromiumProfile(dir.Path));
        File.WriteAllText(dir.Combine("Local State"), "{\"profile\":{\"last_used\":\"Profile 1\"}}");
        Assert.Equal(dir.Combine("Profile 1"), BookmarksCore.ResolveChromiumProfile(dir.Path));
    }

    [Fact]
    public void LastUsedWithPathSeparatorIsIgnored()
    {
        using var dir = new TempDir();
        Mark(dir, "Default");
        File.WriteAllText(dir.Combine("Local State"), "{\"profile\":{\"last_used\":\"..\\\\x\"}}");
        Assert.Equal(dir.Combine("Default"), BookmarksCore.ResolveChromiumProfile(dir.Path));
    }

    [Fact]
    public void LocalStateHeldOpenByBrowserIsStillRead()
    {
        using var dir = new TempDir();
        Mark(dir, "Profile 4");
        string state = dir.Combine("Local State");
        File.WriteAllText(state, "{\"profile\":{\"last_used\":\"Profile 4\"}}");
        using var held = new FileStream(state, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        Assert.Equal(dir.Combine("Profile 4"), BookmarksCore.ResolveChromiumProfile(dir.Path));
    }

    [Theory]
    [InlineData(@"""C:\Users\a\AppData\Local\Google\Chrome\Application\chrome.exe"" --incognito",
        @"C:\Users\a\AppData\Local\Google\Chrome\Application\chrome.exe")]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe -osint", @"C:\Program Files\Mozilla Firefox\firefox.exe")]
    [InlineData("", "")]
    public void ExeIsExtractedFromRegistryCommand(string command, string exe) => Assert.Equal(exe, BookmarksCore.ExeFromCommand(command));

    [Fact]
    public void FirefoxProfilesFolderIsScannedWithoutProfilesIni()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.Combine("profiles.ini"), "[General]\nStartWithLastProfile=1\n");
        Directory.CreateDirectory(dir.Combine("Profiles", "abc.default-release"));
        File.WriteAllText(dir.Combine("Profiles", "abc.default-release", "places.sqlite"), "");
        Assert.Equal(dir.Combine("Profiles", "abc.default-release"), BookmarksCore.FirefoxProfileIn(dir.Path));
    }
}
