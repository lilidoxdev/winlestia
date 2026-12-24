using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using WinlestiaFiles;
namespace Winlestia.Tests;
public class FilesPaneContextTests
{
    [Fact]
    public void TargetKeepsFolderAndSelectionTakenAtStart()
    {
        object pane = new(), tab = new();
        var selection = new List<string> { "a", "b" };
        var at = new OpTarget<object, object, string>(pane, tab, @"C:\un", selection);
        selection.Clear();
        selection.Add("autre");
        Assert.Equal(@"C:\un", at.Folder);
        Assert.Equal(new[] { "a", "b" }, at.Selection);
        Assert.Same(pane, at.Pane);
        Assert.Same(tab, at.Tab);
    }

    [Fact]
    public void StillOnlyForSamePaneAndTab()
    {
        object pane = new(), tab = new();
        var at = new OpTarget<object, object, int>(pane, tab, "d", Array.Empty<int>());
        Assert.True(at.Still(pane, tab));
        Assert.False(at.Still(new object(), tab));
        Assert.False(at.Still(pane, new object()));
        Assert.False(at.Still(pane, null));
    }

    // Garde sur les sources : les méthodes qui reprennent après un await, une boîte ou un menu ne relisent pas le volet actif.
    [Theory]
    [InlineData("MainWindow.Ops.cs", "void ApplyResult(")]
    [InlineData("MainWindow.Ops.Menus.cs", "Task<OpResult?> PasteAsync(")]
    [InlineData("MainWindow.Ops.Menus.cs", "Task<OpResult?> DeleteAsync(")]
    [InlineData("MainWindow.Ops.Menus.cs", "Task<FileItem?> NewFolderAsync(PaneTarget")]
    [InlineData("FilePane.Rename.cs", "async Task CommitRename(")]
    [InlineData("MainWindow.Ops.Menus.cs", "Task<string> UndoAsync(")]
    [InlineData("MainWindow.Ops.Menus.cs", "Task<string> RedoAsync(")]
    [InlineData("MainWindow.Ops.Menus.cs", "string Report(")]
    [InlineData("ArchiveUi.cs", "Task RunArchiveCommand(")]
    [InlineData("ArchiveUi.cs", "Task DeleteFromBinAsync(")]
    [InlineData("ArchiveUi.cs", "Task RecycleAsync(")]
    [InlineData("ArchiveUi.cs", "Task ExtractCommand(")]
    [InlineData("ArchiveUi.cs", "Task CompressAsync(")]
    [InlineData("ArchiveUi.cs", "void ShowNew(")]
    [InlineData("MainWindow.Dnd.Drop.cs", " DropFilesAsync(")]
    [InlineData("MainWindow.Dnd.Drop.cs", "Task AfterDrag(")]
    [InlineData("MainWindow.Dnd.Drop.cs", " ExecuteMenuCommand(")]
    [InlineData("MainWindow.Menu.cs", "Task RunContext(")]
    [InlineData("MainWindow.Dual.cs", "Task<OpResult?> SendToOtherAsync(")]
    public void OperationDoesNotRereadActivePane(string file, string declaration)
    {
        var body = Body(file, declaration);
        // la capture elle-même est la seule lecture permise
        body = Regex.Replace(body, @"(at \?\?= |var at = )Target\(\);", "");
        // dans un volet, Selection() est la sienne
        if (file.StartsWith("FilePane"))
            body = body.Replace("Selection()", "");
        var bad = Regex.Matches(body, @"\bActive\b(\.\w+)?|\bActivePane\b|\bSelection\(\)|\blist\.\w+").Select(m => m.Value).ToArray();
        Assert.True(bad.Length == 0, declaration + " : " + string.Join(", ", bad));
    }

    // Un volet ne connaît que lui-même : l'actif peut être l'autre.
    [Fact]
    public void PaneNeverReadsActivePane()
    {
        foreach (var path in Directory.GetFiles(Sources("FilePane.cs"), "FilePane*.cs"))
        {
            var code = Regex.Replace(File.ReadAllText(path), @"//.*", "");
            Assert.False(Regex.IsMatch(code, @"\b(ActivePane|shell\.Active)\b"), Path.GetFileName(path));
        }
    }

    static string Sources(string file)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(d.FullName, "src", "files", file)))
            d = d.Parent!;
        return Path.Combine(d.FullName, "src", "files");
    }

    static string Body(string file, string declaration)
    {
        var text = File.ReadAllText(Path.Combine(Sources(file), file));
        int at = text.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(at >= 0, declaration);
        int open = text.IndexOf('{', at), depth = 0, i = open;
        do
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}') depth--;
            i++;
        } while (depth > 0);
        return text[open..i];
    }
}
