using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

// `x.` et `x ` : Windows y retire le point ou l'espace et vise le voisin `x`. Aucune opération n'est lancée sur un tel nom, seul ou
// dans une sélection. Dossiers temporaires seulement, et rien ne part dans la vraie Corbeille.
public sealed class FilesAmbiguousNamesTests : IDisposable
{
    readonly TempDir dir = new();
    readonly bool noBin = FileOps.NoBin, quiet = FileOps.Quiet;
    readonly Action<string> toBin = PanneauxGlass.RecycleActions.ToBin;

    public FilesAmbiguousNamesTests() => FileOps.Quiet = FileOps.NoBin = true;

    public void Dispose()
    {
        (FileOps.NoBin, FileOps.Quiet, PanneauxGlass.RecycleActions.ToBin) = (noBin, quiet, toBin);
        foreach (string entry in Directory.GetDirectories(Exact(dir.Path)))
            Directory.Delete(entry, true);
        foreach (string entry in Directory.GetFiles(Exact(dir.Path)))
            File.Delete(entry);
        dir.Dispose();
    }

    string P(string name) => dir.Combine(name);
    static string Exact(string path) => @"\\?\" + path;

    // Le nom fautif et son voisin, avec un contenu qui les distingue.
    void Pair(string odd, bool folder)
    {
        foreach (string name in new[] { "x", odd })
            if (folder)
            {
                Directory.CreateDirectory(Exact(P(name)));
                File.WriteAllText(Exact(P(name) + "\\dedans.txt"), name);
            }
            else
                File.WriteAllText(Exact(P(name)), name);
        Directory.CreateDirectory(P("dest"));
        File.WriteAllText(P("a.txt"), "a");
        File.WriteAllText(P("b.txt"), "b");
    }

    string[] State() => Directory.EnumerateFileSystemEntries(Exact(dir.Path), "*", SearchOption.AllDirectories)
        .Select(p => p + "=" + (Directory.Exists(p) ? "" : File.ReadAllText(p))).OrderBy(p => p, StringComparer.Ordinal).ToArray();

    static string Told(string odd) => L.T("ops.ambiguous", odd, "x");

