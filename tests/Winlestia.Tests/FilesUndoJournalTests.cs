using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public sealed class FilesUndoJournalTests : IDisposable
{
    readonly TempDir dir = new();
    readonly UndoJournal journal = new();
    readonly List<string> asked = new();
    readonly bool noBin = FileOps.NoBin, quiet = FileOps.Quiet;
    readonly Func<string, string?, List<UndoJournal.BinItem>> bin = UndoJournal.Bin;
    readonly int max = FileSnapshot.MaxEntries;
    bool answer;

    public FilesUndoJournalTests()
    {
        FileOps.Quiet = FileOps.NoBin = true;   // rien ne part dans la vraie Corbeille
    }

    public void Dispose()
    {
        (FileOps.NoBin, FileOps.Quiet, FileOps.BinMissing, FileOps.ItemDone) = (noBin, quiet, false, null);
        UndoJournal.Bin = bin;
        FileSnapshot.MaxEntries = max;
        SnapshotSet.Hold = null;
        dir.Dispose();
    }

    string P(string name) => dir.Combine(name);

    UndoContext On(HashSet<string>? watch = null) => new(() => IntPtr.Zero, () => watch ?? new HashSet<string>(), name =>
    {
        asked.Add(name);
        return answer;
    });

    async Task CopyFolder()
    {
        Directory.CreateDirectory(P("src\\dedans"));
        File.WriteAllText(P("src\\dedans\\a.txt"), "un");
        Directory.CreateDirectory(P("dest"));
        var r = await FileOps.Transfer(IntPtr.Zero, new[] { (P("src"), P("dest\\src")) }, false, new HashSet<string>());
        Assert.Null(r.Error);
        journal.Record(r);
    }

    [Fact]
    public async Task Copie_de_dossier_intacte_annulee_puis_retablie()
    {
        await CopyFolder();
        var ran = await journal.UndoAsync(On());
        Assert.Null(ran!.Value.Result!.Error);
        Assert.Equal(1, journal.RedoCount);
        Assert.False(Directory.Exists(P("dest\\src")));
        Assert.Null((await journal.RedoAsync(On()))!.Value.Result!.Error);
        Assert.True(File.Exists(P("dest\\src\\dedans\\a.txt")));
        Assert.Null((await journal.UndoAsync(On()))!.Value.Result!.Error);
        Assert.False(Directory.Exists(P("dest\\src")));
        Assert.Empty(asked);
    }

    [Fact]
    public async Task Copie_dont_un_fichier_profond_a_change_est_refusee()
    {
        await CopyFolder();
        await PhotoTaken();
        File.WriteAllText(P("dest\\src\\dedans\\a.txt"), "xx");   // même taille
        var ran = await journal.UndoAsync(On());
        Assert.Contains(L.T("undo.why.modified", "src"), ran!.Value.Result!.Error);
        Assert.Equal("xx", File.ReadAllText(P("dest\\src\\dedans\\a.txt")));
    }

    // Laisse finir la photo prise en arrière-plan : la modification du test vient bien après.
    static Task PhotoTaken() => Task.Delay(300);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Au_dela_de_la_borne_on_demande(bool accept)
    {
        FileSnapshot.MaxEntries = 1;
        answer = accept;
        await CopyFolder();
        var ran = await journal.UndoAsync(On());
        Assert.Single(asked);
        Assert.Null(ran!.Value.Result!.Error);
        Assert.Equal(!accept, Directory.Exists(P("dest\\src")));
        Assert.Equal(accept ? 0 : 1, journal.UndoCount);   // refusée, l'annulation reste possible
    }

    // Le oui porte sur ce qui était là au moment de la question : remplacé pendant qu'elle était affichée, rien n'est supprimé.
    [Fact]
    public async Task Remplace_pendant_la_question_l_annulation_est_refusee()
    {
        FileSnapshot.MaxEntries = 1;
        await CopyFolder();
        await PhotoTaken();
        var ran = await journal.UndoAsync(new UndoContext(() => IntPtr.Zero, () => new HashSet<string>(), _ =>
        {
            Directory.Move(P("dest\\src"), P("ailleurs"));
            Directory.CreateDirectory(P("dest\\src"));
            return true;
        }));
        Assert.Contains(L.T("undo.why.other", "src"), ran!.Value.Result!.Error);
        Assert.True(Directory.Exists(P("dest\\src")));
    }

    [Fact]
    public async Task Modifie_pendant_la_question_l_annulation_est_refusee()
    {
        FileSnapshot.MaxEntries = 1;
        await CopyFolder();
        await PhotoTaken();
        FileSnapshot.MaxEntries = max;   // la photo d'origine reste incomplète, celle de la question ne l'est pas
        var ran = await journal.UndoAsync(new UndoContext(() => IntPtr.Zero, () => new HashSet<string>(), _ =>
        {
            File.WriteAllText(P("dest\\src\\dedans\\b.txt"), "deux");
            return true;
        }));
        Assert.Contains(L.T("undo.why.modified", "src"), ran!.Value.Result!.Error);
        Assert.True(File.Exists(P("dest\\src\\dedans\\b.txt")));
    }

    [Fact]
    public async Task Enregistrer_ne_lit_pas_le_dossier_sur_le_fil_appelant()
    {
        await CopyFolder();
        for (int i = 0; i < 3000; i++)
            File.WriteAllText(P("dest\\src\\f" + i), "");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var set = new SnapshotSet(new[] { P("dest\\src") }, true);
        var started = clock.Elapsed;
        clock.Restart();
        var check = await set.CheckAsync();   // attend la photo : jamais d'annulation sans vérification
        Assert.Equal(SnapMatch.Same, check.Match);
        Assert.True(started < clock.Elapsed, $"{started} {clock.Elapsed}");
    }

    [Fact]
    public async Task Renommage_dont_la_cible_a_ete_remplacee_est_refuse()
    {
        File.WriteAllText(P("a.txt"), "original");
        journal.Record(await FileOps.Rename(IntPtr.Zero, P("a.txt"), "b.txt", new HashSet<string>()));
        await PhotoTaken();
        var when = File.GetLastWriteTimeUtc(P("b.txt"));
        File.Move(P("b.txt"), P("ailleurs.txt"));
        File.WriteAllText(P("b.txt"), "étrange!");
        File.SetLastWriteTimeUtc(P("b.txt"), when);
        var ran = await journal.UndoAsync(On());
        Assert.Contains(L.T("undo.why.other", "b.txt"), ran!.Value.Result!.Error);
        Assert.True(File.Exists(P("b.txt")));
        Assert.False(File.Exists(P("a.txt")));
    }

    [Fact]
    public async Task Renommage_dont_le_contenu_a_change_reste_annulable()
    {
        File.WriteAllText(P("a.txt"), "original");
        journal.Record(await FileOps.Rename(IntPtr.Zero, P("a.txt"), "b.txt", new HashSet<string>()));
        await PhotoTaken();
        File.AppendAllText(P("b.txt"), " suite");
        Assert.Null((await journal.UndoAsync(On()))!.Value.Result!.Error);
        Assert.Equal("original suite", File.ReadAllText(P("a.txt")));
        Assert.Null((await journal.RedoAsync(On()))!.Value.Result!.Error);
        Assert.True(File.Exists(P("b.txt")));
    }

    [Fact]
    public async Task Deux_annulations_rapides_passent_l_une_apres_l_autre()
    {
        File.WriteAllText(P("a.txt"), "x");
        journal.Record(await FileOps.Rename(IntPtr.Zero, P("a.txt"), "b.txt", new HashSet<string>()));
        journal.Record(await FileOps.Rename(IntPtr.Zero, P("b.txt"), "c.txt", new HashSet<string>()));
        var both = await Task.WhenAll(journal.UndoAsync(On()), journal.UndoAsync(On()));
        Assert.All(both, r => Assert.Null(r!.Value.Result!.Error));
        Assert.True(File.Exists(P("a.txt")));
    }

    async Task Rename(string from, string to) =>
        journal.Record(await FileOps.Rename(IntPtr.Zero, P(from), to, new HashSet<string>()));

    // La photo du premier renommage n'est prise qu'après le second : son fichier a déjà changé de nom.
    [Fact]
    public async Task Photo_en_retard_les_deux_annulations_puis_retablissements_passent()
    {
        var late = new TaskCompletionSource();
        SnapshotSet.Hold = late.Task;
        File.WriteAllText(P("a.txt"), "x");
        await Rename("a.txt", "b.txt");
        await Rename("b.txt", "c.txt");
        late.SetResult();
        await PhotoTaken();
        foreach (var r in await Task.WhenAll(journal.UndoAsync(On()), journal.UndoAsync(On())))
            Assert.Null(r!.Value.Result!.Error);
        Assert.True(File.Exists(P("a.txt")));
        foreach (var r in await Task.WhenAll(journal.RedoAsync(On()), journal.RedoAsync(On())))
            Assert.Null(r!.Value.Result!.Error);
        Assert.True(File.Exists(P("c.txt")));
        Assert.Empty(asked);
    }

    // Un autre programme remplace le fichier avant la photo : l'annulation ne doit pas toucher à l'intrus.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Photo_en_retard_un_fichier_etranger_n_est_jamais_touche(bool copy)
    {
        var late = new TaskCompletionSource();
        SnapshotSet.Hold = late.Task;
        File.WriteAllText(P("a.txt"), "original");
        if (copy)
            journal.Record(await FileOps.Transfer(IntPtr.Zero, new[] { (P("a.txt"), P("b.txt")) }, false, new HashSet<string>()));
        else
            await Rename("a.txt", "b.txt");
        File.Move(P("b.txt"), P("ailleurs.txt"));
        File.WriteAllText(P("b.txt"), "étranger");
        late.SetResult();
        await PhotoTaken();
        var ran = await journal.UndoAsync(On());
        Assert.Contains(L.T("undo.why.other", "b.txt"), ran!.Value.Result!.Error);
        Assert.Equal("étranger", File.ReadAllText(P("b.txt")));
    }

    // Un dossier copié puis remplacé avant la photo de son contenu.
    [Fact]
    public async Task Photo_en_retard_un_dossier_etranger_n_est_jamais_touche()
    {
        var late = new TaskCompletionSource();
        SnapshotSet.Hold = late.Task;
        await CopyFolder();
        Directory.Move(P("dest\\src"), P("dest\\ailleurs"));
        Directory.CreateDirectory(P("dest\\src"));
        File.WriteAllText(P("dest\\src\\a.txt"), "étranger");
        late.SetResult();
        await PhotoTaken();
        var ran = await journal.UndoAsync(On());
        Assert.Contains(L.T("undo.why.other", "src"), ran!.Value.Result!.Error);
        Assert.True(File.Exists(P("dest\\src\\a.txt")));
    }

    [Fact]
    public async Task Nouveau_dossier_remplace_par_un_fichier_n_est_pas_touche()
    {
        journal.Record(await FileOps.NewFolder(IntPtr.Zero, P(""), "neuf", new HashSet<string>()));
        Assert.Null((await journal.UndoAsync(On()))!.Value.Result!.Error);
        Assert.Null((await journal.RedoAsync(On()))!.Value.Result!.Error);
        Directory.Move(P("neuf"), P("ailleurs"));
        File.WriteAllText(P("neuf"), "étranger");
        Assert.Contains(L.T("undo.why.other", "neuf"), (await journal.UndoAsync(On()))!.Value.Result!.Error);
        Assert.True(File.Exists(P("neuf")));
    }

    // Une opération enregistrée pendant qu'une annulation s'exécute : rien d'ancien ne revient à rétablir par-dessus.
    [Fact]
    public async Task Operation_enregistree_pendant_une_annulation_vide_le_retablissement()
    {
        File.WriteAllText(P("a.txt"), "x");
        await Rename("a.txt", "b.txt");
        var during = new UndoContext(() => { journal.RecordPermanentDelete(); return IntPtr.Zero;
            }, () => new HashSet<string>(), _ => false);
        Assert.Null((await journal.UndoAsync(during))!.Value.Result!.Error);
        Assert.Equal((1, 0), (journal.UndoCount, journal.RedoCount));
    }

    // Refusée par l'utilisateur, l'entrée reprend sa place, sous ce qui a été fait pendant la question.
    [Fact]
    public async Task Annulation_refusee_garde_l_ordre_du_journal()
    {
        FileSnapshot.MaxEntries = 1;
        await CopyFolder();
        var asking = new UndoContext(() => IntPtr.Zero, () => new HashSet<string>(), _ =>
        {
            journal.RecordPermanentDelete();
            return false;
        });
        await journal.UndoAsync(asking);
        Assert.Equal(2, journal.UndoCount);
        Assert.True(journal.NextUndo!.Irreversible);
    }

    // ---- identité lue dès qu'un élément est posé, le lot encore en cours ----

    // Pendant que l'opération pose le deuxième élément, un autre programme touche au premier.
    void OnSecond(string first, Action act)
    {
        bool seen = false;
        FileOps.ItemDone = path =>
        {
            if (path.Equals(first, StringComparison.OrdinalIgnoreCase))
                seen = true;
            else if (seen)
            {
                seen = false;
                act();
            }
        };
    }

    async Task<string> CopyTwo(Action between)
    {
        File.WriteAllText(P("a.txt"), "original");
        File.WriteAllText(P("b.txt"), "b");
        Directory.CreateDirectory(P("dest"));
        OnSecond(P("dest\\a.txt"), between);
        journal.Record(await FileOps.Copy(IntPtr.Zero, new[] { P("a.txt"), P("b.txt") }, P("dest"), false, new HashSet<string>()));
        FileOps.ItemDone = null;
        return (await journal.UndoAsync(On()))!.Value.Result!.Error ?? "";
    }

    [Fact]
    public async Task Copie_remplacee_pendant_le_lot_n_est_pas_prise_pour_la_notre()
    {
        var error = await CopyTwo(() =>
        {
            File.Move(P("dest\\a.txt"), P("ailleurs.txt"));
            File.WriteAllText(P("dest\\a.txt"), "étranger");
        });
        Assert.Contains(L.T("undo.why.other", "a.txt"), error);
        Assert.Equal("étranger", File.ReadAllText(P("dest\\a.txt")));
    }

    [Fact]
    public async Task Copie_modifiee_pendant_le_lot_est_refusee()
    {
        var error = await CopyTwo(() => File.AppendAllText(P("dest\\a.txt"), " et plus"));
        Assert.Contains(L.T("undo.why.modified", "a.txt"), error);
        Assert.Equal("original et plus", File.ReadAllText(P("dest\\a.txt")));
    }

    [Fact]
    public async Task Deplacement_remplace_pendant_le_lot_n_est_pas_pris_pour_le_notre()
    {
        File.WriteAllText(P("a.txt"), "original");
        File.WriteAllText(P("b.txt"), "b");
        Directory.CreateDirectory(P("dest"));
        OnSecond(P("dest\\a.txt"), () =>
        {
            File.Move(P("dest\\a.txt"), P("ailleurs.txt"));
            File.WriteAllText(P("dest\\a.txt"), "étranger");
        });
        journal.Record(await FileOps.Copy(IntPtr.Zero, new[] { P("a.txt"), P("b.txt") }, P("dest"), true, new HashSet<string>()));
        FileOps.ItemDone = null;
        Assert.Contains(L.T("undo.why.other", "a.txt"), (await journal.UndoAsync(On()))!.Value.Result!.Error);
        Assert.True(File.Exists(P("dest\\a.txt")));
    }

    // ---- contenu d'un dossier copié ----

    // La photo de fond est retenue : seul ce que l'opération a signalé elle-même permet de voir l'ajout.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dossier_copie_change_avant_la_photo_de_fond_est_refuse(bool add)
    {
        var late = new TaskCompletionSource();
        SnapshotSet.Hold = late.Task;
        await CopyFolder();
        File.WriteAllText(P(add ? "dest\\src\\dedans\\ajout.txt" : "dest\\src\\dedans\\a.txt"), "à garder");
        late.SetResult();
        var ran = await journal.UndoAsync(On());
        Assert.Contains(L.T("undo.why.modified", "src"), ran!.Value.Result!.Error);
        Assert.True(File.Exists(P("dest\\src\\dedans\\a.txt")));
        Assert.Empty(asked);
    }

    [Fact]
    public async Task Dossier_copie_avec_caches_vides_et_sous_dossiers_reste_annulable()
    {
        Directory.CreateDirectory(P("src\\vide"));
        Directory.CreateDirectory(P("src\\x\\y\\z"));
        for (int i = 0; i < 40; i++)
            File.WriteAllText(P("src\\x\\y\\é" + i + ".txt"), new string('a', i));
        File.WriteAllText(P("src\\desktop.ini"), "[.ShellClassInfo]");
        File.SetAttributes(P("src\\desktop.ini"), FileAttributes.Hidden | FileAttributes.System);
        File.SetAttributes(P("src\\x\\y\\é3.txt"), FileAttributes.ReadOnly);
        await CopyFolder();
        var ran = await journal.UndoAsync(On());
        File.SetAttributes(P("src\\x\\y\\é3.txt"), FileAttributes.Normal);
        Assert.Null(ran!.Value.Result!.Error);
        Assert.Empty(asked);
        Assert.False(Directory.Exists(P("dest\\src")));
    }

    [Fact]
    public void Un_dossier_deplace_ne_retient_que_son_identite()
    {
        Assert.False(new FolderContent(P("d"), false).Copied);
        Assert.Equal(0x4000u, FileOps.DeleteFlags(false) & 0x4414u);   // avertissement garanti, ni silence ni confirmation d'office
    }

    // ---- renommage simple ----

    [Fact]
    public async Task Renommage_simple_refuse_quand_le_nom_est_repris()
    {
        File.WriteAllText(P("a.txt"), "x");
        await Rename("a.txt", "b.txt");
        File.WriteAllText(P("a.txt"), "étranger");
        Assert.Contains(L.T("undo.why.occupied", "a.txt"), (await journal.UndoAsync(On()))!.Value.Result!.Error);
        Assert.Equal(("étranger", "x"), (File.ReadAllText(P("a.txt")), File.ReadAllText(P("b.txt"))));
        File.Delete(P("a.txt"));
        await Rename("b.txt", "c.txt");
        Assert.Null((await journal.UndoAsync(On()))!.Value.Result!.Error);
        File.WriteAllText(P("c.txt"), "étranger");
        Assert.Contains(L.T("undo.why.occupied", "c.txt"), (await journal.RedoAsync(On()))!.Value.Result!.Error);
        Assert.Equal(("étranger", "x"), (File.ReadAllText(P("c.txt")), File.ReadAllText(P("b.txt"))));
    }

    [Fact]
    public async Task Changement_de_casse_annule_et_retabli()
    {
        File.WriteAllText(P("a.txt"), "x");
        await Rename("a.txt", "A.TXT");
        string Name() => Path.GetFileName(Assert.Single(Directory.GetFiles(P(""))));
        Assert.Null((await journal.UndoAsync(On()))!.Value.Result!.Error);
        Assert.Equal("a.txt", Name());
        Assert.Null((await journal.RedoAsync(On()))!.Value.Result!.Error);
        Assert.Equal("A.TXT", Name());
    }

    // ---- sans Corbeille ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sans_corbeille_annuler_ne_supprime_rien(bool folder)
    {
        if (folder)
            journal.Record(await FileOps.NewFolder(IntPtr.Zero, P(""), "neuf", new HashSet<string>()));
        else
            await CopyFolder();
        FileOps.BinMissing = true;
        var ran = await journal.UndoAsync(On());
        Assert.Contains(L.T("undo.why.nobin", folder ? "neuf" : "src"), ran!.Value.Result!.Error);
        Assert.True(Directory.Exists(P(folder ? "neuf" : "dest\\src")));
        Assert.Equal(0, journal.RedoCount);
    }

    // ---- restauration depuis une Corbeille simulée ----

    // Un fichier « supprimé » par l'utilisateur ; `undelete` tient lieu du verbe du shell.
    void Deleted(Action<string, string> undelete, bool ids = true)
    {
        string orig = P("a.txt"), kept = P("corbeille.bin");
        File.WriteAllText(orig, "original");
        var r = new OpResult();
        r.Log.Add(new Done(DoneKind.Delete, orig, kept));
        r.Photos[orig] = ids ? FileSnapshot.Take(orig, false) : FileSnapshot.Take(orig, false) with
        {
            Id = null
        };
        File.Move(orig, kept);
        UndoJournal.Bin = (_, _) => new() { new(kept, () => undelete(kept, orig), () => undelete(kept, orig)) };
        journal.Record(r);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Suppression_annulee_quand_la_place_est_libre(bool ids)
    {
        Deleted((from, to) => File.Move(from, to), ids);
        Assert.Null((await journal.UndoAsync(On()))!.Value.Result!.Error);
        Assert.Equal("original", File.ReadAllText(P("a.txt")));
        Assert.Equal(1, journal.RedoCount);
    }

    [Fact]
    public async Task Suppression_dont_la_place_est_prise_est_refusee_sans_toucher_l_etranger()
    {
        int tries = 0;
        Deleted((_, _) => tries++);
        File.WriteAllText(P("a.txt"), "étranger");
        Assert.Contains(L.T("undo.why.occupied", "a.txt"), (await journal.UndoAsync(On()))!.Value.Result!.Error);
        await journal.RedoAsync(On());
        Assert.Equal("étranger", File.ReadAllText(P("a.txt")));
        Assert.Equal((0, 0), (tries, journal.RedoCount));
    }

    // La place est prise pendant la restauration et l'utilisateur garde le fichier étranger : ce n'est pas un succès.
    [Fact]
    public async Task Un_etranger_arrive_pendant_la_restauration_n_est_pas_un_succes()
    {
        Deleted((_, to) => File.WriteAllText(to, "étranger"));
        var ran = await journal.UndoAsync(On());
        Assert.Equal(L.T("undo.restorefail", "a.txt"), ran!.Value.Result!.Error);
        Assert.Empty(ran.Value.Result!.Log);
        await journal.RedoAsync(On());
        Assert.Equal("étranger", File.ReadAllText(P("a.txt")));
        Assert.True(File.Exists(P("corbeille.bin")));
    }

    // Un homonyme supprimé du même dossier n'est pas l'élément de cette entrée.
    [Fact]
    public async Task Un_homonyme_de_la_corbeille_n_est_pas_restaure()
    {
        Deleted((from, to) => File.Move(from, to));
        File.Delete(P("corbeille.bin"));
        File.WriteAllText(P("autre.bin"), "homonyme");
        UndoJournal.Bin = (orig, _) => new() { new(P("autre.bin"), () => File.Move(P("autre.bin"), orig), () => { }) };
        Assert.Equal(L.T("undo.notinbin", "a.txt"), (await journal.UndoAsync(On()))!.Value.Result!.Error);
        Assert.True(File.Exists(P("autre.bin")));
    }

    // Le journal est commun aux fenêtres : chaque annulation travaille pour celle qui la demande.
    [Fact]
    public async Task Chaque_annulation_utilise_la_fenetre_qui_la_demande()
    {
        File.WriteAllText(P("a.txt"), "x");
        journal.Record(await FileOps.Rename(IntPtr.Zero, P("a.txt"), "b.txt", new HashSet<string>()));
        int first = 0, second = 0;
        UndoContext From(Action used) => new(() => { used(); return IntPtr.Zero; }, () => new HashSet<string>(), _ => false);
        await journal.UndoAsync(From(() => first++));
        Assert.Equal((1, 0), (first, second));
        await journal.RedoAsync(From(() => second++));
        Assert.Equal((1, 1), (first, second));
    }
}
