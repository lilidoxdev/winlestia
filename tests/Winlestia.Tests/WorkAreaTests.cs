using PanneauxGlass;
using Xunit;

namespace Winlestia.Tests;

public class WorkAreaTests
{
    static Native.Rect R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };

    [Fact]
    public void TargetSubtractsInsetsFromBounds()
    {
        var t = WorkAreaGeometry.Target(R(0, 0, 3440, 1440), 26, 26, 26, 26);
        Assert.Equal((26, 26, 3414, 1414), (t.Left, t.Top, t.Right, t.Bottom));
    }

    [Fact]
    public void TargetHonoursSecondMonitorOriginAndBiggerBottom()
    {
        var t = WorkAreaGeometry.Target(R(3440, -200, 5360, 880), 10, 10, 10, 90);
        Assert.Equal((3450, -190, 5350, 790), (t.Left, t.Top, t.Right, t.Bottom));
    }

    [Fact]
    public void TargetNeverCollapses()
    {
        var t = WorkAreaGeometry.Target(R(0, 0, 100, 100), 500, -5, 500, 900);
        Assert.True(t.Right > t.Left && t.Bottom > t.Top);
        Assert.True(t.Left >= 0 && t.Top >= 0 && t.Right <= 100 && t.Bottom <= 100);
    }

    [Fact]
    public void WriteOnlyWhenDifferent()
    {
        Assert.False(WorkAreaGeometry.NeedsWrite(R(1, 2, 3, 4), R(1, 2, 3, 4)));
        Assert.True(WorkAreaGeometry.NeedsWrite(R(0, 0, 3440, 1440), R(26, 26, 3414, 1414)));
        Assert.True(WorkAreaGeometry.NeedsWrite(R(26, 26, 3414, 1413), R(26, 26, 3414, 1414)));
    }

    [Fact]
    public void GuardBoundsBurstsAndRecovers()
    {
        var g = new WorkAreaGeometry.WriteGuard(3, 1000);
        Assert.True(g.Allow(0));
        Assert.True(g.Allow(100));
        Assert.True(g.Allow(200));
        Assert.False(g.Allow(300));
        Assert.False(g.Allow(999));
        Assert.True(g.Allow(1000));   // la fenêtre a glissé : l'évènement suivant repasse
    }

    [Fact]
    public void BackoffSuspendsAfterRepeatedExternalResets()
    {
        var b = new WorkAreaGeometry.Backoff(3, 10000, 3000);
        Assert.True(b.ShouldWrite(0, out _)); b.Wrote(0);          // première écriture : pas de conflit
        Assert.True(b.ShouldWrite(700, out _)); b.Wrote(700);      // conflit 1
        Assert.True(b.ShouldWrite(1400, out _)); b.Wrote(1400);    // conflit 2
        Assert.False(b.ShouldWrite(2100, out var first));          // conflit 3 : abandon
        Assert.True(first);
        Assert.True(b.Suspended);
        Assert.False(b.ShouldWrite(2800, out var again));
        Assert.False(again);                                       // journal une seule fois
    }

    [Fact]
    public void BackoffIgnoresSparseChangesAndResumesOnReset()
    {
        var b = new WorkAreaGeometry.Backoff(2, 10000, 3000);
        for (long t = 0; t < 60000; t += 5000)
        {
            Assert.True(b.ShouldWrite(t, out _));                  // changements espacés : jamais un conflit
            b.Wrote(t);
        }
        Assert.False(b.Suspended);
        b.Wrote(100000); b.ShouldWrite(100500, out _); b.Wrote(100500);
        Assert.False(b.ShouldWrite(101000, out _));
        b.Reset();
        Assert.True(b.ShouldWrite(101100, out _));
    }
}
