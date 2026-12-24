// language: C# 12, file: UiSilenceMonitor.cs, target: Windows 11 / .NET 8, interface figée sans être morte : décision pure
using System;

namespace PanneauxGlass;

internal enum UiVerdict
{
    None, Restore, Relaunch, Stop, Recovered
}

// Observé à chaque requête du pipe, et chaque seconde d'attente d'une requête. Le silence se compte en temps actif observé : un
// trou entre deux observations (veille, moteur suspendu ou en retard) ne compte pas, un verrouillage le remet à zéro.
internal sealed class UiSilenceMonitor
{
    internal const long SilenceMs = 20000, StartupMs = 60000, GraceMs = 10000, GapMs = 1500;
    internal const int MaxRelaunches = 3;
    long last, silent, count = -1;
    // armed : le thread d'interface a déjà traité une réponse ; avant cela le démarrage a droit à plus de temps.
    bool armed, restored;
    int relaunches;

    internal UiVerdict Observe(long? processed, long now, bool paused)
    {
        long gap = last == 0 ? 0 : now - last;
        last = now;
        bool alive = processed == null || processed != count;
        if (processed == null || (count >= 0 && processed != count))
            armed = true;
        count = processed ?? -1;
        if (alive)
        {
            silent = 0;
            if (!restored)
                return UiVerdict.None;
            restored = false;
            return UiVerdict.Recovered;
        }
        if (paused)
        {
            silent = 0;
            return UiVerdict.None;
        }
        if (gap <= GapMs)
            silent += gap;
        long limit = armed ? SilenceMs : StartupMs;
        if (!restored && silent >= limit)
        {
            restored = true;
            return UiVerdict.Restore;
        }
        if (restored && silent >= limit + GraceMs)
        {
            silent = 0;
            restored = false;
            // Au-delà du quota, l'interface figée est tout de même arrêtée (son dock couvrirait la barre Windows), sans relance.
            if (relaunches >= MaxRelaunches)
                return UiVerdict.Stop;
            relaunches++;
            return UiVerdict.Relaunch;
        }
        return UiVerdict.None;
    }

    // Tube coupé, même interface : ce qui a été rétabli le reste jusqu'à son prochain signe de vie.
    internal void Disconnected() => last = 0;

    // Nouveau processus d'interface ; le compte des relances, lui, reste.
    internal void Reset()
    {
        last = silent = 0;
        count = -1;
        armed = restored = false;
    }
}
