using System;
using System.Linq;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public sealed class FilesSortTests
{
    static readonly DateTime Day = new(2026, 1, 10);

    static FileItem Item(string name, bool dir, int day, long size) => new(name, @"C:\t\" + name, dir, size, Day.AddDays(day), "");

    static string Order(SortSpec spec) => string.Join(" ", FileSort.Sorted(new[]
    {
        Item("b.txt", false, 9, 10), Item("Neuf", true, 5, 0), Item("a.txt", false, 1, 30), Item("Ancien", true, 0, 0)
    }, spec).Select(i => i.Name));

    [Theory]
    [InlineData((int)SortColumn.Modified, false, "Neuf Ancien b.txt a.txt")]
    [InlineData((int)SortColumn.Modified, true, "Ancien Neuf a.txt b.txt")]
    [InlineData((int)SortColumn.Size, false, "Ancien Neuf a.txt b.txt")]
    [InlineData((int)SortColumn.Size, true, "Ancien Neuf b.txt a.txt")]
    [InlineData((int)SortColumn.Name, false, "Neuf Ancien b.txt a.txt")]
    public void Par_defaut_les_dossiers_restent_a_part(int column, bool ascending, string expected) =>
        Assert.Equal(expected, Order(new SortSpec((SortColumn)column, ascending)));

    [Theory]
    [InlineData((int)SortColumn.Modified, false, "b.txt Neuf a.txt Ancien")]
    [InlineData((int)SortColumn.Size, false, "a.txt b.txt Ancien Neuf")]
    [InlineData((int)SortColumn.Name, true, "a.txt Ancien b.txt Neuf")]
    public void Melanges_chacun_suit_sa_valeur(int column, bool ascending, string expected) =>
        Assert.Equal(expected, Order(new SortSpec((SortColumn)column, ascending, true)));

    [Fact]
    public void Le_reglage_de_depart_ne_melange_pas() => Assert.Equal(new SortSpec(SortColumn.Modified, false, false), SortSpec.Default);
}
