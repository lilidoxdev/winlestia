using System.Windows;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

// Colonnes de la vue détails quand un volet rétrécit.
public class FilesColumnLayoutTests
{
    static readonly GridLength None = new(0);

    [Fact]
    public void TypeGoesFirstThenDate()
    {
        var columns = new ColumnLayout();
        columns.Fit(900);
        Assert.NotEqual(None, columns.TypeW);
        Assert.NotEqual(None, columns.ModW);
        columns.Fit(Metrics.NarrowList - 1);
        Assert.Equal(None, columns.TypeW);
        Assert.NotEqual(None, columns.ModW);
        columns.Fit(Metrics.PaneMin);
        Assert.Equal(None, columns.TypeW);
        Assert.Equal(None, columns.ModW);
        Assert.NotEqual(None, columns.SizeW);
    }

    [Fact]
    public void DateGoesBeforeNameFallsBelowMinimum()
    {
        var columns = new ColumnLayout();
        for (double width = Metrics.PaneMin; width < Metrics.NarrowList; width++)
        {
            columns.Fit(width);
            double name = width - Metrics.IconColumn - Metrics.ScrollWidth - columns.ModW.Value - columns.TypeW.Value - columns.SizeW.Value;
            Assert.True(columns.ModW == None || name >= Metrics.NameMin, $"{width} : {name}");
        }
    }

    [Fact]
    public void WidthsComeBackAndPanesAreIndependent()
    {
        ColumnLayout one = new(), two = new();
        one.Fit(900);
        two.Fit(900);
        one.Resize("type", 30);
        Assert.Equal(two.TypeW.Value + 30, one.TypeW.Value);
        var before = one.TypeW;
        one.Fit(Metrics.PaneMin);
        Assert.NotEqual(None, two.TypeW);
        one.Fit(900);
        Assert.Equal(before, one.TypeW);
    }
}
