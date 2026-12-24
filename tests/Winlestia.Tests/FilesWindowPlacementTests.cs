using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public class FilesWindowPlacementTests
{
    static readonly ScreenArea Main = new(new(0, 40, 1920, 1000), 96, true), Right = new(new(1920, 0, 2560, 1400), 144, false);
    static readonly ScreenArea[] Both = { Main, Right }, One = { Main };

    static void Inside(PxRect r, ScreenArea s) => Assert.True(r.Left >= s.Work.Left && r.Top >= s.Work.Top && r.Right <= s.Work.Right
        && r.Bottom <= s.Work.Bottom && r.Width > 0 && r.Height > 0, r.ToString());

    [Fact]
    public void Position_rendue_telle_quelle()
    {
        var (b, max) = WindowPlacement.Resolve(new(2000, 100, 1500, 900, 144, true), Both);
        Assert.Equal(new PxRect(2000, 100, 1500, 900), b);
        Assert.True(max);
    }

    [Fact]
    public void Ecran_debranche_recentre_a_la_meme_taille_logique()
    {
        var (b, _) = WindowPlacement.Resolve(new(2000, 100, 1500, 900, 144, false), One);
        Assert.Equal(new PxRect(460, 240, 1000, 600), b);
    }

    [Fact]
    public void Echelle_changee_garde_la_taille_logique()
    {
        var (b, _) = WindowPlacement.Resolve(new(100, 100, 800, 600, 96, false), new[] { Main with { Dpi = 144 } });
        Assert.Equal((1200, 900), (b.Width, b.Height));
    }

    [Fact]
    public void Reglage_absent_ou_absurde_donne_la_taille_par_defaut_visible()
    {
        var saved = new SavedPlacement?[] { null, new(0, 0, 0, 0, 96, true), new(0, 0, 800, 600, 0, true),
            new(int.MaxValue, int.MinValue, int.MaxValue, int.MaxValue, 96, false), new(0, -5000, 800, 600, 96, false),
            new(100, 100, 9000, 9000, 96, false) };
        Assert.All(saved, s => Inside(WindowPlacement.Resolve(s, One).Bounds, Main));
        Assert.False(WindowPlacement.Resolve(saved[1], One).Maximized);
        // Écran plus petit que la taille minimale.
        var tiny = new ScreenArea(new(0, 0, 500, 300), 96, true);
        Inside(WindowPlacement.Resolve(null, new[] { tiny }, new[] { new PxRect(0, 0, 500, 300) }).Bounds, tiny);
    }

    [Theory]
    [InlineData(800, 600)]
    [InlineData(1920, 1000)]
    [InlineData(1900, 980)]
    public void Fenetres_suivantes_decalees_sans_se_recouvrir(int width, int height)
    {
        var saved = new SavedPlacement(0, 40, width, height, 96, false);
        var open = new List<PxRect>();
        for (int i = 0; i < 6; i++)
        {
            var b = WindowPlacement.Resolve(saved, One, open).Bounds;
            Inside(b, Main);
            Assert.DoesNotContain(open, o => Math.Abs(o.Left - b.Left) < 16 && Math.Abs(o.Top - b.Top) < 16);
            open.Add(b);
        }
    }

    [Fact]
    public void Fichier_ecrit_puis_relu_et_illisible_ignore()
    {
        using var dir = new TempDir();
        string file = dir.Combine("sous", "window.json");
        var p = new SavedPlacement(-10, 20, 800, 600, 120, true);
        Assert.Null(WindowPlacement.Read(file));
        WindowPlacement.Write(file, p);
        Assert.Equal(p, WindowPlacement.Read(file));
        File.WriteAllText(file, "{");
        Assert.Null(WindowPlacement.Read(file));
    }

    [Fact]
    public void Ecrans_reels_enumeres() => Assert.Single(WindowPlacement.Screens(), s => s.Primary);
}
