using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public class BatchRenameTests
{
    static IReadOnlyList<RenameItem> Run(RenameOptions o, params string[] names) => Run(o, _ => false, names);
    static IReadOnlyList<RenameItem> Run(RenameOptions o, Func<string, bool> exists, params string[] names) =>
        BatchRenameEngine.Preview(names.Select(n => new RenameSource(@"C:\d\" + n, false, new DateTime(2026, 3, 9))).ToList(), o, exists);
    static string[] Names(IReadOnlyList<RenameItem> items) => items.Select(i => i.NewName).ToArray();

    [Fact]
    public void Remplacement_texte_et_regex_en_gardant_l_extension()
    {
        Assert.Equal(new[] { "photo.jpg" }, Names(Run(new() { Find = "IMG", Replace = "photo" }, "img.jpg")));
        Assert.Equal(new[] { "img.jpg" }, Names(Run(new() { Find = "IMG", Replace = "x", MatchCase = true }, "img.jpg")));
        Assert.Equal(new[] { "12-a.txt" }, Names(Run(new() { Find = @"^(\D+)(\d+)$", Replace = "$2-$1", UseRegex = true }, "a12.txt")));
        Assert.Equal(new[] { "a.md" }, Names(Run(new() { Find = "txt", Replace = "md", IncludeExtension = true }, "a.txt")));
        Assert.Equal(new[] { "x.gitignore" }, Names(Run(new() { Prefix = "x" }, ".gitignore")));
    }

    [Fact]
    public void Prefixe_suffixe_numero_casse_et_date()
    {
        var o = new RenameOptions { Prefix = "v-", Suffix = "-f", Number = RenamePlace.After, Start = 5, Step = 5, Digits = 3 };
        Assert.Equal(new[] { "v-a-f 005.txt", "v-b-f 010.txt" }, Names(Run(o, "a.txt", "b.txt")));
        Assert.Equal(new[] { "2026-03-09 Mon Été.TXT" },
            Names(Run(new() { Case = RenameCase.Title, Date = RenamePlace.Before }, "mON éTÉ.TXT")));
        Assert.Equal(new[] { "ABC.txt" }, Names(Run(new() { Case = RenameCase.Upper }, "abc.txt")));
    }

    [Theory]
    [InlineData("CON", RenameStatus.Reserved)]
    [InlineData("com1", RenameStatus.Reserved)]
    [InlineData("a<b", RenameStatus.InvalidChars)]
    [InlineData(@"a\b", RenameStatus.InvalidChars)]
    [InlineData("", RenameStatus.Empty)]
    public void Noms_refuses(string replacement, RenameStatus status)
    {
        var item = Run(new() { Find = "x", Replace = replacement, IncludeExtension = true }, "x")[0];
        Assert.Equal(status, item.Status);
        Assert.False(BatchRenameEngine.CanApply(new[] { item }));
        Assert.Empty(BatchRenameEngine.Plan(new[] { item }));
    }

    [Fact]
    public void Trop_long_doublon_existant_et_regex()
    {
        Assert.Equal(RenameStatus.TooLong, Run(new() { Prefix = new string('a', 256) }, "x")[0].Status);
        Assert.All(Run(new() { Find = @"\d", Replace = "", UseRegex = true }, "a1", "a2"), i =>
            Assert.Equal(RenameStatus.Duplicate, i.Status));
        Assert.Equal(RenameStatus.Exists, Run(new() { Prefix = "n" }, p => p.EndsWith(@"\nx"), "x")[0].Status);
        // La cible est un élément de la sélection qui ne bouge pas.
        Assert.Equal(RenameStatus.Duplicate, Run(new() { Find = "a", Replace = "b" }, _ => true, "a", "b")[0].Status);
        // Changement de casse seule : la cible « existe » mais c'est la source.
        Assert.Equal(RenameStatus.Ok, Run(new() { Case = RenameCase.Upper }, _ => true, "a")[0].Status);
        Assert.Equal(RenameStatus.BadRegex, Run(new() { Find = "(", UseRegex = true }, "a")[0].Status);
        Assert.All(Run(new() { Find = "^(a+)+$", UseRegex = true }, new string('a', 40) + "!", "b"),
            i => Assert.Equal(RenameStatus.Timeout, i.Status));
        Assert.All(Run(new(), "a", "b"), i => Assert.Equal(RenameStatus.Unchanged, i.Status));
    }

    static RenameItem Move(string from, string to) =>
        new(@"C:\d\" + from, @"C:\d\" + to, from, to, RenameStatus.Ok);

    // Rejoue le plan sur un faux dossier : chaque source doit exister et chaque cible être libre.
    static void Check(params (string From, string To)[] moves)
    {
        var steps = BatchRenameEngine.Plan(moves.Select(m => Move(m.From, m.To)).ToList());
        var files = moves.ToDictionary(m => @"C:\d\" + m.From, m => m.From, StringComparer.OrdinalIgnoreCase);
        foreach (var phase in BatchRenameEngine.Phases(steps))
        {
            Assert.All(phase, s => Assert.True(files.ContainsKey(s.OldPath), "source absente au début du lot " + s.OldPath));
            foreach (var step in phase)
            {
                var content = files[step.OldPath];
                files.Remove(step.OldPath);
                files.Add(step.NewPath, content);
            }
        }
        foreach (var m in moves)
            Assert.Equal(m.From, files[@"C:\d\" + m.To]);
        Assert.Equal(moves.Length, files.Count);
    }

    [Fact]
    public void Permutations_chaines_et_casse()
    {
        Check(("a", "b"), ("b", "a"));
        Check(("a", "b"), ("b", "c"), ("c", "a"), ("d", "e"), ("f", "d"));
        Check(("x", "y"), ("y", "z"));
        Check(("a", "A"));
        Assert.Equal(2, BatchRenameEngine.Phases(BatchRenameEngine.Plan(new[] { Move("a", "b"), Move("b", "a") })).Count);
        Assert.Single(BatchRenameEngine.Phases(BatchRenameEngine.Plan(new[] { Move("x", "y"), Move("y", "z") })));
    }

    [Fact]
    public void Les_elements_profonds_passent_avant_leur_dossier()
    {
        var steps = BatchRenameEngine.Plan(new[]
        {
            new RenameItem(@"C:\d\dir", @"C:\d\new", "dir", "new", RenameStatus.Ok),
            new RenameItem(@"C:\d\dir\f", @"C:\d\dir\g", "f", "g", RenameStatus.Ok)
        });
        Assert.Equal(@"C:\d\dir\f", steps[0].OldPath);
    }

    [Fact]
    public void Un_enfant_attend_le_renommage_de_son_dossier()
    {
        var steps = new[] { Move("dir", "new"), new RenameItem(@"C:\d\new\f", @"C:\d\new\g", "f", "g", RenameStatus.Ok) }
            .Select(i => new RenamePair(i.OldPath, i.NewPath)).ToList();
        Assert.Equal(new[] { 1, 1 }, BatchRenameEngine.Phases(steps).Select(p => p.Count));
    }

    [Fact]
    public void Permutation_reelle_sur_le_disque()
    {
        var dir = Directory.CreateTempSubdirectory("wl-rename-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "1.txt"), "un");
            File.WriteAllText(Path.Combine(dir, "2.txt"), "deux");
            var sources = new[] { "1.txt", "2.txt" }.Select(n => new RenameSource(Path.Combine(dir, n), false, DateTime.Now)).ToList();
            var items = BatchRenameEngine.Preview(sources, new() { Find = "^(.)$", Replace = "$1", UseRegex = true }, File.Exists);
            Assert.False(BatchRenameEngine.CanApply(items));
            items = new[]
            {
                items[0] with { NewPath = items[1].OldPath, Status = RenameStatus.Ok },
                items[1] with { NewPath = items[0].OldPath, Status = RenameStatus.Ok }
            };
            foreach (var step in BatchRenameEngine.Plan(items, File.Exists))
                File.Move(step.OldPath, step.NewPath);
            Assert.Equal("deux", File.ReadAllText(Path.Combine(dir, "1.txt")));
            Assert.Equal(2, Directory.GetFiles(dir).Length);
        }
        finally { Directory.Delete(dir, true); }
    }
}
