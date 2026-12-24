// language: C# 12, file: WindowsLock.cs, target: Windows 11 / .NET 8, verrouillage de Windows confirmé par l'ouverture de session
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
namespace PanneauxGlass;

// LockWorkStation qui rend vrai signifie seulement « demandé » : la main n'est passée qu'à l'évènement SessionLock.
internal static class WindowsLock
{
    static readonly TimeSpan Confirmation = TimeSpan.FromSeconds(3);

    internal static Task<bool> Lock() => Request(Disabled, SystemActions.LockNow, OnSessionLock, Confirmation);

    // Vrai à la confirmation ; faux si la stratégie l'interdit, si la demande est refusée ou sans confirmation dans le délai.
    internal static Task<bool> Request(Func<bool> disabled, Func<bool> request, Func<Action, IDisposable> watch, TimeSpan timeout)
    {
        if (disabled())
            return Task.FromResult(false);
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        IDisposable? subscription = null;
        try
        {
            subscription = watch(() => done.TrySetResult(true));
        }
        catch (Exception ex) { Store.Log("Verrouillage : confirmation de Windows indisponible : " + ex.Message); }
        if (!request() || subscription == null)
            done.TrySetResult(false);
        _ = Task.Delay(timeout).ContinueWith(_ => done.TrySetResult(false), TaskScheduler.Default);
        _ = done.Task.ContinueWith(_ => subscription?.Dispose(), TaskScheduler.Default);
        return done.Task;
    }

    static bool Disabled()
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\System");
            if (key?.GetValue("DisableLockWorkstation") is int value && value != 0)
                return true;
        }
        return false;
    }

    // Abonnement ponctuel, pris hors du thread appelant : retiré dès la réponse.
    static IDisposable OnSessionLock(Action locked)
    {
        SessionSwitchEventHandler handler = (_, e) =>
        {
            if (e.Reason == SessionSwitchReason.SessionLock)
                locked();
        };
        Task.Run(() => SystemEvents.SessionSwitch += handler).Wait();
        return new Subscription(handler);
    }

    sealed class Subscription(SessionSwitchEventHandler handler) : IDisposable
    {
        public void Dispose() => SystemEvents.SessionSwitch -= handler;
    }
}
