using System.Collections.Generic;
using System.Linq;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public class FilesTabsAndTypingTests
{
    static ClosedTab Tab(string path, int position = 0) => new(path, new[] { path }, 0, position);

    [Fact]
    public void Pile_bornee_dernier_ferme_premier_rouvert()
    {
        var c = new ClosedTabs(3);
        Assert.Null(c.Pop());
        foreach (var p in new[] { "a", "b", "", "c", "d" })
            c.Push(Tab(p));
        Assert.Equal(new[] { "d", "c", "b" }, c.Items.Select(t => t.Path));
        Assert.Equal("c", c.Take(1)!.Path);
        Assert.Null(c.Take(2));
        Assert.Null(c.Take(-1));
        Assert.Equal("d", c.Pop()!.Path);
        Assert.Equal(1, c.Count);
        Assert.Equal((0, 2), (Tab("a", -4).Slot(5), Tab("a", 9).Slot(2)));
    }

    [Fact]
    public void Historique_copie_borne_et_coherent()
    {
        var c = new ClosedTabs();
        var history = Enumerable.Range(0, 200).Select(i => "p" + i).ToList();
        c.Push(new ClosedTab("p190", history, 190, 1));
        history.Clear();
        var t = c.Pop()!;
        Assert.Equal((ClosedTabs.MaxHistory, "p190"), (t.History.Count, t.History[t.Index]));
        c.Push(new ClosedTab("x", new[] { "a", "b" }, 7, 0));
        t = c.Pop()!;
        Assert.Equal((0, "x"), (t.Index, t.History.Single()));
        c.Push(new ClosedTab("x", new List<string>(), 0, 0));
        Assert.Equal("x", c.Pop()!.History.Single());
    }

    static readonly string[] Names = { "Album", "Avril", "Été", "etude", "Zoé", "aaron", "my file", "Ça" };

    [Fact]
    public void Meme_lettre_repetee_passe_au_suivant()
    {
        var t = new TypeSelect();
        int i = -1, time = 0;
        var seen = new List<int>();
        for (int n = 0; n < 4; n++)
            seen.Add(i = t.Find("a", time += 100, Names, i));
        Assert.Equal(new[] { 0, 1, 5, 0 }, seen);
    }

    [Fact]
    public void Plusieurs_lettres_affinent_sans_quitter_l_element()
    {
        var t = new TypeSelect();
        Assert.Equal(2, t.Find("E", 0, Names, 0));
        Assert.Equal(2, t.Find("t", 200, Names, 2));
        Assert.Equal(3, t.Find("U", 400, Names, 2));
        Assert.Equal(-1, t.Find("x", 600, Names, 3));
        t.Reset();
        Assert.Equal(5, new[] { "a", "a", "r" }.Aggregate(0, (at, s) => t.Find(s, 700, Names, at)));
        t.Reset();
        Assert.Equal(7, t.Find("c", 800, Names, 0));
    }

    [Fact]
    public void Delai_d_une_seconde_meme_au_passage_par_zero()
    {
        var t = new TypeSelect();
        t.Find("e", int.MaxValue - 100, Names, 0);
        Assert.True(t.Active(unchecked(int.MaxValue + 500)));
        Assert.Equal(3, t.Find("tu", unchecked(int.MaxValue + 500), Names, 2));
        Assert.Equal(4, t.Find("z", unchecked(int.MaxValue + 1501), Names, 3));
        Assert.Equal("z", t.Typed);
    }

    [Fact]
    public void Espace_seulement_au_milieu_d_un_nom()
    {
        var t = new TypeSelect();
        Assert.Equal(-1, t.Find(" ", 0, Names, 0));
        Assert.Equal(-1, t.Find("\b", 0, Names, 0));
        Assert.Equal(6, new[] { "m", "y", " ", "f" }.Aggregate(0, (at, s) => t.Find(s, 10, Names, at)));
        Assert.Equal(-1, new TypeSelect().Find("a", 0, System.Array.Empty<string>(), -1));
    }
}
