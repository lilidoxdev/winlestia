// Perte de l'interface pendant le verrouillage : la session n'est jamais rendue sans le verrouillage de Windows.
// Le verrouillage Windows et le hook clavier sont des doublures : aucun test ne verrouille le poste.
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using PanneauxGlass;
namespace Winlestia.Tests;

public class LockHandoverTests : IDisposable
{
    sealed class FakeKeys : ILockKeys
    {
        internal bool Active;
        public void Start() => Active = true;
        public void Stop() => Active = false;
        public void Dispose() => Stop();
    }

    readonly BridgeRig rig = new();
    readonly FakeKeys keys = new();
    bool connected = true, windowsAccepts = true;
    int windowsLocks, notified;
    long idle;
    TaskCompletionSource<bool>? pending; // non nul : confirmation de Windows différée
    readonly LockService service;

    public LockHandoverTests()
    {
        Assert.Equal("ok", LockRules.SetPassword(rig.Prefs, "", "secret"));
        rig.Prefs.LockEnabled = true;
        service = new LockService(Dispatcher.CurrentDispatcher, () => notified++, () => connected, () => false,
            () => { windowsLocks++; return pending?.Task ?? Task.FromResult(windowsAccepts); }, keys, () => idle);
    }

    public void Dispose()
    {
        service.Dispose();
        rig.Dispose();
    }

    void LockShown()
    {
        Assert.True(service.LockNow());
        service.Shown();
    }

    [Fact]
    public void ClientLostWhileLockedHandsOverToWindows()
    {
        LockShown();
        connected = false;
        service.ClientLost();
        Assert.Equal(1, windowsLocks);
        Assert.False(service.IsLocked);
        Assert.False(keys.Active);
    }

    [Fact]
    public void ClientLostStaysLockedWithoutKeyHookWhenWindowsRefuses()
    {
        windowsAccepts = false;
        LockShown();
        service.ClientLost();
        Assert.True(service.IsLocked);
        Assert.False(keys.Active);
        // L'interface relancée réaffiche le verrou : le filtrage des touches revient.
        service.Shown();
        Assert.True(service.IsLocked);
        Assert.True(keys.Active);
    }

    [Fact]
    public void ReconnectedClientUnlocksNormally()
    {
        windowsAccepts = false;
        LockShown();
        service.ClientLost();
        service.Shown();
        service.Unlock("secret");
        Assert.True(rig.PumpUntil(() => !service.IsLocked));
        Assert.False(keys.Active);
    }

    [Fact]
    public void NormalUnlockNeverLocksWindows()
    {
        LockShown();
        service.Unlock("secret");
        Assert.True(rig.PumpUntil(() => !service.IsLocked));
        service.ClientLost();
        service.Dispose();
        Assert.Equal(0, windowsLocks);
    }

    [Fact]
    public void StaysLockedUntilWindowsConfirms()
    {
        pending = new TaskCompletionSource<bool>();
        LockShown();
        service.ClientLost();
        service.ClientLost();
        Assert.True(service.IsLocked);
        Assert.False(keys.Active);
        Assert.Equal(1, windowsLocks);
        pending.SetResult(true);
        Assert.True(rig.PumpUntil(() => !service.IsLocked));
    }

    [Fact]
    public void UnconfirmedRequestKeepsTheLockAndCanBeRetried()
    {
        pending = new TaskCompletionSource<bool>();
        LockShown();
        service.ClientLost();
        pending.SetResult(false);
        rig.Pump();
        Assert.True(service.IsLocked);
        pending = null;
        // Le refus est traité sur le thread du dispatcher ; la demande suivante n'est possible qu'ensuite.
        Assert.True(rig.PumpUntil(() => { service.ClientLost(); return !service.IsLocked; }));
        Assert.Equal(2, windowsLocks);
    }

    [Fact]
    public void NoIdleRelockUntilRealInputAfterHandover()
    {
        rig.Prefs.LockIdleSeconds = 60;
        idle = 3_600_000;
        LockShown();
        service.ClientLost();
        service.Rearm();
        Assert.False(service.IsLocked);
        Thread.Sleep(50);
        idle = 0; // saisie réelle
        service.Rearm();
        idle = 3_600_000;
        service.Rearm();
        Assert.True(service.IsLocked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RescueRequestsWindowsAndAlwaysReleases(bool accepted)
    {
        service.Rescue();
        Assert.Equal(0, windowsLocks);
        windowsAccepts = accepted;
        pending = accepted ? new TaskCompletionSource<bool>() : null; // jamais confirmé : le secours n'attend pas
        LockShown();
        service.Rescue();
        Assert.Equal(1, windowsLocks);
        Assert.False(service.IsLocked);
        Assert.False(keys.Active);
    }

    [Fact]
    public void ShutdownWaitsForTheConfirmationDeliveredOnItsThread()
    {
        pending = new TaskCompletionSource<bool>();
        LockShown();
        var confirmed = false;
        Dispatcher.CurrentDispatcher.BeginInvoke((Action)(() => { confirmed = true; pending.SetResult(true); }));
        service.Dispose();
        Assert.True(confirmed);
    }

    [Fact]
    public async Task WindowsLockIsDoneOnlyOnceTheSessionReportsIt()
    {
        Action? locked = null;
        int requests = 0, watching = 0;
        Task<bool> Ask(bool disabled, bool accepted, int timeoutMs) => WindowsLock.Request(() => disabled,
            () => { requests++; return accepted; },
            l => { locked = l; watching++; return new Unwatch(() => Interlocked.Decrement(ref watching)); },
            TimeSpan.FromMilliseconds(timeoutMs));

        var task = Ask(false, true, 30_000);
        Assert.False(task.IsCompleted);
        locked!();
        Assert.True(await task);
        Assert.False(await Ask(false, true, 50));
        Assert.False(await Ask(false, false, 30_000));
        Assert.False(await Ask(true, true, 30_000));
        Assert.Equal(3, requests);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref watching) == 0, 2000));
    }

    sealed class Unwatch(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }

    [Fact]
    public void BackendShutdownWhileLockedLocksWindows()
    {
        LockShown();
        service.Dispose();
        service.Dispose();
        Assert.Equal(1, windowsLocks);
        Assert.False(keys.Active);
    }
}
