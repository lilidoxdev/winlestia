// Banc d'intégration, lots 3 et 4 : recherche par jetons et arborescence.
#if WINLESTIA_SELFTEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace WinlestiaFiles;

public partial class MainWindow
{
    async Task Integ3()
    {
        string dir =
            await OpenFixture("lot3", "rapport.pdf", "photo.jpg", "été rapport.txt", "sous\\", "sous\\rapport final.pdf",
                "sous\\image.png");
        File.WriteAllBytes(Path.Combine(dir, "lourd.bin"), new byte[3_000_000]);
        Active.Reload();
        await WaitLoaded();
        string Shown() => string.Join(",", Active.Items.Select(i => i.Name).OrderBy(n => n, StringComparer.Ordinal));
        async Task<bool> Search(string text, string expected)
        {
            filterBox.Text = text;
            return await Until(() => Active.Filter == text.Trim() && !Active.Searching && Shown() == expected);
        }
        Check("(3) mots séparés, accents ignorés", await Search("rapport ete", "été rapport.txt"), Shown());
        Check("(3) type:", await Search("type:image", "photo.jpg"), Shown());
        Check("(3) taille:", await Search("taille:>2mo", "lourd.bin"), Shown());
        Check("(3) jeton en cours : tout reste visible", await Search("type:",
            string.Join(",", new[] { "lourd.bin", "photo.jpg", "rapport.pdf", "sous", "été rapport.txt" })), Shown());
        ToggleChip("ext:pdf");
        Check("(3) suggestion ajoutée", await Until(() => Shown() == "rapport.pdf"), filterBox.Text);
        ToggleChip("date:today");
        ToggleChip("date:week");
        Check("(3) une seule date à la fois", !filterBox.Text.Contains("date:today")
            && filterBox.Text.Contains("date:week"), filterBox.Text);
        ToggleChip("date:week");
        ToggleChip("ext:pdf");
        Check("(3) suggestions retirées", !filterBox.Text.Contains("pdf") && !filterBox.Text.Contains("date"), filterBox.Text);

        Active.SetDeepOption(true);
        Check("(3) hors index : parcours", await Search("ext:pdf", "rapport final.pdf,rapport.pdf"), Shown());
        Check("(3) signalé dans l'état", Active.SearchNote.Length > 0
            && ActivePane.Status.Text.Contains(Active.SearchNote), ActivePane.Status.Text);
        Check("(3) contenu: hors index, aucun faux résultat", await Search("contenu:mot", "") && Active.SearchNote.Length > 0, Shown());
        var real = FolderTab.Searcher;
        try
        {
            string hit = Path.Combine(dir, "sous", "rapport final.pdf");
            FolderTab.Searcher = () => new IndexedSearch { Indexed = _ => true, Query = (_, _) =>
                new[] { new IndexRow(hit, false, 5, DateTime.Now, 0) } };
            Check("(3) index utilisé quand il couvre", await Search("rapport", "rapport final.pdf")
                && Active.SearchNote.Length == 0, Shown() + " " + Active.SearchNote);
            FolderTab.Searcher = () => new IndexedSearch { Indexed = _ => true, Query = (_, _) => throw new InvalidOperationException() };
            Check("(3) index en panne : parcours", await Search("rapport ext:pdf", "rapport final.pdf,rapport.pdf"), Shown());
            using var gate = new System.Threading.ManualResetEventSlim();
            FolderTab.Searcher = () => new IndexedSearch { Indexed = _ => true, Query = (_, _) => { gate.Wait(5000);
                return Array.Empty<IndexRow>(); } };
            filterBox.Text = "zzz";
            await Until(() => Active.Searching);
            Check("(3) annulation", Active.CancelDeep() && !Active.Searching);
            ClearFilter(false);
            gate.Set();
            await Task.Delay(300);
            Check("(3) effacer rend le dossier", Active.Items.Count == 5, Shown());
        }
        finally { FolderTab.Searcher = real; }
        Active.SetDeepOption(false);
    }

    async Task Integ4()
    {
        string dir = await OpenFixture("lot4", "garder.txt", "dedans\\", "dedans\\plus bas\\", "voisin\\");
        string inside = Path.Combine(dir, "dedans"), deep = Path.Combine(inside, "plus bas");
        sidebar.SetTree(true);
        var tree = sidebar.Tree!;
        Check("(4) l'arbre suit le dossier actif", await Until(() =>
            string.Equals(tree.Selected, dir, StringComparison.OrdinalIgnoreCase), 8000), tree.Selected ?? "rien");
        var scroll = Tree<ScrollViewer>(sidebar.Root).First();
        await Until(() => scroll.VerticalOffset > 0, 1000);   // déplier la section la met en vue
        double offset = scroll.VerticalOffset;
        Active.Go(deep);
        Check("(4) déplie jusqu'au dossier profond", await Until(() =>
            string.Equals(tree.Selected, deep, StringComparison.OrdinalIgnoreCase), 8000), tree.Selected ?? "rien");
        Check("(4) la colonne ne défile pas toute seule", scroll.VerticalOffset == offset,
            offset + " > " + scroll.VerticalOffset.ToString());
        Active.Go(dir);
        await WaitLoaded();
        await Until(() => string.Equals(tree.Selected, dir, StringComparison.OrdinalIgnoreCase), 8000);

        // Suppr dans l'arbre : ni la sélection de la liste, ni le dossier.
        list.SelectedItem = Active.Items.First(i => i.Name == "garder.txt");
        var item = Tree<TreeViewItem>(tree).First(t => t.DataContext is FolderNode n
            && string.Equals(n.Path, dir, StringComparison.OrdinalIgnoreCase));
        item.Focus();
        if (sidebar.InTree)
        {
            Check("(4) Suppr dans l'arbre est sans effet", HandleKey(System.Windows.Input.Key.Delete,
                System.Windows.Input.ModifierKeys.None));
            await Task.Delay(400);
            Check("(4) fichier sélectionné intact", File.Exists(Path.Combine(dir, "garder.txt")));
        }
        else
            T("SAUT (4) focus clavier indisponible");
        var shown = new List<string>();
        MenuProbe = s => shown.AddRange(s.Sel.Select(i => i.FullPath));
        try
        {
            RunFolderMenu(inside, 6);
            await Until(() => shown.Count > 0);
        }
        finally { MenuProbe = null; }
        Check("(4) menu complet : le dossier de l'arbre seul", shown.Count == 1
            && string.Equals(shown[0], inside, StringComparison.OrdinalIgnoreCase), string.Join("|", shown));
        Check("(4) l'arbre est une cible de dépôt", sidebar.PathAt(item) is { } p
            && string.Equals(p, dir, StringComparison.OrdinalIgnoreCase));
        int n = tabs.Count;
        RunFolderMenu(inside, 2);
        Check("(4) nouvel onglet", tabs.Count == n + 1);
        CloseTab(activeView);
        SetShowHidden(FolderTab.ShowHidden);
        Check("(4) relecture puis suivi", await Until(() => string.Equals(tree.Selected, dir, StringComparison.OrdinalIgnoreCase), 8000),
            tree.Selected ?? "rien");
        sidebar.SetTree(false);
        Check("(4) repli mémorisé", !FilesSettings.Data.Tree && !sidebar.TreeOpen);
    }

