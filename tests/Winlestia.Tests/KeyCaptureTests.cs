// C#12 / Capture des touches du hook clavier pour l'enregistreur de raccourci : sans hook réel, KeyCapture.Feed est appelé à la main.
using System;
using System.Collections.Generic;
using System.Threading;
using PanneauxGlass;
namespace Winlestia.Tests;
public class KeyCaptureTests
{
    static (KeyCapture cap, List<(uint vk, bool up)> seen, int[] stops) Armed(int timeout = 20000)
    {
        var cap = new KeyCapture { Timeout = timeout };
        var seen = new List<(uint, bool)>();
        var stops = new int[1];
        cap.Start((vk, up) => { lock (seen) seen.Add((vk, up)); }, () => Interlocked.Increment(ref stops[0]));
        return (cap, seen, stops);
    }

    [Fact]
    public void InactiveCaptureSwallowsNothing()
    {
        var cap = new KeyCapture();
        Assert.False(cap.Active);
        Assert.False(cap.Feed(0x41, false));
        Assert.False(cap.Feed(0x41, true));
    }

    [Fact]
    public void StartReportsAndSwallowsKeysThenStopReleasesTheHook()
    {
        var (cap, seen, _) = Armed();
        Assert.True(cap.Active);
        Assert.True(cap.Feed(0x5B, false));
        Assert.True(cap.Feed(0x41, false));
        Assert.True(cap.Feed(0x41, false));   // répétition automatique : avalée, rapportée une seule fois
        Assert.True(cap.Feed(0x41, true));
        Assert.True(cap.Feed(0x5B, true));
        Assert.Equal(new (uint, bool)[] { (0x5B, false), (0x41, false), (0x41, true), (0x5B, true) }, seen);
        cap.Stop();
        Assert.False(cap.Active);
        Assert.False(cap.Feed(0x42, false));
        Assert.Equal(4, seen.Count);
    }

    [Fact]
    public void ReleaseOfASwallowedKeyStaysSwallowedAfterStop()
    {
        var (cap, _, _) = Armed();
        Assert.True(cap.Feed(0x5B, false));
        cap.Stop();
        Assert.True(cap.Feed(0x5B, true));    // sinon Win relâché seul ouvrirait Démarrer
        Assert.False(cap.Feed(0x5B, true));
    }

    [Fact]
    public void ModifiersAreReportedButNotSwallowed()
    {
        var (cap, seen, _) = Armed();
        Assert.False(cap.Feed(0xA2, false));
        Assert.False(cap.Feed(0xA4, false));
        Assert.False(cap.Feed(0xA2, true));
        Assert.Equal(3, seen.Count);
    }

    [Fact]
    public void RescueComboPassesThroughAndEndsTheCapture()
    {
        var (cap, seen, stops) = Armed();
        Assert.False(cap.Feed(0xA2, false));
        Assert.False(cap.Feed(0xA4, false));
        Assert.False(cap.Feed(0x08, false));   // Ctrl+Alt+Retour arrière : jamais avalé
        Assert.False(cap.Active);
        Assert.Equal(1, stops[0]);
        Assert.DoesNotContain(((uint)0x08, false), seen);
    }

    [Fact]
    public void BackspaceAloneIsStillCaptured()
    {
        var (cap, _, stops) = Armed();
        Assert.True(cap.Feed(0x08, false));
        Assert.True(cap.Active);
        Assert.Equal(0, stops[0]);
    }

    [Fact]
    public void SingleShotTimeoutStopsTheCaptureOnce()
    {
        var (cap, _, stops) = Armed(80);
        SpinWait.SpinUntil(() => stops[0] > 0, 3000);
        Assert.Equal(1, stops[0]);
        Assert.False(cap.Active);
        Thread.Sleep(250);
        Assert.Equal(1, stops[0]);
        Assert.False(cap.Feed(0x41, false));
    }

    [Fact]
    public void ExplicitStopCancelsTheTimeoutAndRestartRearmsIt()
    {
        var (cap, _, stops) = Armed(120);
        cap.Stop();
        Thread.Sleep(300);
        Assert.Equal(0, stops[0]);
        cap.Timeout = 80;
        cap.Start((_, _) => { }, () => Interlocked.Increment(ref stops[0]));
        SpinWait.SpinUntil(() => stops[0] > 0, 3000);
        Assert.Equal(1, stops[0]);
    }

    [Fact]
    public void BridgeActionArmsAndStopsTheSharedCapture() => BridgeHandlerTests.With(r =>
    {
        r.Run("captureShortcutMode", "{\"enabled\":true}");
        Assert.True(KeyCapture.Shared.Active);
        r.Run("captureShortcutMode", "{\"enabled\":false}");
        Assert.False(KeyCapture.Shared.Active);
    });
}
