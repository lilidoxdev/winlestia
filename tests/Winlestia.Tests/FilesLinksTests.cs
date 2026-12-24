using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

// Un dossier de OneDrive porte une marque de réanalyse sans être un lien. Il est imité ici par une vraie jonction, vers un dossier du
// même essai, dont l'étiquette lue est remplacée par celle de OneDrive ; la lecture réelle de l'étiquette est éprouvée à part.
public sealed class FilesLinksTests : IDisposable
{
    const uint Cloud = 0x9000601A, Junction = 0xA0000003, ThirdParty = 0x00001234;
    readonly TempDir dir = new();
    readonly Func<string, uint> tag = Links.TagOf;
    readonly bool noBin = FileOps.NoBin, quiet = FileOps.Quiet;
    readonly HashSet<string> cloud = new(StringComparer.OrdinalIgnoreCase), foreign = new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> links = new();

    public FilesLinksTests()
    {
        FileOps.Quiet = FileOps.NoBin = true;   // rien ne part dans la vraie Corbeille
        Links.TagOf = path => cloud.Contains(Seen(path)) ? Cloud : foreign.Contains(Seen(path)) ? ThirdParty : tag(path);
    }

    // L'objet que Windows vise vraiment : sans préfixe, il retire le point ou l'espace qui termine un nom.
    static string Seen(string path) => path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : Path.GetFullPath(path);

    public void Dispose()
    {
        (FileOps.NoBin, FileOps.Quiet, Links.TagOf) = (noBin, quiet, tag);
        foreach (var link in links.Where(Directory.Exists))
            Directory.Delete(link);   // le lien seul
        dir.Dispose();
    }

    string P(string name) => dir.Combine(name);

