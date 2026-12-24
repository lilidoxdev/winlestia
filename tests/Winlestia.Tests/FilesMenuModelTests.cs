using System.Windows;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public sealed class FilesMenuModelTests
{
    static readonly Rect Work = new(0, 0, 1000, 800);

    [Theory]
    [InlineData("Copier\tCtrl+C", "Copier", "Ctrl+C")]
    [InlineData("&Ouvrir", "Ouvrir", "")]
    [InlineData("Recherche && tri", "Recherche & tri", "")]
    public void Le_libelle_se_separe_du_raccourci(string text, string label, string shortcut)
    {
        var parts = MenuModel.Split(text);
        Assert.Equal((label, shortcut), (parts.Label, parts.Shortcut));
    }

    [Fact]
    public void Les_fleches_sautent_les_separateurs_et_bouclent()
    {
        var keys = Keys("Ouvrir", null, "Copier", "Couper");
        Assert.Equal(2, MenuModel.Next(keys, 0, 1));
        Assert.Equal(0, MenuModel.Next(keys, 2, -1));
        Assert.Equal(0, MenuModel.Next(keys, 3, 1));
        Assert.Equal(3, MenuModel.Next(keys, 0, -1));
        Assert.Equal(0, MenuModel.Next(keys, -1, 1));
    }

    [Fact]
    public void Une_lettre_partagee_parcourt_et_une_lettre_seule_choisit()
    {
        var keys = Keys("Ouvrir", null, "Copier", "Couper");
        Assert.Equal((2, false), MenuModel.Find(keys, 0, 'c'));
        Assert.Equal((3, false), MenuModel.Find(keys, 2, 'C'));
        Assert.Equal((2, false), MenuModel.Find(keys, 3, 'c'));
        Assert.Equal((0, true), MenuModel.Find(keys, 3, 'o'));
        Assert.True(MenuModel.Find(keys, 0, 'z').Index < 0);
    }

    [Theory]
    [InlineData(100, 100, 200, 300, 100, 100)]   // place libre : sous le pointeur
    [InlineData(950, 100, 200, 300, 750, 100)]   // bord droit : à gauche du pointeur
    [InlineData(100, 700, 200, 300, 100, 400)]   // bord bas : au-dessus
    public void Le_menu_reste_dans_l_ecran(double x, double y, double w, double h, double left, double top) =>
        Assert.Equal(new Rect(left, top, w, h), MenuModel.Place(new Point(x, y), new Size(w, h), Work));

    [Fact]
    public void Un_menu_trop_haut_prend_la_hauteur_de_l_ecran()
    {
        var area = MenuModel.Place(new Point(990, 790), new Size(300, 5000), Work);
        Assert.True(Work.Contains(area));
        Assert.Equal(Work.Height, area.Height);
    }

    [Fact]
    public void Le_sous_menu_passe_a_gauche_quand_la_droite_manque()
    {
        var free = MenuModel.PlaceSub(new Rect(100, 100, 200, 300), 150, new Size(200, 100), Work, 5);
        var tight = MenuModel.PlaceSub(new Rect(750, 100, 200, 300), 750, new Size(200, 100), Work, 5);
        Assert.Equal(295, free.Left);
        Assert.Equal(555, tight.Left);
        Assert.True(Work.Contains(tight));
    }

    static char?[] Keys(params string?[] labels) => System.Array.ConvertAll<string?,
        char?>(labels, l => l == null ? null : MenuModel.Split(l).Key);
}
