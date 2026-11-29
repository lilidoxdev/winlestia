// C#12 / CatalogueRules : applications vues en fenêtre (portables comprises), filtre de bruit, dédoublonnage par cible.
using System.Collections.Generic;
using System.Linq;
using PanneauxGlass;
namespace Winlestia.Tests;
public class LaunchedAppsTests
{
    const string Win = @"C:\Windows", Self = @"C:\Shell\Panneaux.Glass.exe";
    const string Lichii = @"C:\Users\u\Downloads\Portage Zelda\lichii-windows-x86_64\lichii.exe";
    static List<Entry> Run(IEnumerable<Entry> existing, params (string, string)[] seen)
        => CatalogueRules.LaunchedEntries(existing, seen, new HashSet<string>(), Win, Self);

    [Fact]
    public void PortableAppIsAdded()
    {
        var added = Run(new List<Entry>(), (Lichii, ""));
        var e = Assert.Single(added);
        Assert.Equal("lichii", e.Name);
        Assert.Equal("Applications", e.Section);
        Assert.Equal("dock:" + Lichii, e.Id);
        Assert.Equal(Lichii, e.Target);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\notepad.exe")]
    [InlineData(@"C:\Windows\explorer.exe")]
    [InlineData(@"C:\Prog\unins000.exe")]
    [InlineData(@"C:\Prog\setup.exe")]
    [InlineData(@"C:\Prog\steamwebhelper.exe")]
    [InlineData(@"C:\Prog\CrashReporter.exe")]
    [InlineData(@"C:\Prog\Updater.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\X_1.0\x.exe")]
    [InlineData(@"C:\Shell\Panneaux.Glass.exe")]
    [InlineData(@"\\srv\share\a.exe")]
    [InlineData(@"C:\Prog\readme.txt")]
    [InlineData("")]
    public void NoiseIsRejected(string path) => Assert.Empty(Run(new List<Entry>(), (path, "")));

    [Fact]
    public void DedupesByTargetNameAndBatch()
    {
        var existing = new List<Entry>
        {
            new() { Id = "app:x", Name = "Foo", Target = @"C:\A\foo.exe", Section = "Applications" },
            new() { Id = "app:y", Name = "Bar", Target = @"C:\B\bar.exe", Section = "Applications" }
        };
        var added = Run(existing, (@"c:\a\FOO.exe", ""), (@"C:\Other\bar.exe", "bar"), (@"C:\N\new.exe", ""), (@"C:\N\new.exe", ""));
        Assert.Equal(new[] { "new" }, added.Select(x => x.Name).ToArray());
    }

    [Fact]
    public void HiddenEntryDoesNotComeBack()
    {
        var hidden = new HashSet<string> { "dock:" + Lichii };
        Assert.Empty(CatalogueRules.LaunchedEntries(new List<Entry>(), new[] { (Lichii, "") }, hidden, Win, Self));
    }
}
