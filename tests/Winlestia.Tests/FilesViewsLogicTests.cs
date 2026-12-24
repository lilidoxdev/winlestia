// Winlestia Fichiers : regroupement, colonnes, syntaxe de recherche, recherche indexée et son repli.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using WinlestiaFiles;
using Xunit;
namespace Winlestia.Tests;

public class FilesViewsLogicTests
{
    static readonly DateTime Now = new(2026, 12, 23, 18, 0, 0);          // mercredi
    static FileItem Item(string name, DateTime? modified = null, long size = 1, bool dir = false) =>
        new(name, @"C:\x\" + name, dir, size, modified ?? Now, dir ? "Dossier" : "Fichier");
    static SearchQuery Q(string s) => SearchQuery.Parse(s, Now);

    [Theory]
    [InlineData("2026-12-24T00:00:00", "date:future")]
    [InlineData("2026-12-23T00:00:00", "date:today")]
    [InlineData("2026-12-22T23:59:59", "date:yesterday")]
    [InlineData("2026-12-21T00:00:00", "date:week")]
    [InlineData("2026-12-20T23:59:59", "date:lastweek")]
    [InlineData("2026-12-14T00:00:00", "date:lastweek")]
    [InlineData("2026-12-13T23:59:59", "date:month")]
    [InlineData("2026-12-01T00:00:00", "date:month")]
    [InlineData("2026-11-30T23:59:59", "date:lastmonth")]
    [InlineData("2026-10-31T23:59:59", "date:year")]
    [InlineData("2025-12-31T23:59:59", "date:older")]
    public void Dates_aux_limites(string date, string key) =>
        Assert.Equal(key, Grouping.ByDate(DateTime.Parse(date), Now, DayOfWeek.Monday).Key);

    [Theory]
    [InlineData(0, "size:empty")]
    [InlineData(16384, "size:tiny")]
    [InlineData(16385, "size:small")]
    [InlineData(1048577, "size:medium")]
    public void Tailles_aux_limites(long size, string key) => Assert.Equal(key, Grouping.BySize(false, size).Key);

    [Fact]
    public void Regroupement_stable_dans_les_deux_sens()
    {
        var input = new[] { Item("b2"), Item("a2"), Item("b1"), Item("Éa"), Item("a1"), Item("9") };
        string Run(bool asc) => string.Join(",", Grouping.Arrange(input, new(GroupBy.Name, asc), Now, DayOfWeek.Monday).Select(i =>
            i.Name));
        Assert.Equal("9,a2,a1,b2,b1,Éa", Run(true));
        Assert.Equal("Éa,b2,b1,a2,a1,9", Run(false));
    }

    [Fact]
    public void Colonnes_ordre_largeur_et_memoire_par_dossier()
    {
        string file = Path.Combine(Path.GetTempPath(), "claude-groupes-" + Guid.NewGuid().ToString("N"), "columns.json");
        try
        {
            var set = ColumnSet.Default.Toggle(ColumnId.Artist).Move(ColumnId.Artist, 0).Resize(ColumnId.Artist, 5).Toggle(ColumnId.Name);
            Assert.Equal(new[] { ColumnId.Name, ColumnId.Artist, ColumnId.Modified }, set.Columns.Take(3).Select(c => c.Id));
            Assert.Equal(ColumnDef.MinWidth, set.Columns[1].Width);
            var store = new ColumnStore(file);
            store.Set(@"C:\Musique\", set);
            store.SetDefault(ColumnSet.Default.Toggle(ColumnId.Cloud));
            var again = new ColumnStore(file);
            Assert.Equal(set.Columns, again.Get(@"c:\musique").Columns);
            Assert.True(again.Get(@"C:\Autre").Has(ColumnId.Cloud));
            again.Reset(@"C:\Musique");
            Assert.False(again.Get(@"C:\Musique").Has(ColumnId.Artist));
            File.WriteAllText(file, "{pas du json");
            Assert.Equal(ColumnSet.Default.Columns, new ColumnStore(file).Get(@"C:\x").Columns);
        }
        finally { Directory.Delete(Path.GetDirectoryName(file)!, true); }
    }

    [Fact]
    public void Etat_OneDrive_et_aucune_lecture_d_un_fichier_en_ligne()
    {
        Assert.Equal(CloudState.OnlineOnly, CloudStatus.From((FileAttributes)0x400000, true));
        Assert.Equal(CloudState.AlwaysKept, CloudStatus.From((FileAttributes)0x80000, true));
        Assert.Equal(CloudState.Available, CloudStatus.From(FileAttributes.Archive, true));
        Assert.Equal(CloudState.None, CloudStatus.From(FileAttributes.Archive, false));
        Assert.True(CloudStatus.WouldRecall(FileAttributes.Offline));
    }

    [Fact]
    public void Chargeur_annulable_sans_thread_au_repos()
    {
        var gate = new ManualResetEventSlim();
        var read = new List<string>();
        var loader = new ColumnLoader((p, _) => { gate.Wait(5000); lock (read) read.Add(p); return p; });
        using var cancelled = new CancellationTokenSource();
        var done = new List<string>();
        var last = new ManualResetEventSlim();
        loader.Request("first", ColumnId.Album, Now, default, v => { lock (done) done.Add(v); last.Set(); });
        loader.Request("gone", ColumnId.Album, Now, cancelled.Token, v => { lock (done) done.Add(v); });
        cancelled.Cancel();
        gate.Set();
        Assert.True(last.Wait(5000));
        Assert.True(SpinWait.SpinUntil(() => loader.Idle, 5000));
        Assert.DoesNotContain("gone", read);
        Assert.Equal(new[] { "first" }, done);
    }

    [Fact]
    public void Syntaxe_francaise_anglaise_et_tolerance()
    {
        var q = Q("type:image -ext:png taille:>10mo date:2026-12 \"vacances d'été\" -brouillon");
        Assert.Equal(4, q.Chips.Count);
        Assert.True(q.Matches("Vacances d'ete.jpg", false, 11 << 20, Now));
        Assert.False(q.Matches("vacances d'été.png", false, 11 << 20, Now));
        Assert.False(q.Matches("vacances d'été.jpg", false, 10 << 20, Now));
        Assert.False(q.Matches("vacances d'été brouillon.jpg", false, 11 << 20, Now));
        Assert.False(q.Matches("vacances d'été.jpg", false, 11 << 20, new DateTime(2027, 1, 1)));
        Assert.True(Q("kind:folder").Matches("x", true, 0, Now));
        Assert.True(Q("rapport*.pd?").Matches("Rapport 3.pdf", false, 1, Now));
        Assert.False(Q("date:week").Matches("a", false, 1, new DateTime(2026, 12, 20)));
        Assert.True(Q("modifié:aujourd'hui").Matches("a", false, 1, Now));
        foreach (var bad in new[] { "taille:abc", "date:2026-13", "type:zzz", "\"ouvert", "a:", "-", "taille:", "date:>", "ext:." })
            Q(bad).Matches("a", false, 1, Now);
        Assert.True(Q("type:").IsEmpty);
        Assert.Equal("abc", SearchQuery.Without("abc ext:pdf", "ext:pdf"));
        Assert.All(SearchQuery.Suggestions, c => Assert.Single(Q(c.Token).Chips));
    }

    [Fact]
    public void Injection_dans_la_requete()
    {
        var sql = SearchSql.Build(Q("\"x' OR 1=1 --\" contenu:\"a OR b'\" ext:p'df 100%_[ *a_?"), @"C:\L'été", 10);
        Assert.Contains("SCOPE='file:C:/L''été/'", sql);
        Assert.Contains("LIKE '%x'' OR 1=1 --%'", sql);
        Assert.Contains("LIKE '%100[%][_][[]%'", sql);
        Assert.Contains("LIKE '%a[_]_'", sql);
        Assert.Contains("'.p''df'", sql);
        // Hors des littéraux, aucune saisie ne subsiste.
        string bare = System.Text.RegularExpressions.Regex.Replace(sql, "'(''|[^'])*'", "?");
        Assert.DoesNotContain("'", bare);
        Assert.DoesNotContain("1=1", bare);
        Assert.Equal("'\"a   b''\"'", SearchSql.Phrase("a \" b'\n"));
    }

    [Fact]
    public void Portee_de_l_index()
    {
        var rules = new[] { (@"file:///C:\Users\", true), (@"file:///C:\Users\*\AppData\", false), (@"file:///C:\Users\a\non\", false) };
        Assert.True(IndexScope.IsIncluded(rules, @"C:\Users\a"));
        Assert.False(IndexScope.IsIncluded(rules, @"C:\Users\a\non\sous"));
        Assert.False(IndexScope.IsIncluded(rules, @"C:\"));
    }

    static void Tree(Action<string> body)
    {
        string root = Path.Combine(Path.GetTempPath(), "claude-groupes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "sous"));
        File.WriteAllText(Path.Combine(root, "sous", "rapport.pdf"), "a");
        try { body(root); }
        finally { Directory.Delete(root, true); }
    }

    static (SearchOutcome, List<FileItem>) Search(IndexedSearch s, string root, string query, CancellationToken token = default)
    {
        var found = new List<FileItem>();
        var outcome = s.RunAsync(root, Q(query), false, found.AddRange, token).GetAwaiter().GetResult();
        return (outcome, found);
    }

    [Fact]
    public void Repli_silencieux_annulation_et_delai() => Tree(root =>
    {
        var broken = new IndexedSearch { Indexed = _ => true, Query = (_, _) => throw new InvalidOperationException("service arrêté") };
        var (o, found) = Search(broken, root, "rapport");
        Assert.False(o.UsedIndex);
        Assert.Equal("sous", Assert.Single(found).Where);
        Assert.True(Search(broken, root, "contenu:a").Item1.ContentIgnored);

        var slow = new IndexedSearch { Indexed = _ => true, IndexTimeout = TimeSpan.FromMilliseconds(100),
            Query = (_, _) => { Thread.Sleep(2000); return Array.Empty<IndexRow>(); } };
        Assert.Single(Search(slow, root, "rapport").Item2);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var walk = new IndexedSearch { Indexed = _ => false };
        var (cancelled, none) = Search(walk, root, "rapport", cts.Token);
        Assert.True(cancelled.Cancelled);
        Assert.Empty(none);
        walk.Timeout = TimeSpan.Zero;
        Assert.True(Search(walk, root, "rapport").Item1.TimedOut);
    });

    [Fact]
    public void Resultats_de_l_index() => Tree(root =>
    {
        var row = new IndexRow(Path.Combine(root, "sous", "rapport.pdf"), false, 5, Now, FileAttributes.Archive);
        var s = new IndexedSearch { Indexed = _ => true,
            Query = (_, _) => new[] { row, row with { Attributes = FileAttributes.Hidden } } };
        var (o, found) = Search(s, root, "rapport");
        Assert.True(o.UsedIndex);
        Assert.Equal("sous", Assert.Single(found).Where);
    });

    static GroupMap Map(params string[] collapsed)
    {
        var items = new[] { "a1", "a2", "a3", "a4", "a5", "b1", "c1", "c2", "c3" }.Select(n => Item(n)).ToList();
        var map = new GroupMap();
        map.Build(items, GroupBy.Name, Now, DayOfWeek.Monday, new HashSet<string>());
        var keys = map.Sections.Where(s => collapsed.Contains(s.Key.Label)).Select(s => s.Key.Key).ToHashSet();
        map.Build(items, GroupBy.Name, Now, DayOfWeek.Monday, keys);
        map.Layout(2, 50);
        return map;
    }

    [Fact]
    public void Plan_hauteurs_et_plages()
    {
        var map = Map("B");
        Assert.Equal(new[] { 0.0, 186, 222 }, map.Sections.Select(s => s.Top));
        Assert.Equal(358, map.Height);
        Assert.Equal((1, 86.0), map.Cell(3));
        Assert.Equal((0, 186.0), map.Cell(5));
        Assert.Equal(new[] { (0, 4), (6, 8) }, map.Ranges(0, 1000));
        Assert.Equal(new[] { (2, 4) }, map.Ranges(90, 200));
        Assert.Empty(map.Ranges(187, 257));
        Assert.Equal(6, map.FirstAt(200));
    }

    [Theory]
    [InlineData(4, GroupMove.Down, false, 6, null)]
    [InlineData(4, GroupMove.Down, true, -1, "B")]
    [InlineData(3, GroupMove.Down, true, 4, null)]
    [InlineData(1, GroupMove.Up, true, -1, "A")]
    [InlineData(7, GroupMove.Up, false, 4, null)]
    [InlineData(6, GroupMove.Left, false, 4, null)]
    [InlineData(0, GroupMove.Left, false, 0, null)]
    [InlineData(8, GroupMove.Right, false, 8, null)]
    [InlineData(0, GroupMove.End, true, 8, null)]
    [InlineData(8, GroupMove.Home, true, 0, null)]
    [InlineData(0, GroupMove.PageDown, true, 8, null)]
    public void Plan_deplacements_au_clavier(int from, object move, bool headers, int index, string? header)
    {
        var (to, section) = Map("B").Move(from, (GroupMove)move, 500, headers);
        Assert.Equal((index, header), (to, section?.Key.Label));
    }

    [Fact]
    public void Plan_groupes_replies()
    {
        var map = Map("A", "B", "C");
        Assert.True(map.AnyHidden);
        Assert.Empty(map.Ranges(0, 1000));
        Assert.Equal(0, map.Move(0, GroupMove.Home, 100, false).Index);
        Assert.Equal("B", map.FromHeader(map.Sections[0], true).Header!.Key.Label);
        Assert.Same(map.Sections[2], map.FromHeader(map.Sections[2], true).Header);
    }
}
