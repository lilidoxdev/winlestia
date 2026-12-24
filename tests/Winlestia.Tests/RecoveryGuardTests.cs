using System.Collections.Generic;
using System.IO;
using PanneauxGlass;
using Xunit;

using System;
namespace Winlestia.Tests;

public class RecoveryGuardTests
{
    sealed class Fake : RecoveryGuard.IProcess
    {
        internal bool Dead, Stopped;
        Action? exited;
        public bool Exited => Dead;
        public void Watch(Action callback) => exited = callback;
        // Fin du processus signalée comme par Process.Exited (y compris en retard, pour une ancienne instance).
        internal void Die() { Dead = true; exited?.Invoke(); }
        public void Stop() => Stopped = true;
    }

    static (RecoveryGuard guard, List<Fake> started) Make(Func<long>? clock = null)
    {
        var started = new List<Fake>();
        return (new RecoveryGuard(() => { var p = new Fake(); started.Add(p); return p; }, clock), started);
    }

    [Fact]
    public void FrameAndTaskbarShareOneGuard()
    {
        var (guard, started) = Make();
        Assert.True(guard.Acquire("frame"));
        Assert.True(guard.Acquire("taskbar"));
        Assert.True(guard.Acquire("frame"));
        var only = Assert.Single(started);
        guard.Release("taskbar");
        Assert.False(only.Stopped);
        guard.Release("frame");
        Assert.True(only.Stopped);
        guard.Release("frame");
    }

    [Fact]
    public void KilledGuardIsStartedAgain()
    {
        var (guard, started) = Make();
        guard.Acquire("frame");
        started[0].Dead = true;
        guard.Acquire("frame");
        Assert.Equal(2, started.Count);
    }

    [Fact]
    public void GuardKilledWhileHeldIsRelaunchedAtOnce()
    {
        var (guard, started) = Make();
        guard.Acquire("taskbar");
        started[0].Die();
        Assert.Equal(2, started.Count);
        Assert.True(started[0].Stopped);
        guard.Release("taskbar");
        Assert.True(started[1].Stopped);
    }

    [Fact]
    public void ReleasedGuardIsNotRelaunched()
    {
        var (guard, started) = Make();
        guard.Acquire("taskbar");
        guard.Release("taskbar");
        started[0].Die();
        Assert.Single(started);
    }

    [Fact]
    public void RelaunchIsBoundedPerMinute()
    {
        long now = 1000;
        var (guard, started) = Make(() => now);
        guard.Acquire("taskbar");
        for (int i = 0; i < 10; i++)
            started[^1].Die();
        Assert.Equal(4, started.Count);
        now += 60000;
        guard.Acquire("taskbar");   // demande explicite : repart, avec un nouveau budget
        started[^1].Die();
        Assert.Equal(6, started.Count);
    }

    [Fact]
    public void ExitOfAnOlderInstanceIsIgnored()
    {
        var (guard, started) = Make();
        guard.Acquire("frame");
        started[0].Dead = true;
        guard.Acquire("frame");
        started[0].Die();
        Assert.Equal(2, started.Count);
    }

    [Fact]
    public void FailedStartIsReported() => Assert.False(new RecoveryGuard(() => null).Acquire("frame"));
}

public class RestoreStepsTests
{
    [Fact]
    public void EveryStepRunsAfterAFailure()
    {
        var ran = new List<int>();
        TaskbarLeasePolicy.RunSteps(() => ran.Add(1), () => throw new System.UnauthorizedAccessException(), () => ran.Add(3));
        Assert.Equal(new[] { 1, 3 }, ran);
    }

    [Fact]
    public void UndeletableMarkerDoesNotThrow()
    {
        using var dir = new TempDir();
        string path = dir.Combine("taskbar-session.json");
        Directory.CreateDirectory(path + ".pending");   // la suppression lève UnauthorizedAccessException
        TaskbarLeasePolicy.ClearPending(path);
    }
}

public class FrameFitTests
{
    static Native.Rect R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };
    static readonly Native.Rect Area = R(0, 0, 2560, 1400);
    static (int, int, int, int) T(Native.Rect r) => (r.Left, r.Top, r.Right, r.Bottom);

    [Theory]
    [InlineData(7)]     // 100 %
    [InlineData(11)]    // 150 %
    public void SnappedWindowKeepsItsInvisibleBorders(int m)
    {
        var window = R(-m, 0, 1280 + m, 1400 + m);
        Assert.Equal(T(window), T(WorkAreaGeometry.Fit(window, R(0, 0, 1280, 1400), Area)));
    }

    [Fact]
    public void OverflowingWindowIsFittedByItsVisibleFrame() =>
        Assert.Equal((-7, 0, 1287, 1407), T(WorkAreaGeometry.Fit(R(-37, -20, 1257, 1387), R(-30, -20, 1250, 1380), Area)));

    [Fact]
    public void BorderlessWindowIsClampedAsIs() =>
        Assert.Equal((0, 0, 800, 600), T(WorkAreaGeometry.Fit(R(-20, -10, 780, 590), R(-20, -10, 780, 590), Area)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]     // rectangle DWM hors de la fenêtre : incohérent, ignoré
    public void WithoutUsableFrameTheWindowRectIsUsed(bool incoherent) =>
        Assert.Equal((0, 0, 800, 600), T(WorkAreaGeometry.Fit(R(-20, -10, 780, 590),
            incoherent ? R(-90, -10, 900, 590) : null, Area)));
}
