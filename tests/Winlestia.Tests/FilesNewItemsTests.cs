using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public class FilesNewItemsTests
{
    sealed class Fake : INewItemSource
    {
        internal readonly Dictionary<(string, string), object> Values = new();
        internal readonly HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase);
        internal int Reads;
        internal List<string> Exts = new();
        internal Fake Add(string ext, string sub, string name, object value)
        {
            if (!Exts.Contains(ext))
                Exts.Add(ext);
            Values[(ext + sub, name)] = value;
            return this;
        }
        public IEnumerable<string> Extensions()
        {
            Reads++;
            return Exts;
        }
        public object? Value(string key, string name) => Values.GetValueOrDefault((key, name));
        public bool HasKey(string key) => Values.Keys.Any(k => k.Item1 == key);
        public string? TypeName(string extension) => extension == ".txt" ? "Document texte" : null;
        public string? Localize(string text) => text == "@a.dll,-1" ? "Mon document.txt" : text.StartsWith('@') ? null : text;
        public ImageSource? Icon(string extension, string? iconPath) => null;
        public IReadOnlyList<string> TemplateFolders() => new[] { @"C:\Modeles" };
        public bool FileExists(string path) => Files.Contains(path);
    }

    [Fact]
    public void Lit_NullFile_Data_et_FileName_directs_ou_sous_le_ProgID()
    {
        var f = new Fake();
        f.Add(".txt", "", "", "txtfile").Add(".txt", @"\txtfile\ShellNew", "NullFile", "")
            .Add(".txt", @"\txtfile\ShellNew", "ItemName", "@a.dll,-1");
        f.Add(".rtf", @"\ShellNew", "Data", "{\\rtf1}").Add(".bin", @"\ShellNew", "Data", new byte[] { 1, 2 });
        f.Add(".doc", @"\ShellNew", "FileName", "modele.doc");
        f.Files.Add(@"C:\Modeles\modele.doc");
        var list = NewItems.Read(f);
        var txt = list.Single(t => t.Extension == ".txt");
        Assert.Equal((NewItemKind.Empty, "Document texte", "Mon document"), (txt.Kind, txt.Name, txt.BaseName));
        Assert.Equal("{\\rtf1}"u8.ToArray(), list.Single(t => t.Extension == ".rtf").Data);
        Assert.Equal(new byte[] { 1, 2 }, list.Single(t => t.Extension == ".bin").Data);
        Assert.Equal(@"C:\Modeles\modele.doc", list.Single(t => t.Extension == ".doc").TemplatePath);
    }

    [Fact]
    public void Ignore_Command_Handler_et_modeles_absents_ou_douteux_sauf_raccourci()
    {
        var f = new Fake();
        f.Add(".cmdx", @"\ShellNew", "Command", "calc.exe").Add(".hnd", @"\ShellNew", "Handler", "{x}");
        f.Add(".abs", @"\ShellNew", "FileName", "absent.abs").Add(".net", @"\ShellNew", "FileName", @"\\srv\p\m.net");
        f.Add(".up", @"\ShellNew", "FileName", @"..\m.up").Add("Folder", @"\ShellNew", "NullFile", "")
            .Add(".zzz", @"\ShellNew", "NullFile", "");
        f.Add(".lnk", @"\ShellNew", "Command", "autre.exe");
        f.Files.UnionWith(new[] { @"\\srv\p\m.net", @"C:\Modeles\..\m.up" });
        var list = NewItems.Read(f);
        Assert.Equal(new[] { ".lnk", ".txt", ".zzz" }, list.Select(t => t.Extension).OrderBy(x => x));
        Assert.Equal(NewItemKind.Shortcut, list.Single(t => t.Extension == ".lnk").Kind);
        // Le texte vide est propose meme sans ShellNew (Bloc-notes du Store).
        Assert.Equal(NewItemKind.Empty, list.Single(t => t.Extension == ".txt").Kind);
    }

    [Fact]
    public async Task Cache_relu_seulement_a_la_demande()
    {
        var before = NewItems.Source;
        var f = new Fake().Add(".zzz", @"\ShellNew", "NullFile", "");
        try
        {
            NewItems.Source = f;
            await NewItems.LoadAsync(true);
            int reads = f.Reads;
            await NewItems.LoadAsync();
            Assert.Equal(reads, f.Reads);
            f.Add(".yyy", @"\ShellNew", "NullFile", "");
            Assert.DoesNotContain(NewItems.Cached, t => t.Extension == ".yyy");
            await NewItems.LoadAsync(true);
            Assert.Contains(NewItems.Cached, t => t.Extension == ".yyy");
        }
        finally { NewItems.Source = before; }
    }

    static Task<OpResult> Create(string dir, NewItemTemplate t)
    {
        FileOps.Quiet = true;
        return NewItems.CreateAsync(IntPtr.Zero, dir, t, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { dir });
    }

    [Fact]
    public async Task Cree_avec_un_nom_libre_et_rend_le_chemin()
    {
        using var dir = new TempDir();
        var t = new NewItemTemplate(".txt", "Texte", "Nouveau", NewItemKind.Data, new byte[] { 65, 66 });
        string? a = NewItems.CreatedPath(await Create(dir.Path, t)), b = NewItems.CreatedPath(await Create(dir.Path, t));
        Assert.Equal(new[] { dir.Combine("Nouveau.txt"), dir.Combine("Nouveau (2).txt") }, new[] { a, b });
        Assert.Equal("AB", File.ReadAllText(b!));
        var empty = await Create(dir.Path, t with { Kind = NewItemKind.Empty, Extension = ".vide" });
        Assert.Equal(0, new FileInfo(NewItems.CreatedPath(empty)!).Length);
    }

    [Fact]
    public async Task Modele_disparu_ou_dossier_virtuel_donnent_un_message()
    {
        using var dir = new TempDir();
        var gone = await Create(dir.Path, new(".x", "X", "X", NewItemKind.Template, null, dir.Combine("absent")));
        Assert.NotNull(gone.Error);
        Assert.Null(NewItems.CreatedPath(gone));
        Assert.NotNull((await Create("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", new(".x", "X", "X", NewItemKind.Empty))).Error);
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public async Task Raccourci_confie_a_l_assistant_et_retire_s_il_echoue()
    {
        using var dir = new TempDir();
        var before = NewItems.ShortcutWizard;
        var seen = new List<string>();
        var t = new NewItemTemplate(".lnk", "Raccourci", "Nouveau raccourci", NewItemKind.Shortcut);
        try
        {
            NewItems.ShortcutWizard = p => { seen.Add(p); return seen.Count == 1; };
            var ok = await Create(dir.Path, t);
            Assert.Equal(seen[0], NewItems.CreatedPath(ok));
            Assert.NotNull((await Create(dir.Path, t)).Error);
            Assert.False(File.Exists(seen[1]));
        }
        finally { NewItems.ShortcutWizard = before; }
    }

    [Fact]
    public async Task Registre_reel_lu_sans_erreur()
    {
        IReadOnlyList<NewItemTemplate> list = Array.Empty<NewItemTemplate>();
        await ShellSta.Run("test", () => list = NewItems.Read(new WindowsNewItemSource()));
        Assert.All(list, t => Assert.True(t.Name.Length > 0 && t.BaseName.Length > 0 && t.Icon is null or { IsFrozen: true }));
        Assert.Contains(list, t => t.Extension == ".txt" || t.Kind == NewItemKind.Shortcut);
    }

    [Fact]
    public void Textes_complets_dans_les_deux_langues()
    {
        Assert.All(ExtrasText.Ids, id => Assert.NotEqual(id, ExtrasText.T(id, 1, 2)));
        Assert.Equal("inconnu", ExtrasText.T("inconnu"));
    }
}