    async Task Integ5()
    {
        string dir = await OpenFixture("lot5", "a.txt", "b.txt", "c.txt", "d\\", "d\\x.txt");
        string At(string n) => Path.Combine(dir, n);
        foreach (string n in new[] { "a", "b", "c" })
            File.WriteAllText(At(n + ".txt"), n);
        string Seen() => string.Join(",", Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories).Select(p =>
            p[(dir.Length + 1)..]).OrderBy(n => n, StringComparer.Ordinal));
        string before = Seen();
        RenameItem Swap(string a, string b) => new(At(a), At(b), Path.GetFileName(a), Path.GetFileName(b), RenameStatus.Ok);
        // a, b et c échangent leurs noms ; le dossier et ce qu'il contient changent tous les deux
        var plan = BatchRenameEngine.Plan(new[] { Swap("a.txt", "b.txt"), Swap("b.txt", "c.txt"), Swap("c.txt", "a.txt"), Swap("d", "e"),
            Swap("d\\x.txt", "d\\y.txt") }, File.Exists);
        int count = journal.UndoCount;
        var r = await RenameManyAsync(plan, Target());
        string Text(string n) => File.Exists(At(n)) ? File.ReadAllText(At(n)) : "absent";
        Check("(5) permutation sans perte", Text("b.txt") == "a" && Text("c.txt") == "b" && Text("a.txt") == "c", r.Error ?? Seen());
        Check("(5) dossier et contenu", File.Exists(At("e\\y.txt")), Seen());
        Check("(5) une seule entrée d'annulation", journal.UndoCount == count + 1);
        Check("(5) aucun nom de passage dans la liste", await Until(() => Active.Items.Count == 4
            && Active.Items.All(i => !i.Name.StartsWith("~wl"))), string.Join(",", Active.Items.Select(i => i.Name)));
        await UndoAsync();
        Check("(5) un seul Ctrl+Z remet tout", Seen() == before && Text("a.txt") == "a" && Text("b.txt") == "b"
            && Text("c.txt") == "c", Seen());
        await RedoAsync();
        Check("(5) Ctrl+Y rejoue", Text("b.txt") == "a" && File.Exists(At("e\\y.txt")), Seen());
        await UndoAsync();

        // un fichier verrouillé au milieu : rien ne doit rester à moitié renommé
        FileOps.Quiet = true;
        try
        {
            using (File.Open(At("c.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
                r = await RenameManyAsync(plan, Target());
            Check("(5) échec signalé", r.Error != null);
            Check("(5) échec : tout est revenu en place", Seen() == before && Text("a.txt") == "a" && Text("b.txt") == "b"
                && Text("c.txt") == "c", Seen());
            Check("(5) échec : rien à annuler", journal.UndoCount == count);

            // annulation refusée d'avance si une cible est prise
            await RenameManyAsync(BatchRenameEngine.Plan(new[] { Swap("a.txt", "m.txt"), Swap("b.txt", "n.txt") }), Target());
            File.WriteAllText(At("b.txt"), "étranger");
            await UndoAsync();
            Check("(5) annulation refusée sans rien toucher", Text("m.txt") == "a" && Text("n.txt") == "b"
                && Text("b.txt") == "étranger", Seen());
        }
        finally { FileOps.Quiet = false; }

        Active.Reload();
        await WaitLoaded();
        Mark(ActivePane, "m.txt", "n.txt");
        BatchRenameWindow? window = null;
        _ = Dispatcher.BeginInvoke(async () =>
        {
            await Until(() => (window = System.Windows.Application.Current.Windows.OfType<BatchRenameWindow>().FirstOrDefault()) != null);
            await Task.Delay(400);
            window?.Close();
        });
        HandleKey(System.Windows.Input.Key.F2, System.Windows.Input.ModifierKeys.None);
        Check("(5) F2 sur plusieurs ouvre la fenêtre", window != null);
        Check("(5) fermer ne renomme rien", File.Exists(At("m.txt")) && File.Exists(At("n.txt")));
    }
}
#endif