    void Link(string link, string target)
    {
        links.Add(link);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true
        };
        using var p = Process.Start(start)!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    // Un nom terminé par un point ou une espace ne se crée qu'avec le préfixe.
    void LinkExact(string link, string target)
    {
        Link(P("provisoire"), target);
        Directory.Move(@"\\?\" + P("provisoire"), @"\\?\" + link);
        links.Add(@"\\?\" + link);
    }

    static string[] Names(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        return archive.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
    }

    void EraseBin()
    {
        Write(P("bin\\$Ix"));
        new RecycleBinFiles(() => new[] { P("bin") }).Delete(new(P("bin\\$Rx"), P("bin\\$Ix"), P("x"), DateTime.Now, 0, true));
    }

    // Le dossier passe sous la garde de OneDrive : même contenu, avec une marque.
    void Mark(string path)
    {
        string kept = P("garde-" + cloud.Count);
        Directory.Move(path, kept);
        Link(path, kept);
        cloud.Add(path);
    }

    void Write(string path, int size = 1000)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
    }

    async Task<UndoJournal> Copy()
    {
        var r = await FileOps.Transfer(IntPtr.Zero, new[] { (P("src"), P("dest\\src")) }, false, new HashSet<string>());
        Assert.Null(r.Error);
        var journal = new UndoJournal();
        journal.Record(r);
        await Task.Delay(300);   // la photo prise en arrière-plan
        return journal;
    }

    static UndoContext On() => new(() => IntPtr.Zero, () => new HashSet<string>(), _ => throw new InvalidOperationException("question"));

    [Fact]
    public async Task Une_copie_avec_sous_dossiers_gardes_par_OneDrive_s_annule()
    {
        Write(P("src\\dedans\\a.txt"));
        Directory.CreateDirectory(P("dest"));
        var journal = await Copy();
        Mark(P("dest\\src\\dedans"));
        Assert.Null((await journal.UndoAsync(On()))!.Value.Result!.Error);
        Assert.False(Directory.Exists(P("dest\\src")));
    }

    [Fact]
    public async Task Un_ajout_dans_un_sous_dossier_vide_garde_par_OneDrive_empeche_l_annulation()
    {
        Directory.CreateDirectory(P("src\\vide"));
        Directory.CreateDirectory(P("dest"));
        var journal = await Copy();
        Mark(P("dest\\src\\vide"));
        Write(P("dest\\src\\vide\\ajout.txt"));
        Assert.Contains(L.T("undo.why.modified", "src"), (await journal.UndoAsync(On()))!.Value.Result!.Error);
        Assert.True(File.Exists(P("dest\\src\\vide\\ajout.txt")));
    }

    [Fact]
    public void La_photo_suit_OneDrive_mais_jamais_une_jonction()
    {
        Write(P("a\\sous\\b.txt"));
        Mark(P("a\\sous"));
        Write(P("ailleurs\\c.txt"));
        Link(P("a\\jonction"), P("ailleurs"));
        var photo = FileSnapshot.Take(P("a"), true);
        Assert.Equal((3, 1000L, true), (photo.Count, photo.Size, photo.Complete));   // sous, b.txt, jonction
    }

    // Étiquette illisible : on ignore ce que contient le dossier, l'annulation doit demander.
    [Fact]
    public void Une_etiquette_illisible_laisse_la_photo_incertaine()
    {
        Directory.CreateDirectory(P("ailleurs"));
        Directory.CreateDirectory(P("a"));
        Link(P("a\\b"), P("ailleurs"));
        Links.TagOf = _ => throw new IOException();
        Assert.False(FileSnapshot.Take(P("a"), true).Complete);
    }

    [Fact]
    public void La_taille_pour_la_Corbeille_compte_OneDrive_mais_pas_une_jonction()
    {
        Write(P("a\\sous\\b.txt"));
        Mark(P("a\\sous"));
        Assert.True(FileOps.Exceeds(P("a"), 999));
        Assert.False(FileOps.Exceeds(P("a"), 1000));
        Write(P("ailleurs\\c.txt"));
        Link(P("a\\jonction"), P("ailleurs"));
        Assert.False(FileOps.Exceeds(P("a"), 1000));
        Assert.False(FileOps.Exceeds(P("a\\jonction"), 10));   // seul le lien part
    }

    [Fact]
    public void Compresser_prend_le_contenu_garde_par_OneDrive_mais_pas_celui_d_une_jonction()
    {
        Write(P("a\\sous\\b.txt"));
        Mark(P("a\\sous"));
        Write(P("ailleurs\\c.txt"));
        Link(P("a\\jonction"), P("ailleurs"));
        ArchiveExtractor.Compress(new[] { P("a") }, P("a.zip"));
        using var zip = ZipFile.OpenRead(P("a.zip"));
        Assert.Equal(new[] { "a/", "a/jonction/", "a/sous/", "a/sous/b.txt" }, zip.Entries.Select(e => e.FullName).OrderBy(n => n));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Extraire_ecrit_dans_un_dossier_de_OneDrive_mais_pas_a_travers_une_jonction(bool kept)
    {
        Write(P("a\\b.txt"));
        ArchiveExtractor.Compress(new[] { P("a") }, P("a.zip"));
        Directory.CreateDirectory(P("dest"));
        Directory.CreateDirectory(P("ailleurs"));
        Link(P("dest\\a"), P("ailleurs"));
        if (kept)
            cloud.Add(P("dest\\a"));
        var r = ArchiveExtractor.Run(ArchiveExtractor.Plan(P("a.zip")), P("dest"), true, _ => ConflictChoice.Replace);
        Assert.Equal(kept, File.Exists(P("ailleurs\\b.txt")));
        Assert.Equal(kept, r.Rejected == 0);
    }

    // Le zip du dock ignore les liens et le signale ; tout le reste y est.
    [Fact]
    public void Le_zip_du_dock_prend_OneDrive_mais_pas_le_contenu_d_une_jonction()
    {
        Write(P("a\\sous\\b.txt"));
        Mark(P("a\\sous"));
        Write(P("choisi\\d.txt"));
        Mark(P("choisi"));
        Write(P("ailleurs\\c.txt"));
        Link(P("a\\jonction"), P("ailleurs"));
        Assert.False(PanneauxGlass.RecycleActions.Zip(new[] { P("a"), P("choisi") }, P("a.zip")));
        Assert.Equal(new[] { "a/", "a/sous/", "a/sous/b.txt", "choisi/", "choisi/d.txt" }, Names(P("a.zip")));
        Assert.True(PanneauxGlass.RecycleActions.Zip(new[] { P("choisi") }, P("entier.zip")));
    }

    // Lien symbolique imité : Windows n'en laisse pas créer sans droits particuliers.
    [Fact]
    public void Le_zip_du_dock_ignore_un_lien_symbolique_de_fichier()
    {
        Write(P("a\\b.txt"));
        Write(P("a\\lien.txt"), 0);
        SetTag(P("a\\lien.txt"));
        Links.TagOf = path => path.EndsWith("lien.txt", StringComparison.Ordinal) ? 0xA000000C : tag(path);
        Assert.False(PanneauxGlass.RecycleActions.Zip(new[] { P("a") }, P("a.zip")));
        Assert.Equal(new[] { "a/", "a/b.txt" }, Names(P("a.zip")));
    }

    // Seul un dossier de OneDrive se parcourt : une marque inconnue est tenue pour un lien, partout.
    [Fact]
    public async Task Une_marque_d_un_tiers_n_est_jamais_parcourue()
    {
        Write(P("ailleurs\\rapport.txt"));
        Directory.CreateDirectory(P("bin\\$Rx"));
        string marked = P("bin\\$Rx\\tiers");
        Link(marked, P("ailleurs"));
        foreign.Add(marked);
        string root = P("bin\\$Rx");
        Assert.Equal(1, FileSnapshot.Take(root, true).Count);
        Assert.False(FileOps.Exceeds(root, 10));
        Assert.Equal(new FolderTotals(0, 1, 0, 0), PreviewContent.Measure(new[] { root }, null, CancellationToken.None));
        ArchiveExtractor.Compress(new[] { root }, P("fichiers.zip"));
        Assert.Equal(new[] { "$Rx/", "$Rx/tiers/" }, Names(P("fichiers.zip")));
        Assert.False(PanneauxGlass.RecycleActions.Zip(new[] { root }, P("dock.zip")));
        Assert.Equal(new[] { "$Rx/" }, Names(P("dock.zip")));
        var found = new List<FileItem>();
        await new IndexedSearch { Indexed = _ => false }.RunAsync(root, SearchQuery.Parse("rapport", DateTime.Now), false, found.AddRange,
            CancellationToken.None);
        Assert.Empty(found);
        EraseBin();
        Assert.False(Directory.Exists(root));
        Assert.True(File.Exists(P("ailleurs\\rapport.txt")));
    }

    // `x.` et `x ` désignent `x` pour Windows, sauf avec le préfixe : l'étiquette et le parcours visent le même objet.
    [Theory]
    [InlineData("x.")]
    [InlineData("x ")]
    public void Une_jonction_au_nom_ambigu_ne_passe_pas_pour_son_voisin(string name)
    {
        Write(P("bin\\$Rx\\x\\c.txt"));
        Mark(P("bin\\$Rx\\x"));
        Write(P("ailleurs\\c.txt"));
        LinkExact(P("bin\\$Rx\\" + name), P("ailleurs"));
        string root = P("bin\\$Rx");
        Assert.Equal(Junction, tag(P("bin\\$Rx\\" + name)));
        var photo = FileSnapshot.Take(root, true);
        Assert.Equal((3, 1000L, true), (photo.Count, photo.Size, photo.Complete));   // x, x\c.txt, la jonction
        Assert.False(FileOps.Exceeds(root, 1000));
        // L'aperçu vient de Winlestia.Files.dll, qui a sa propre copie de Links : la même imitation y est posée.
        var twin = typeof(PreviewContent).Assembly.GetType("WinlestiaFiles.Links")!
            .GetField("TagOf", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        object? real = twin.GetValue(null);
        twin.SetValue(null, Links.TagOf);
        try
        {
            Assert.Equal(new FolderTotals(1, 2, 1000, 0), PreviewContent.Measure(new[] { root }, null, CancellationToken.None));
        }
        finally
        {
            twin.SetValue(null, real);
        }
        ArchiveExtractor.Compress(new[] { root }, P("fichiers.zip"));
        Assert.Equal(new[] { "$Rx/", "$Rx/x/", "$Rx/x/c.txt", $"$Rx/{name}/" }.OrderBy(n => n, StringComparer.Ordinal),
            Names(P("fichiers.zip")));
        Assert.False(PanneauxGlass.RecycleActions.Zip(new[] { root }, P("dock.zip")));
        Assert.Equal(new[] { "$Rx/", "$Rx/x/", "$Rx/x/c.txt" }, Names(P("dock.zip")));
    }

    [Theory]
    [InlineData("x.")]
    [InlineData("x ")]
    public void Supprimer_une_jonction_au_nom_ambigu_n_efface_rien_ailleurs(string name)
    {
        Write(P("bin\\$Rx\\x\\c.txt"));
        Mark(P("bin\\$Rx\\x"));
        Write(P("ailleurs\\c.txt"));
        LinkExact(P("bin\\$Rx\\" + name), P("ailleurs"));
        var error = Record.Exception(EraseBin);
        Assert.True(File.Exists(P("ailleurs\\c.txt")));
        Assert.Null(error);
        Assert.False(Directory.Exists(P("bin\\$Rx")));
        Assert.Empty(Directory.GetFiles(P("garde-0")));
    }

    // Le dossier `z` devient une jonction pendant que `a` s'efface : la liste déjà lue ne fait pas foi.
    [Fact]
    public void Un_dossier_remplace_par_une_jonction_pendant_la_suppression_n_est_pas_suivi()
    {
        Write(P("bin\\$Rx\\a\\b.txt"));
        Mark(P("bin\\$Rx\\a"));
        Directory.CreateDirectory(P("bin\\$Rx\\z"));
        Write(P("ailleurs\\c.txt"));
        var read = Links.TagOf;
        Links.TagOf = path =>
        {
            if (links.Count == 1)
            {
                Directory.Delete(P("bin\\$Rx\\z"));
                Link(P("bin\\$Rx\\z"), P("ailleurs"));
            }
            return read(path);
        };
        EraseBin();
        Assert.Equal(2, links.Count);
        Assert.True(File.Exists(P("ailleurs\\c.txt")));
        Assert.False(Directory.Exists(P("bin\\$Rx")));
    }

    [Fact]
    public void Le_zip_du_dock_echoue_plutot_que_d_omettre_un_dossier_illisible()
    {
        Directory.CreateDirectory(P("ailleurs"));
        Directory.CreateDirectory(P("a"));
        Link(P("a\\b"), P("ailleurs"));
        Links.TagOf = _ => throw new IOException();
        Assert.Throws<IOException>(() => PanneauxGlass.RecycleActions.Zip(new[] { P("a") }, P("a.zip")));
        Assert.Empty(Directory.GetFiles(P("")));   // ni archive, ni reste
    }

    [Fact]
    public async Task La_recherche_sans_index_entre_dans_OneDrive_mais_pas_dans_une_jonction()
    {
        Write(P("a\\sous\\rapport1.txt"));
        Mark(P("a\\sous"));
        Write(P("ailleurs\\rapport2.txt"));
        Link(P("a\\jonction"), P("ailleurs"));
        Write(P("a\\zone\\rapport3.txt"));
        Assert.Equal(new[] { "rapport1.txt", "rapport3.txt" }, await Search());
        // Une étiquette illisible écarte ce dossier, pas le reste de la recherche.
        Links.TagOf = _ => throw new IOException();
        Assert.Equal(new[] { "rapport3.txt" }, await Search());

        async Task<IEnumerable<string>> Search()
        {
            var found = new List<FileItem>();
            var walk = new IndexedSearch { Indexed = _ => false };
            await walk.RunAsync(P("a"), SearchQuery.Parse("rapport", DateTime.Now), false, found.AddRange, CancellationToken.None);
            return found.Select(i => i.Name).OrderBy(n => n);
        }
    }

    // Corbeille imitée dans le dossier de l'essai, jamais la vraie.
    [Fact]
    public void Supprimer_definitivement_vide_OneDrive_sans_suivre_une_jonction()
    {
        Write(P("bin\\$Rx\\sous\\b.txt"));
        Mark(P("bin\\$Rx\\sous"));
        Write(P("ailleurs\\c.txt"));
        Link(P("bin\\$Rx\\jonction"), P("ailleurs"));
        Write(P("bin\\$Ix"));
        // Sans l'imitation, retirer la jonction suffirait : Windows refuse de retirer un vrai dossier de OneDrive encore plein.
        new RecycleBinFiles(() => new[] { P("bin") }).Delete(new(P("bin\\$Rx"), P("bin\\$Ix"), P("x"), DateTime.Now, 0, true));
        Assert.False(Directory.Exists(P("bin\\$Rx")));
        Assert.Empty(Directory.GetFiles(P("garde-0")));
        Assert.True(File.Exists(P("ailleurs\\c.txt")));
    }

    // ---- lecture réelle de l'étiquette ----

    [Fact]
    public void L_etiquette_reelle_distingue_une_jonction_d_une_autre_marque()
    {
        Directory.CreateDirectory(P("ailleurs"));
        Link(P("jonction"), P("ailleurs"));
        Directory.CreateDirectory(P("marque"));
        SetTag(P("marque"));
        Assert.Equal(new[] { Junction, ThirdParty, 0u }, new[] { tag(P("jonction")), tag(P("marque") + "\\"), tag(P("ailleurs")) });
        Assert.True(Links.IsLink(new DirectoryInfo(P("jonction"))));
        Assert.True(Links.IsLink(new DirectoryInfo(P("marque"))));   // inconnue : jamais parcourue
        Directory.Delete(P("marque"));
    }

    [Fact]
    public void L_etiquette_se_lit_aussi_sur_un_chemin_long()
    {
        string deep = @"\\?\" + P(string.Join('\\', Enumerable.Repeat(new string('n', 60), 5)));
        Directory.CreateDirectory(deep);
        Assert.Equal(0u, tag(deep[4..]));
        Assert.Throws<IOException>(() => tag(P("absent")));
    }

    // Marque d'un tiers, qui n'est pas un lien, comme celle de OneDrive. Aucun pilote ne la connaît : le dossier ne s'ouvre pas.
    static void SetTag(string path)
    {
        using var folder = CreateFileW(path, 0x40000000, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        var data = new byte[28];
        BitConverter.GetBytes(ThirdParty).CopyTo(data, 0);
        BitConverter.GetBytes((ushort)4).CopyTo(data, 4);
        Guid.NewGuid().ToByteArray().CopyTo(data, 8);
        Assert.True(DeviceIoControl(folder, 0x000900A4 /* FSCTL_SET_REPARSE_POINT */, data, data.Length, IntPtr.Zero, 0, out _,
            IntPtr.Zero),
            Marshal.GetLastWin32Error().ToString());
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, int share, IntPtr security, int mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte[] data, int size, IntPtr result, int room, out int got,
        IntPtr over);

    [Theory]
    [InlineData(@"C:\a\x.", @"\\?\C:\a\x.")]
    [InlineData(@"C:\a\x.\b", @"\\?\C:\a\x.\b")]
    [InlineData(@"C:/a/x /b\", @"\\?\C:\a\x \b")]
    [InlineData(@"C:\a\b\..\c", @"\\?\C:\a\c")]
    [InlineData(@"C:\", @"\\?\C:\")]
    [InlineData(@"\\serveur\partage\x.", @"\\?\UNC\serveur\partage\x.")]
    [InlineData(@"\\?\C:\a\x.", @"\\?\C:\a\x.")]
    [InlineData(@"\\?\UNC\serveur\partage\x ", @"\\?\UNC\serveur\partage\x ")]
    public void Un_chemin_exact_garde_chaque_nom(string path, string exact) => Assert.Equal(exact, Links.Exact(path));
}
