using System;
using System.IO;
using System.Linq;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public sealed class FilesFolderPrefsTests : IDisposable
{
    readonly TempDir dir = new();
    string File0 => dir.Combine("reglages", "folders.json");
    public void Dispose() => dir.Dispose();

    static readonly FolderView Custom = new("large", new SortSpec(SortColumn.Size, false, true), new GroupSpec(GroupBy.Type, false), 96,
        new ColumnSet(new[] { new ColumnState(ColumnId.Name, 300), new ColumnState(ColumnId.Size, 90) }));

    static void Same(FolderView a, FolderView b)
    {
        Assert.Equal(a with { Columns = null }, b with { Columns = null });
        Assert.Equal(a.Columns?.Columns, b.Columns?.Columns);
    }

    [Fact]
    public void Memorise_par_dossier_et_relit()
    {
        var p = new FolderPrefs(File0);
        Same(FolderView.Default, p.Get(@"C:\a"));
        p.Set(@"C:\a\", Custom);
        var again = new FolderPrefs(File0);
        Same(Custom, again.Get(@"c:\A"));
        Assert.True(again.Has(@"C:\a"));
        Same(FolderView.Default with { View = "list" }, again.Get(@"C:\b", FolderView.Default with { View = "list" }));
        again.Reset(@"C:\a");
        Assert.False(new FolderPrefs(File0).Has(@"C:\a"));
    }

    [Fact]
    public void Valeur_par_defaut_appliquee_a_tous()
    {
        var p = new FolderPrefs(File0);
        p.Set(@"C:\a", FolderView.Default);
        p.SetDefault(Custom);
        Same(Custom, new FolderPrefs(File0).Get(@"C:\a", FolderView.Default));
        p.ResetAll();
        Same(FolderView.Default, new FolderPrefs(File0).Get(@"C:\a"));
    }

    [Fact]
    public void Deux_instances_ne_s_effacent_pas()
    {
        FolderPrefs a = new(File0), b = new(File0);
        a.Get("x");
        b.Get("x");
        a.Set(@"C:\a", Custom);
        b.Set(@"C:\b", Custom);
        var c = new FolderPrefs(File0);
        Assert.True(c.Has(@"C:\a") && c.Has(@"C:\b"));
    }

    [Fact]
    public void Fichier_borne_en_nombre_et_en_taille()
    {
        Directory.CreateDirectory(dir.Combine("reglages"));
        string many = string.Join(",", Enumerable.Range(0, 1500).Select(i => $"{{\"Path\":\"C:\\\\{i}\",\"View\":\"list\"}}"));
        File.WriteAllText(File0, "{\"Folders\":[" + many + "]}");
        var p = new FolderPrefs(File0);
        p.Set(@"C:\neuf", Custom);
        Assert.False(p.Has(@"C:\500"));
        Assert.True(p.Has(@"C:\501") && p.Has(@"C:\neuf"));
        many = string.Join(",", Enumerable.Range(0, 900).Select(i => $"{{\"Path\":\"C:\\\\{i}{new string('x', 2000)}\"}}"));
        File.WriteAllText(File0, "{\"Folders\":[" + many + "]}");
        p.Set(@"C:\neuf", Custom);
        Assert.True(new FileInfo(File0).Length <= FolderPrefs.MaxBytes);
        Assert.True(p.Has(@"C:\neuf"));
    }

    [Theory]
    [InlineData("pas du json")]
    [InlineData("null")]
    public void Fichier_illisible_mis_de_cote(string text)
    {
        Directory.CreateDirectory(dir.Combine("reglages"));
        File.WriteAllText(File0, text);
        var p = new FolderPrefs(File0);
        Same(FolderView.Default, p.Get(@"C:\a"));
        Assert.Equal(text, File.ReadAllText(Directory.GetFiles(dir.Combine("reglages"), "*.bak").Single()));
    }

    [Fact]
    public void Valeurs_inconnues_remplacees_et_champs_futurs_gardes()
    {
        Directory.CreateDirectory(dir.Combine("reglages"));
        File.WriteAllText(
            File0, "{\"Futur\":1,\"Folders\":[null,{\"Path\":\"C:\\\\a\",\"View\":\"hologramme\",\"Sort\":\"99\",\"IconSize\":9999,"
            + "\"Columns\":[null,{\"Id\":\"zz\"}]}]}");
        var p = new FolderPrefs(File0);
        var v = p.Get(@"C:\a");
        Assert.Equal(("details", SortSpec.Default, 256), (v.View, v.Sort, v.IconSize));
        Assert.Equal(ColumnId.Name, v.Columns!.Columns.Single().Id);
        p.Set(@"C:\b", Custom);
        Assert.Contains("\"Futur\":1", File.ReadAllText(File0));
    }

    [Fact]
    public void Fichier_verrouille_ni_perdu_ni_ecrase()
    {
        new FolderPrefs(File0).Set(@"C:\a", Custom);
        var p = new FolderPrefs(File0);
        using (new FileStream(File0, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            p.Set(@"C:\b", Custom);
            Assert.True(p.Has(@"C:\b"));
        }
        p.Set(@"C:\c", Custom);
        var again = new FolderPrefs(File0);
        Assert.All(new[] { @"C:\a", @"C:\b", @"C:\c" }, f => Assert.True(again.Has(f)));
    }
}
