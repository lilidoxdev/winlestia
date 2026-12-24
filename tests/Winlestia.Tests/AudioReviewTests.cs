using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using PanneauxGlass;

namespace Winlestia.Tests;

public class AudioReviewTests
{
    [Fact]
    public void FailedRescanBacksOffThenStops()
    {
        var retry = new RescanRetry();
        long now = 0;
        foreach (int delay in new[] { 2000, 4000, 8000 })
        {
            retry.Completed(true, now);
            Assert.Equal(delay, retry.Wait(now));
            Assert.False(retry.TakeDue(now + delay - 1));
            Assert.True(retry.TakeDue(now += delay));
        }
        retry.Completed(true, now);
        Assert.Equal(Timeout.Infinite, retry.Wait(now));
        retry.Reset(); // évènement : les essais reviennent
        retry.Completed(true, now);
        Assert.Equal(2000, retry.Wait(now));
    }

    [Fact]
    public void SuccessfulRescanCancelsTheRetry()
    {
        var retry = new RescanRetry();
        retry.Completed(true, 0);
        retry.Completed(false, 1);
        Assert.Equal(Timeout.Infinite, retry.Wait(1));
        Assert.False(retry.TakeDue(100000));
    }

    [Fact]
    public void LateFirstAnswerDoesNotOverwriteAnExplicitOne()
    {
        using var asked = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var answered = new ManualResetEventSlim();
        var probe = new BackgroundProbe(() => { asked.Set(); release.Wait(5000); answered.Set(); return false; });
        Assert.Null(probe.Value);
        Assert.True(asked.Wait(5000));
        probe.Set(true); // tâche créée pendant que la première question court
        release.Set();
        Assert.True(answered.Wait(5000));
        Assert.False(SpinWait.SpinUntil(() => probe.Value == false, 300));
    }

    [Fact]
    public void AdoptingAProcessHandleClosesTheEventItReplaces()
    {
        using var target = new ManualResetEvent(false);
        var original = target.SafeWaitHandle;
        var replacement = new SafeWaitHandle(new IntPtr(-1), false);
        AudioProcessCache.Adopt(target, replacement);
        Assert.True(original.IsClosed);
        Assert.Same(replacement, target.SafeWaitHandle);
    }

    [Fact]
    public void AliveFollowsTheProcessNotASnapshot()
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c pause")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        };
        using var process = Process.Start(info)!;
        Assert.True(AudioProcessCache.Alive(process.Id));
        process.Kill();
        process.WaitForExit();
        // L'objet Process garde un handle : le PID ne peut pas être réattribué ici.
        Assert.False(AudioProcessCache.Alive(process.Id));
    }
}
