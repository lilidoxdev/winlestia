using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

// Lot 0 : accusé des ouvertures différées, Maj au moment du choix, cible du menu, marge de la fenêtre agrandie.
public class FilesShowQueueTests
{
    [Fact]
    public async Task NestedRequestIsAnsweredAfterItsOwnDisplay()
    {
        var q = new ShowQueue(5);
        string title = "";
        Task<bool>? inner = null;
        bool answeredEarly = true;
        bool Core(string path, string? select)
        {
            if (path == "a")
            {
                inner = q.Run("b", null, Core, () => false);
                answeredEarly = inner.IsCompleted;
            }
            title = path;
            return title == path;
        }
        Assert.True(await q.Run("a", null, Core, () => false));
        Assert.False(answeredEarly);
        Assert.True(await inner!);
        Assert.Equal("b", title);
    }

    [Fact]
    public async Task RefusedClosedFullAndFailedAreNeverAcknowledged()
    {
        var q = new ShowQueue(1);
        var seen = new List<string>();
        var nested = new List<Task<bool>>();
        bool closed = false;
        bool Core(string path, string? select)
        {
            seen.Add(path);
            if (path == "a")
            {
                nested.Add(q.Run("b", null, Core, () => closed));
                nested.Add(q.Run("trop", null, Core, () => closed));
                throw new InvalidOperationException("x");
            }
            return false;
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => q.Run("a", null, Core, () => closed));
        Assert.False(await nested[0]);   // affichée mais refusée
        Assert.False(await nested[1]);   // file pleine
        Assert.Equal(new[] { "a", "b" }, seen);
        closed = true;
        Assert.False(await q.Run("c", null, Core, () => closed));
    }

    [Fact]
    public async Task DropAnswersEveryWaiter()
    {
        var q = new ShowQueue(5);
        Task<bool>? inner = null;
        List<string>? dropped = null;
        await q.Run("a", null, (_, _) =>
        {
            inner = q.Run("b", null, (_, _) => true, () => false);
            dropped = q.Drop(false);
            return true;
        }, () => false);
        Assert.Equal(new[] { "b" }, dropped);
        Assert.False(await inner!);
    }

    [Theory]
    [InlineData(false, true, false)]   // Maj+F10 resté enfoncé
    [InlineData(true, false, false)]   // Maj+F10 relâché puis Supprimer
    [InlineData(true, true, true)]     // Maj repris au moment du choix
    [InlineData(false, false, false)]
    public void PermanentNeedsShiftAtTheChoice(bool released, bool down, bool expected) =>
        Assert.Equal(expected, WindowRules.Permanent(released, down));

    [Theory]
    [InlineData(@"C:\", true)]
    [InlineData("D:", true)]
    [InlineData(@"C:\Windows", false)]
    [InlineData(@"\\srv\part\dossier", false)]
    [InlineData("", false)]
    public void DriveRootIsRecognised(string path, bool root) => Assert.Equal(root, WindowRules.IsRoot(path));

    [Fact]
    public void MaximizedOverflowBecomesMargin()
    {
        var work = new Rect(0, 0, 1920, 1032);
        Assert.Equal(new Thickness(8), WindowRules.Overflow(new Rect(-8, -8, 1936, 1048), work, 1));
        Assert.Equal(new Thickness(6), WindowRules.Overflow(new Rect(-9, -9, 1938, 1050), work, 1.5));
        Assert.Equal(new Thickness(0), WindowRules.Overflow(new Rect(10, 10, 800, 600), work, 1));
    }
}
