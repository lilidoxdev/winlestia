// language: C# 12, file: LockService.cs, target: Windows 11 / .NET 8, état de l'écran de verrouillage : verrou, essais, hook clavier,
// minuteur d'inactivité
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
namespace PanneauxGlass;

// Tout l'état est lu et écrit sur le thread du dispatcher ; seul le calcul de l'empreinte part en tâche de fond.
// Le verrouillage n'est jamais persisté (démarrage déverrouillé). Si son interface disparaît ou si le moteur s'arrête, la main
// passe au verrouillage de Windows : un incident ne rend jamais la session, et la connexion Windows reste toujours une issue.
internal sealed class LockService : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct LastInput
    {
        public uint Size, Time;
    }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);

    readonly Dispatcher dispatcher;
    readonly Action notify;
    readonly Func<bool> frontendReady, fullscreen;
    readonly LockAttempts attempts = new();
    readonly ILockKeys blocker;
    readonly Func<Task<bool>> windowsLock;
    readonly Func<long> idleMilliseconds;
    Task<bool>? handover; // demande à Windows en attente de confirmation
    long? handedOverAt; // Windows a pris la main : pas de verrouillage d'inactivité avant une saisie réelle
    readonly DispatcherTimer idleTimer, watchdog, retry;
    bool locked, busy, disposed, shown;
    int generation;
    string passwordResult = "";
    int passwordSeq;

    // `windowsLock` : vrai une fois Windows réellement verrouillé (voir WindowsLock). Injecté : les tests n'appellent jamais le vrai.
    internal LockService(Dispatcher dispatcher, Action notify, Func<bool> frontendReady, Func<bool> fullscreen,
        Func<Task<bool>> windowsLock, ILockKeys? keys = null, Func<long>? idle = null)
    {
        this.windowsLock = windowsLock;
        idleMilliseconds = idle ?? IdleMilliseconds;
        blocker = keys ?? new LockKeyBlocker();
        this.dispatcher = dispatcher;
        this.notify = notify;
        this.frontendReady = frontendReady;
        this.fullscreen = fullscreen;
        idleTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        idleTimer.Tick += (_, _) => IdleFired();
        watchdog = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
        watchdog.Tick += (_, _) => WatchdogFired();
        retry = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
        retry.Tick += (_, _) =>
        {
            retry.Stop();
            Notify();
        };
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        AppDomain.CurrentDomain.UnhandledException += OnCrash;
    }

    internal bool IsLocked => locked;
    static Preferences Prefs => Store.State;

    internal object Snapshot() => new
    {
        locked,
        failures = attempts.Failures,
        retryAfter = attempts.RetryAfter(DateTime.UtcNow),
        passwordResult,
        passwordSeq
    };

    internal object SettingsSnapshot() => new
    {
        enabled = Prefs.LockEnabled,
        hasPassword = LockRules.HasPassword(Prefs),
        idleSeconds = Prefs.LockIdleSeconds
    };

    void Notify()
    {
        if (!disposed)
            _ = dispatcher.BeginInvoke((Action)(() => { if (!disposed) notify(); }));
    }

    internal bool LockNow()
    {
        bool done = false;
        if (!locked && !busy && Prefs.LockEnabled && LockRules.HasPassword(Prefs) && frontendReady())
        {
            generation++;
            locked = true;
            shown = false;
            done = true;
            attempts.Reset();
            idleTimer.Stop();
            blocker.Start();
            watchdog.Interval = TimeSpan.FromSeconds(LockRules.WatchdogSeconds);
            watchdog.Start();
        }
        Notify();
        return done;
    }

    // Le client confirme que sa fenêtre de verrouillage est visible ; hors verrouillage, sans effet.
    internal void Shown()
    {
        if (!locked)
            return;
        shown = true;
        watchdog.Stop();
        blocker.Start(); // retiré par ClientLost, remis quand l'interface relancée réaffiche le verrou
    }

    void WatchdogFired()
    {
        watchdog.Stop();
        if (!disposed && LockRules.WatchdogShouldRelease(locked, shown))
        {
            Store.Log("Verrouillage : fenêtre non confirmée, verrouillage de Windows.");
            ClientLost();
        }
    }

    // Une seule échéance à usage unique à la fin du délai d'attente : l'évènement « lock » invite le client à relire l'état.
    void ArmRetry()
    {
        retry.Stop();
        int seconds = attempts.RetryAfter(DateTime.UtcNow);
        if (seconds > 0)
        {
            retry.Interval = TimeSpan.FromSeconds(seconds);
            retry.Start();
        }
    }

    void StopTimers()
    {
        watchdog.Stop();
        retry.Stop();
    }

    // Levée du verrou sans condition (secours, données illisibles, relais pris par Windows). Retire toujours le hook.
    internal void Release(bool announce)
    {
        bool was = locked;
        generation++;
        locked = false;
        busy = false;
        StopTimers();
        attempts.Reset();
        blocker.Stop();
        if (was)
            Rearm();
        if (announce && was)
            Notify();
    }

    internal void Unlock(string password)
    {
        if (!locked || busy)
        {
            Notify();
            return;
        }
        if (attempts.RetryAfter(DateTime.UtcNow) > 0)
        {
            Notify();
            return;
        }
        string hash = Prefs.LockHash, salt = Prefs.LockSalt;
        int iterations = Prefs.LockIterations;
        if (!LockSecret.IsUsable(hash, salt, iterations))
        {
            Store.Log("Verrouillage : données de mot de passe absentes ou illisibles, déverrouillage.");
            Release(true);
            return;
        }
        busy = true;
        int captured = generation;
        _ = Task.Run(() => LockSecret.Verify(password, hash, salt, iterations)).ContinueWith(t =>
        {
            bool ok = t.Status == TaskStatus.RanToCompletion && t.Result;
            _ = dispatcher.BeginInvoke((Action)(() =>
            {
                if (disposed || !busy || !LockRules.IsCurrent(captured, generation))
                    return;
                busy = false;
                if (!locked)
                    return;
                if (ok)
                    Release(false);
                else
                {
                    attempts.Fail(DateTime.UtcNow);
                    ArmRetry();
                }
                Notify();
            }));
        }, TaskScheduler.Default);
    }

    internal void SetPassword(string current, string password)
    {
        passwordSeq++;
        if (locked || busy)
        {
            passwordResult = "";
            Notify();
            return;
        }
        busy = true;
        var prefs = Prefs;
        _ = Task.Run(() =>
        {
            // Travail sur une copie des seules données utiles : les préférences ne sont modifiées que sur le thread du dispatcher.
            var scratch = new Preferences { LockHash = prefs.LockHash, LockSalt = prefs.LockSalt, LockIterations = prefs.LockIterations };
            string result = LockRules.SetPassword(scratch, current, password);
            return (result, scratch.LockHash, scratch.LockSalt, scratch.LockIterations);
        }).ContinueWith(t =>
        {
            _ = dispatcher.BeginInvoke((Action)(() =>
            {
                if (disposed)
                    return;
                busy = false;
                if (t.Status != TaskStatus.RanToCompletion)
                    passwordResult = "invalid";
                else
                {
                    var (result, hash, salt, iterations) = t.Result;
                    passwordResult = result;
                    if (result == "ok")
                    {
                        Prefs.LockHash = hash;
                        Prefs.LockSalt = salt;
                        Prefs.LockIterations = iterations;
                        Store.Save();
                    }
                }
                Rearm();
                Notify();
            }));
        }, TaskScheduler.Default);
    }

    internal void ApplySettings(bool? enabled, int? idleSeconds)
    {
        if (!locked)
        {
            LockRules.ApplySettings(Prefs, enabled, idleSeconds);
            Store.Save();
            Rearm();
        }
        Notify();
    }

    // Un seul minuteur à usage unique, armé pour le temps restant avant le seuil ; aucun minuteur si l'auto-verrouillage est inactif.
    internal void Rearm()
    {
        idleTimer.Stop();
        if (disposed)
            return;
        long idle = idleMilliseconds();
        // Sans saisie depuis le relais, le délai repart de zéro au lieu de reverrouiller Windows aussitôt.
        if (handedOverAt is long at)
        {
            if (idle < Environment.TickCount64 - at)
                handedOverAt = null;
            else
                idle = 0;
        }
        var step = LockRules.NextIdle(Prefs.LockEnabled, LockRules.HasPassword(Prefs), Prefs.LockIdleSeconds, locked, idle,
            fullscreen());
        int? next = step.DelayMs;
        if (step.Lock && !LockNow())
            next = LockRules.FullscreenRetryMs;
        if (next is int delay)
        {
            idleTimer.Interval = TimeSpan.FromMilliseconds(delay);
            idleTimer.Start();
        }
    }

    void IdleFired()
    {
        idleTimer.Stop();
        Rearm();
    }

    static long IdleMilliseconds()
    {
        var info = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref info) ? (uint)(Environment.TickCount - (int)info.Time) : 0;
    }

    // Interface disparue ou fenêtre jamais affichée. On reste verrouillé, sans hook pour ne pas priver de ses touches un bureau
    // sans fenêtre, jusqu'à la confirmation de Windows ; s'il refuse, l'interface relancée réaffichera le verrou.
    internal void ClientLost()
    {
        if (!locked)
            return;
        shown = false;
        watchdog.Stop();
        blocker.Stop();
        if (handover != null)
            return;
        var request = handover = HandOver();
        int captured = generation;
        void Done()
        {
            handover = null;
            if (disposed || !locked || !LockRules.IsCurrent(captured, generation))
                return;
            if (request.Result)
            {
                handedOverAt = Environment.TickCount64;
                Release(true);
            }
            else
                Store.Log("Verrouillage : Windows n'a pas confirmé, le verrou reste.");
        }
        if (request.IsCompleted)
            Done();
        else
            _ = request.ContinueWith(_ => dispatcher.BeginInvoke((Action)Done), TaskScheduler.Default);
    }

    // Raccourci de secours : demande le verrouillage de Windows sans l'attendre, puis lève toujours ce verrou.
    internal void Rescue()
    {
        if (!locked)
            return;
        _ = HandOver();
        Release(true);
    }

    Task<bool> HandOver()
    {
        try
        {
            return windowsLock();
        }
        catch (Exception ex)
        {
            Store.Log("Verrouillage : verrouillage de Windows impossible : " + ex.Message);
            return Task.FromResult(false);
        }
    }

    // Arrêt du moteur alors que la session est verrouillée : l'interface meurt avec lui, Windows doit verrouiller avant.
    void HandOverOnExit()
    {
        if (locked && Confirmed(handover ??= HandOver()))
            locked = false; // une seule demande, même si plusieurs chemins d'arrêt se suivent
        blocker.Stop();
    }

    // Attente bornée. La confirmation peut passer par la file de ce thread : elle continue d'être pompée pendant l'attente.
    bool Confirmed(Task<bool> request)
    {
        try
        {
            if (!request.IsCompleted && dispatcher.CheckAccess() && !dispatcher.HasShutdownStarted)
            {
                var frame = new DispatcherFrame();
                _ = Task.WhenAny(request, Task.Delay(ExitWait)).ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
                Dispatcher.PushFrame(frame);
            }
            return request.Wait(ExitWait) && request.Result;
        }
        catch (Exception ex)
        {
            Store.Log("Verrouillage : attente du verrouillage de Windows impossible : " + ex.Message);
            return false;
        }
    }

    static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(4);

    void OnProcessExit(object? sender, EventArgs e) => HandOverOnExit();
    void OnCrash(object sender, UnhandledExceptionEventArgs e) => HandOverOnExit();

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        AppDomain.CurrentDomain.UnhandledException -= OnCrash;
        idleTimer.Stop();
        StopTimers();
        generation++;
        HandOverOnExit();
        locked = false;
        blocker.Dispose();
    }
}
