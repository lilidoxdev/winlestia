// language: C# 12, file: WindowsClockService.cs, target: Windows 11 / .NET 8, réglage de l'heure demandé par le panneau du dock
// Sans élévation : convertit la saisie puis lance une commande de Windows avec « runas » (une invite UAC par demande, rien de permanent).
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace PanneauxGlass;

// launch (fichier, arguments, fenêtre propriétaire), read et utcNow sont remplaçables par les tests.
internal sealed class WindowsClockService(Action changed, Func<string, string, IntPtr, int?>? launch = null,
    Func<ClockState>? read = null, Func<DateTime>? utcNow = null)
{
    // Attente bornée : « busy » ne peut jamais rester coincé.
    const int WaitMs = 300_000;
    // Écart admis à la relecture de l'heure posée.
    static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(10);
    readonly Func<string, string, IntPtr, int?> launch = launch ?? RunElevated;
    readonly Func<ClockState> read = read ?? WindowsClockElevated.Read;
    readonly Func<DateTime> utcNow = utcNow ?? (() => DateTime.UtcNow);
    readonly object gate = new();
    bool auto;
    string result = "";
    int code, seq, busy, launches;

    // Dernier état connu (aucune lecture ici) ; « seq » avance à chaque demande terminée, même avec la même issue.
    internal object Snapshot()
    {
        lock (gate)
            return new
            {
                auto,
                busy = Volatile.Read(ref busy) == 1,
                result,
                code,
                seq
            };
    }

    // À la demande (ouverture du panneau), jamais périodiquement.
    internal void Refresh() => Task.Run(() =>
    {
        ReadAuto();
        changed();
    });

    void ReadAuto()
    {
        try
        {
            bool value = read().Auto;
            lock (gate)
                auto = value;
        }
        catch (Exception ex) { Store.Log("Heure: lecture impossible : " + ex.Message); }
    }

    // keepOffset : heure non retouchée ; si elle existe deux fois, on reste dans le décalage en cours.
    internal void Set(DateTime local, bool keepOffset)
    {
        TimeZoneInfo.ClearCachedData();
        var zone = TimeZoneInfo.Local;
        TimeSpan? current = keepOffset ? zone.GetUtcOffset(DateTime.UtcNow) : null;
        long ticks = WindowsClockRules.ToUtc(local, zone, current).Ticks, stamp = Stopwatch.GetTimestamp();
        // La date locale peut être dans les bornes et son équivalent UTC en dehors.
        if (!WindowsClockRules.InRange(ticks))
        {
            Refuse();
            return;
        }
        Launch("heure", () => WindowsClockElevated.SetTime(ticks, stamp, read().Auto),
            () => (utcNow() - new DateTime(ticks, DateTimeKind.Utc) - Stopwatch.GetElapsedTime(stamp)).Duration() <= Tolerance);
    }

    // Déjà dans l'état demandé : ni commande ni invite.
    internal void SetAuto(bool on) => Launch("heure automatique", () =>
    {
        var state = read();
        return state.Auto == on ? null : WindowsClockElevated.SetAuto(on, WindowsClockRules.TypeToWrite(state.Type) != null,
            WindowsClockRules.StartArgument(state.Start, state.Delayed));
    }, () => read().Auto == on);

    // Toute demande écartée reçoit une réponse, sinon le panneau resterait en attente.
    internal void Refuse()
    {
        Finish(WindowsClockRules.Refused);
        changed();
    }

    void Finish(int exit)
    {
        lock (gate)
        {
            result = WindowsClockRules.ResultFor(exit);
            code = exit;
            seq++;
        }
    }

    static int? RunElevated(string file, string arguments, IntPtr owner)
    {
        try
        {
            return Announce(UserAppLauncher.RunElevated(file, arguments, owner, WaitMs));
        }
        catch (ElevationPendingException ex)
        {
            throw new ElevationPendingException(ex.Ended.ContinueWith(t => Announce(t.Result), TaskScheduler.Default));
        }
    }

    static int? Announce(int? exit)
    {
        if (exit == WindowsClockRules.Ok)
            WindowsClockElevated.Broadcast();
        return exit;
    }

    // Hors du fil du pont ; un seul lancement à la fois. « command » rend null s'il n'y a rien à faire.
    void Launch(string label, Func<string?> command, Func<bool> applied)
    {
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            return; // la demande en cours fera avancer « seq »
        // Relevée dès l'action : fenêtre propriétaire de l'invite, sinon Windows peut la laisser clignoter dans la barre des tâches.
        IntPtr owner = Native.GetForegroundWindow();
        // Fil STA dédié, comme l'exige ShellExecuteEx.
        int mine = Interlocked.Increment(ref launches);
        var thread = new Thread(() =>
        {
            int exit = -1;
            Task<int?>? late = null;
            try
            {
                if (command() is not string arguments)
                    exit = WindowsClockRules.Ok;
                else
                {
                    exit = launch(WindowsClockElevated.PowerShellPath, arguments, owner) ?? -1;
                    if (exit == WindowsClockRules.Ok && !applied())
                        exit = WindowsClockRules.NotApplied;
                }
                Store.Log("Heure: « " + label + " » terminé, code " + exit);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == WindowsClockRules.Declined)
            {
                exit = ex.NativeErrorCode;
                Store.Log("Heure: autorisation refusée (Win32 1223)");
            }
            catch (ElevationPendingException ex)
            {
                exit = WindowsClockRules.Pending;
                late = ex.Ended;
                Store.Log("Heure: « " + label + " » sans réponse, résultat inconnu");
            }
            catch (Exception ex) { Store.Log("Heure: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8") + " : " + ex.Message); }
            try
            {
                ReadAuto();
                Finish(exit);
            }
            finally
            {
                Volatile.Write(ref busy, 0);
                changed();
            }
            // Une relecture à la fin réelle ; une demande plus récente garde sa propre réponse.
            late?.ContinueWith(t =>
            {
                try
                {
                    ReadAuto();
                    if (Volatile.Read(ref launches) == mine)
                    {
                        int end = t.Result ?? -1;
                        Finish(end == WindowsClockRules.Ok && !applied() ? WindowsClockRules.NotApplied : end);
                    }
                    changed();
                }
                catch (Exception ex) { Store.Log("Heure: relecture impossible : " + ex.Message); }
            }, TaskScheduler.Default);
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        changed();
    }
}
