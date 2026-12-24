using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public sealed class FilesShortcutOpsTests : IDisposable
{
    readonly Func<System.Windows.Window?, string, string?, string?> picker = ShortcutOps.PickFolder;
    readonly TempDir dir = new();
    readonly string file, dest;
    readonly HashSet<string> watch = new();

    public FilesShortcutOpsTests()
    {
        FileOps.Quiet = true;
        file = dir.Combine("src", "é photo.txt");
        dest = dir.Combine("dest");
        Directory.CreateDirectory(dir.Combine("src"));
        Directory.CreateDirectory(dest);
        File.WriteAllText(file, "x");
        ShortcutOps.PickFolder = (_, _, _) => null;
    }

    public void Dispose()
    {
        ShortcutOps.PickFolder = picker;
        dir.Dispose();
    }

    static LinkTarget? Read(string link) => ShellSta.Run("lire", () => ShellLink.Read(link)).GetAwaiter().GetResult();

    [Fact]
    public async Task Cree_des_raccourcis_lisibles_avec_des_noms_uniques()
    {
        var r = await ShortcutOps.CreateAsync(IntPtr.Zero, new[] { file, file, dir.Combine("src") }, dest, watch);
        Assert.Null(r.Error);
        var links = r.Log.Select(d => d.Dst!).ToList();
        Assert.Equal(3, links.Distinct().Count());
        Assert.All(links, l => Assert.True(File.Exists(l)));
        Assert.Equal(new LinkTarget(file, false), Read(links[0]));
        Assert.Equal(new LinkTarget(dir.Combine("src"), true), Read(links[2]));
        Assert.Empty(watch);
        // Raccourci d'un raccourci : copie qui vise la même cible.
        var again = await ShortcutOps.CreateAsync(IntPtr.Zero, new[] { links[0] }, dest, watch);
        Assert.Equal(file, Read(again.Log.Single().Dst!)!.Path);
    }

    [Fact]
    public async Task Refuse_un_dossier_ou_l_on_ne_peut_pas_ecrire()
    {
        Assert.NotNull((await ShortcutOps.CreateAsync(IntPtr.Zero, new[] { file }, "::{645FF040}", watch)).Error);
    }

    [Fact]
    public void Nom_du_raccourci()
    {
        Assert.Equal(ExtrasText.T("link.suffix", "a.txt") + ".lnk", ShortcutOps.LinkName(@"C:\x\a.txt"));
        Assert.Equal(ExtrasText.T("link.suffix", "D") + ".lnk", ShortcutOps.LinkName(@"D:\"));
    }

    [Fact]
    public async Task Copier_puis_deplacer_vers_le_dossier_choisi()
    {
        Assert.Null(await ShortcutOps.SendToAsync(null, new[] { file }, false, null, watch));
        ShortcutOps.PickFolder = (_, _, _) => dest;
        var copy = await ShortcutOps.SendToAsync(null, new[] { file }, false, null, watch);
        Assert.Equal(DoneKind.Copy, copy!.Log.Single().Kind);
        Assert.True(File.Exists(file) && File.Exists(Path.Combine(dest, "é photo.txt")));
        ShortcutOps.PickFolder = (_, _, _) => dir.Path;
        Assert.Equal(DoneKind.Move, (await ShortcutOps.SendToAsync(null, new[] { file }, true, null, watch))!.Log.Single().Kind);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Refuse_un_dossier_place_dans_lui_meme()
    {
        string src = dir.Combine("src"), inner = dir.Combine("src", "sous");
        ShortcutOps.PickFolder = (_, _, _) => inner;
        Assert.Equal(ExtrasText.T("to.inside"), (await ShortcutOps.SendToAsync(null, new[] { src }, true, null, watch))!.Error);
        var on = ShortcutOps.RightDropChoices(new[] { src }, inner, 7).Where(e => e.Enabled).Select(e => e.Choice);
        Assert.Equal(new[] { DropChoice.Link, DropChoice.Cancel }, on);
    }

    [Theory]
    [InlineData(@"C:\b", 7, "Copy,Move,Link,Cancel")]
    [InlineData(@"C:\A\", 7, "Copy,Link,Cancel")]
    [InlineData(@"C:\b", 1, "Copy,Link,Cancel")]
    [InlineData(@"C:\b", 0, "Cancel")]
    [InlineData("::{645FF040}", 7, "Cancel")]
    public void Menu_du_glisser_droit(string folder, int effects, string expected)
    {
        var all = ShortcutOps.RightDropChoices(new[] { @"C:\a\f.txt" }, folder, effects);
        Assert.Equal(new[] { DropChoice.Copy, DropChoice.Move, DropChoice.Link, DropChoice.Cancel }, all.Select(e => e.Choice));
        Assert.Equal(expected, string.Join(",", all.Where(e => e.Enabled).Select(e => e.Choice)));
    }

    [Fact]
    public async Task Depot_execute_le_choix()
    {
        Assert.Null(await ShortcutOps.DropAsync(IntPtr.Zero, DropChoice.Cancel, new[] { file }, dest, watch));
        await ShortcutOps.DropAsync(IntPtr.Zero, DropChoice.Link, new[] { file }, dest, watch);
        await ShortcutOps.DropAsync(IntPtr.Zero, DropChoice.Copy, new[] { file }, dest, watch);
        Assert.Equal(2, Directory.GetFiles(dest).Length);
        Assert.True(File.Exists(file));
        // Copier sur place : IFileOperation donne un nouveau nom au lieu d'écraser.
        await ShortcutOps.DropAsync(IntPtr.Zero, DropChoice.Copy, new[] { file }, dir.Combine("src"), watch);
        Assert.Equal(2, Directory.GetFiles(dir.Combine("src")).Length);
    }
}
