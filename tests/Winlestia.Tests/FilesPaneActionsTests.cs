using System.IO;
using WinlestiaFiles;
namespace Winlestia.Tests;
public class FilesPaneActionsTests
{
    [Fact]
    public void InvertKeepsOrderAndSwapsSelection() =>
        Assert.Equal(new[] { 1, 3 }, PaneActions.Invert(new[] { 1, 2, 3 }, new[] { 2 }));

    [Theory]
    [InlineData("a.txt", false, true, "a")]
    [InlineData("a.tar.gz", false, true, "a.tar")]
    [InlineData(".gitignore", false, true, ".gitignore")]
    [InlineData("v1.2", true, true, "v1.2")]
    [InlineData("a.txt", false, false, "a.txt")]
    public void DisplayNameHidesOnlyFileExtensions(string name, bool dir, bool hide, string expected) =>
        Assert.Equal(expected, PaneActions.DisplayName(name, dir, hide));

    [Theory]
    [InlineData("a.txt", "b.txt", false, false)]
    [InlineData("a.txt", "a.TXT", false, false)]
    [InlineData("a.txt", "a.md", false, true)]
    [InlineData("a.txt", "a", false, true)]
    [InlineData("v1.2", "v1.3", true, false)]
    public void ExtensionChangeIsDetected(string before, string after, bool dir, bool expected) =>
        Assert.Equal(expected, PaneActions.ExtensionChanged(before, after, dir));

    [Theory]
    [InlineData(true, "wt.exe")]
    [InlineData(false, "powershell.exe")]
    public void TerminalNeverPutsTheFolderOnTheCommandLine(bool hasWt, string exe)
    {
        const string folder = @"C:\x; calc & $(y)";
        var start = PaneActions.Terminal(folder, @"C:\local", @"C:\sys", _ => hasWt);
        Assert.Equal(exe, Path.GetFileName(start.FileName));
        Assert.True(Path.IsPathFullyQualified(start.FileName));
        Assert.Equal(folder, start.WorkingDirectory);
        Assert.DoesNotContain(start.ArgumentList, a => a.Contains("calc"));
    }
}