    async Task Refuses(string odd, Func<Task<OpResult>> run)
    {
        int started = 0;
        void Count() => started++;
        var before = State();
        FileOps.Starting += Count;
        OpResult r;
        try
        {
            r = await run().WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally { FileOps.Starting -= Count; }
        Assert.Equal(before, State());
        Assert.Equal((Told(odd), true, true, 0, 0), (r.Error, r.Refused, r.Aborted, r.Log.Count, started));
    }

    Task<OpResult> Do(string operation, params string[] names)
    {
        var none = new HashSet<string>();
        var paths = names.Select(P).ToArray();
        return operation switch
        {
            "corbeille" => FileOps.Delete(IntPtr.Zero, paths, false, none),
            "annulation" => FileOps.Delete(IntPtr.Zero, paths, false, none, true),
            "définitive" => FileOps.Delete(IntPtr.Zero, paths, true, none),
            "déplacement" => FileOps.Copy(IntPtr.Zero, paths, P("dest"), true, none),
            "copie" => FileOps.Copy(IntPtr.Zero, paths, P("dest"), false, none),
            "série" => FileOps.RenameMany(IntPtr.Zero, paths.Select(p => new RenamePair(p, p.TrimEnd('.', ' ') + "-neuf")).ToList(), () =>
            none),
            "transfert" => FileOps.Transfer(IntPtr.Zero, paths.Select((p, i) => (p, P("dest\\" + i))).ToList(), true, none),
            _ => FileOps.Rename(IntPtr.Zero, paths[0], "neuf", none)
        };
    }

    public static TheoryData<string, string, bool> Every()
    {
        var all = new TheoryData<string, string, bool>();
        foreach (string operation in new[] { "corbeille", "annulation", "définitive", "déplacement", "copie", "série", "transfert", "nom" })
            foreach (string odd in new[] { "x.", "x " })
                foreach (bool folder in new[] { true, false })
                    all.Add(operation, odd, folder);
        return all;
    }

    [Theory, MemberData(nameof(Every))]
    public async Task Rien_n_est_lance_et_le_voisin_reste(string operation, string odd, bool folder)
    {
        Pair(odd, folder);
        await Refuses(odd, () => Do(operation, odd));
    }

    [Theory]
    [InlineData("corbeille"), InlineData("définitive"), InlineData("déplacement"), InlineData("copie"), InlineData("série")]
    [InlineData("transfert")]
    public async Task Une_selection_melangee_est_refusee_en_entier(string operation)
    {
        Pair("x.", true);
        await Refuses("x.", () => Do(operation, "a.txt", "x.", "b.txt"));
    }

    [Theory]
    [InlineData("définitive"), InlineData("déplacement"), InlineData("nom")]
    public async Task Un_element_dans_un_tel_dossier_aussi(string operation)
    {
        Pair("x.", true);
        await Refuses("x.", () => Do(operation, "x.\\dedans.txt"));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task La_destination_compte_autant_que_la_source(bool move)
    {
        Pair("x.", true);
        var none = new HashSet<string>();
        await Refuses("x.", () => FileOps.Copy(IntPtr.Zero, new[] { P("a.txt") }, P("x."), move, none));
        await Refuses("x.", () => FileOps.Transfer(IntPtr.Zero, new[] { (P("a.txt"), P("x.\\a.txt")) }, move, none));
        await Refuses("x.", () => FileOps.NewFolder(IntPtr.Zero, P("x."), "neuf", none));
    }

    [Fact]
    public async Task Annuler_ne_depose_rien_chez_le_voisin()
    {
        Pair("x.", true);
        var moved = await FileOps.Copy(IntPtr.Zero, new[] { P("a.txt") }, P("dest"), true, new HashSet<string>());
        var asked = new OpResult();
        asked.Log.Add(new Done(DoneKind.Move, P("x.\\a.txt"), P("dest\\a.txt")));
        foreach (var (path, photo) in moved.Photos)
            asked.Photos[path] = photo;
        var journal = new UndoJournal();
        journal.Record(asked);
        await Refuses("x.", async () => (await journal.UndoAsync(new(() => IntPtr.Zero, () => new HashSet<string>(), _ =>
            false)))!.Value.Result!);
    }

    [Fact]
    public async Task Les_noms_ordinaires_passent_toujours()
    {
        foreach (string name in new[] { ".cache", "x..y", " devant.txt" })
        {
            File.WriteAllText(P(name), name);
            var r = await FileOps.Delete(IntPtr.Zero, new[] { P(name) }, true, new HashSet<string>());
            Assert.Null(r.Error);
            Assert.False(File.Exists(P(name)));
        }
    }

    [Theory]
    [InlineData(@"C:\a\x.", "x."), InlineData(@"C:\a\x ", "x "), InlineData(@"C:\a\x.\b", "x."), InlineData(@"C:\x. .\b.txt", "x. .")]
    [InlineData(@"C:\a\...", "..."), InlineData(@"C:\a\x.\", "x."), InlineData("C:/a/x./b", "x."), InlineData(@"\\?\C:\a\x.", "x.")]
    [InlineData(@"\\serveur\partage\x.", "x."), InlineData(@"\\?\UNC\serveur\partage\x \b", "x ")]
    [InlineData("", null), InlineData(null, null), InlineData(@"C:\", null), InlineData("C:", null), InlineData(@"\\?\C:\", null)]
    [InlineData(@"C:\a\.\b", null), InlineData(@"C:\a\..\b", null), InlineData(@"C:\a\..", null), InlineData(@"C:\.git\x.y", null)]
    [InlineData(@"C:\a\ b", null), InlineData(@"C:\a..b\c d", null), InlineData(@"\\serveur\partage", null)]
    [InlineData(@"\\serveur.\partage\", null), InlineData(@"\\?\UNC\serveur\partage\b", null)]
    [InlineData("shell:RecycleBinFolder", null), InlineData("::{645FF040-5081-101B-9F08-00AA002F954E}", null)]
    public void Le_nom_fautif_est_cite(string? path, string? name) => Assert.Equal(name, Links.Ambiguous(path));

    [Fact]
    public void Le_message_existe_dans_les_quatre_langues()
    {
        var texts = new[] { "En", "Fr", "Es", "Ru" }.Select(lang => ((Dictionary<string, string>)typeof(L)
            .GetField(lang, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!)["ops.ambiguous"]).ToArray();
        Assert.Equal(4, texts.Distinct().Count());
        Assert.All(texts, text => Assert.True(text.Contains("{0}") && text.Contains("{1}")));
    }

    // ---- hors de FileOps ----

    [Theory, InlineData("x."), InlineData("x.\\rendu.txt")]
    public void La_restauration_ne_depose_rien_chez_le_voisin(string original)
    {
        Pair("x.", true);
        File.WriteAllText(P("$Rab.txt"), "jeté");
        File.WriteAllText(P("$Iab.txt"), "fiche");
        if (original == "x.")
            Directory.Delete(P("x"), true);   // la place du voisin est libre : il renaîtrait sous un autre nom
        var before = State();
        Assert.Throws<IOException>(() => new RecycleBinFiles(() =>
            Array.Empty<string>()).Restore(new RecycledItem(P("$Rab.txt"), P("$Iab.txt"), P(original), default, 4,
            false)));
        Assert.Equal(before, State());
    }

    [Fact]
    public void Une_archive_ne_s_extrait_ni_ne_s_ecrit_chez_le_voisin()
    {
        Pair("x.", true);
        using (var zip = ZipFile.Open(P("z.zip"), ZipArchiveMode.Create))
            zip.CreateEntry("dedans.txt");
        var plan = ArchiveExtractor.Plan(P("z.zip"));
        var before = State();
        Assert.Throws<IOException>(() => ArchiveExtractor.Run(plan, P("x."), true, _ => ConflictChoice.Replace));
        Assert.Throws<IOException>(() => ArchiveNames.Destination(P("x."), P("z.zip")));
        Assert.Throws<IOException>(() => ArchiveExtractor.Compress(new[] { P("a.txt") }, P("x.\\n.zip")));
        Assert.Throws<IOException>(() => ArchiveExtractor.Compress(new[] { P("a.txt") }, P("x.")));
        Assert.Throws<IOException>(() => PanneauxGlass.RecycleActions.Zip(new[] { P("a.txt") }, P("x.")));
        Assert.Equal(before, State());
    }

    // Le menu de Windows et le glisser agiraient sur le voisin.
    [Fact]
    public void Le_menu_de_Windows_ne_vise_pas_le_voisin()
    {
        Pair("x.", true);
        var items = typeof(PreviewContent).Assembly.GetType("WinlestiaFiles.ShellItems")!;
        object? Call(string method, object argument)
        {
            object? made = null;
            var thread = new Thread(() =>
            {
                made = items.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new[] { argument });
                (made as IDisposable)?.Dispose();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(30000));
            return made;
        }
        Assert.NotNull(Call("Of", new[] { P("x") }));
        Assert.NotNull(Call("OfFolder", P("x")));
        Assert.Null(Call("Of", new[] { P("a.txt"), P("x.") }));
        Assert.Null(Call("OfFolder", P("x.")));
    }

    [Theory, InlineData("x.", true), InlineData("x ", true), InlineData("x.", false)]
    public void Le_dock_ne_jette_pas_le_voisin(string odd, bool folder)
    {
        Pair(odd, folder);
        var sent = new List<string>();
        PanneauxGlass.RecycleActions.ToBin = sent.Add;
        Assert.Equal(0, PanneauxGlass.RecycleActions.Recycle(new[] { P("a.txt"), P(odd) }));
        Assert.Empty(sent);
        PanneauxGlass.RecycleActions.Recycle(new[] { P("a.txt") });
        Assert.Equal(new[] { P("a.txt") }, sent);
    }
}
