using System;
using System.Diagnostics;
using System.Threading;
using PanneauxGlass;

namespace Winlestia.Tests;

public class AudioDemandTests
{
    [Theory]
    [InlineData(false, 0, false, false, "Off")]
    [InlineData(false, 7, true, false, "Off")]   // panneau fermé : page et drapeau périmés ignorés
    [InlineData(false, 0, false, true, "Media")] // la Pilule seule
    [InlineData(true, 1, false, false, "Media")] // page Média : volume du lecteur seulement
    [InlineData(true, 7, false, false, "Full")]
    [InlineData(true, 7, false, true, "Full")]
    [InlineData(true, 4, true, false, "Full")]   // centre de contrôle, page Son
    [InlineData(true, 4, false, false, "Off")]
    public void DemandFollowsVisibleSurfaces(bool active, int page, bool mixer, bool pill, string expected) =>
        Assert.Equal(expected, AudioDemandPolicy.For(active, page, mixer, pill).ToString());

    [Fact]
    public void ProbeNeverBlocksAndPublishesTheAnswerLater()
    {
        using var release = new ManualResetEventSlim();
        int calls = 0;
        var probe = new BackgroundProbe(() => { Interlocked.Increment(ref calls); release.Wait(5000); return true; });
        var watch = Stopwatch.StartNew();
        Assert.Null(probe.Value);
        Assert.Null(probe.Value);
        Assert.True(watch.ElapsedMilliseconds < 1000);
        release.Set();
        Assert.True(SpinWait.SpinUntil(() => probe.Value == true, 5000));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ProbeKeepsAnExplicitAnswer()
    {
        var probe = new BackgroundProbe(() => false);
        probe.Set(true);
        Assert.True(probe.Value);
        probe.Refresh();
        Assert.False(probe.Value);
    }
}
