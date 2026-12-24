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

    static readonly Native.Rect Full = R(0, 0, 1920, 1080), Framed = R(26, 26, 1894, 1054);

    // Un cycle : la zone vivante est `current`, on écrit si la garde l'autorise.
    static bool Cycle(WorkAreaGeometry.Backoff b, long now, Native.Rect current)
    {
        bool write = b.ShouldWrite(now, current, out _);
        if (write)
            b.Wrote(now, current);
        return write;
    }

    [Fact]
    public void BackoffSuspendsAfterRepeatedExternalResets()
    {
        var b = new WorkAreaGeometry.Backoff(3, 10000, 3000);
        Assert.True(Cycle(b, 0, Full));              // première écriture : pas de conflit
        Assert.True(Cycle(b, 700, Full));            // retour à la valeur précédente : conflit 1
        Assert.True(Cycle(b, 1400, Full));           // conflit 2
        Assert.False(Cycle(b, 2100, Full));          // conflit 3 : abandon
        Assert.True(b.Suspended);
    }

    [Fact]
    public void RewriteWithAnotherValueIsNotAConflict()
    {
        var b = new WorkAreaGeometry.Backoff(2, 10000, 3000);
        for (int i = 0; i < 10; i++)                 // réglage d'épaisseur : la zone change mais ne revient jamais en arrière
            Assert.True(Cycle(b, i * 500, R(0, 0, 1920, 1000 - i)));
        Assert.False(b.Suspended);
    }

    [Fact]
    public void SuspensionResumesAfterADelayThenBacksOffLonger()
    {
        var b = new WorkAreaGeometry.Backoff(2, 10000, 3000, 30000);
        Cycle(b, 0, Full); Cycle(b, 700, Full);
        Assert.False(Cycle(b, 1400, Full));
        Assert.Equal(30000, b.RetryInMs(1400));
        Assert.False(Cycle(b, 31000, Full));
        Assert.True(Cycle(b, 31400, Full));          // reprise sans Reset
        Assert.False(b.Suspended);
        Cycle(b, 32100, Full);
        Assert.False(Cycle(b, 32800, Full));
        Assert.Equal(60000, b.RetryInMs(32800));     // bras de fer persistant : délai doublé
        b.Reset();
        Assert.True(Cycle(b, 33000, Full));
    }

    [Fact]
    public void BackoffCountsEachMonitorSeparately()
    {
        var monitors = new WorkAreaGeometry.Backoffs();
        for (int i = 0; i < 8; i++)                  // huit écrans, une écriture chacun dans la même passe
            Assert.True(Cycle(monitors.For("DISPLAY" + i), i, Full));
        Assert.Same(monitors.For("DISPLAY0"), monitors.For("DISPLAY0"));
        Assert.False(monitors.For("DISPLAY7").Suspended);
    }

    [Fact]
    public void AskingTwiceForTheSameResetCountsOnce()
    {
        var b = new WorkAreaGeometry.Backoff(3, 10000, 3000);
        Cycle(b, 0, Full);
        for (int i = 1; i <= 6; i++)                 // écriture différée par la limite de rafale : la zone est relue plusieurs fois
            Assert.True(b.ShouldWrite(i * 100, Full, out _));
        Assert.False(b.Suspended);
    }
}
