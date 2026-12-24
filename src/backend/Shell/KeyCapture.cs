// C# 12, fichier KeyCapture.cs, cible Windows 11 / .NET 8, capture des touches par le hook clavier existant (WindowsDockKey).
// Pourquoi : la fenêtre d'enregistrement du raccourci ne reçoit pas toujours le focus clavier (fenêtre outil, premier plan refusé par
// Windows) et QML ne voit jamais la touche Windows. Pendant la capture, le hook rapporte chaque touche (appui/relâchement) à l'interface.
// Ctrl, Alt et Maj sont rapportés mais PAS avalés : sans eux, Ctrl+Alt+Retour arrière (secours) ne pourrait plus atteindre Windows.
// Win et toutes les autres touches sont avalées (ni application, ni menu Démarrer). Ctrl+Alt+Retour arrière n'est jamais avalé et
// arrête la capture. Aucun minuteur au repos : le délai unique de 20 s n'existe que pendant la capture.
using System;
using System.Collections.Generic;
using System.Threading;

namespace PanneauxGlass;

internal sealed class KeyCapture
{
    internal static readonly KeyCapture Shared = new();
    internal const int TimeoutMs = 20000;
    readonly object gate = new();
    readonly HashSet<uint> down = new(), swallowed = new();
    Action<uint, bool>? report; Action? stopped; Timer? timer;
    int generation;
    volatile bool active;
    // Délai de la capture ; les tests le raccourcissent.
    internal int Timeout = TimeoutMs;
    internal bool Active => active;
    static bool Passive(uint vk) => vk is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;
    static bool IsCtrl(uint vk) => vk is 0x11 or 0xA2 or 0xA3;
    static bool IsAlt(uint vk) => vk is 0x12 or 0xA4 or 0xA5;
    // `onKey` reçoit (touche virtuelle, relâchement) sur le thread du hook ; `onStop` est levé si la capture se termine d'elle-même
    // (délai écoulé ou combinaison de secours), jamais sur un Stop() explicite.
    internal void Start(Action<uint, bool> onKey, Action onStop)
    {
        lock (gate)
        {
            timer?.Dispose();
            down.Clear();
            swallowed.Clear();
            report = onKey;
            stopped = onStop;
            active = true;
            int mine = ++generation;
            timer = new Timer(_ => End(mine), null, Timeout, System.Threading.Timeout.Infinite);
        }
    }
    internal void Stop()
    {
        lock (gate)
            Clear();
    }
    void Clear()
    {
        active = false;
        generation++;
        timer?.Dispose();
        timer = null;
        report = null;
        stopped = null;
        down.Clear();
    }
    void End(int mine)
    {
        Action? callback;
        lock (gate)
        {
            if (!active || mine != generation)
                return;
            callback = stopped;
            Clear();
        }
        try
        {
            callback?.Invoke();
        }
        catch { }
    }
    // Vrai si la touche doit être avalée. Appelé par le hook pour chaque touche.
    internal bool Feed(uint vk, bool up)
    {
        Action<uint, bool>? sink = null;
        bool rescue = false, swallow = false, notify = false;
        lock (gate)
        {
            if (up)
            {
                // Les relâchements des touches avalées restent avalés même après l'arrêt (pas de Win relâché seul = Démarrer).
                notify = down.Remove(vk) && active;
                swallow = swallowed.Remove(vk);
            }
            else if (active)
            {
                if (vk == 0x08 && HeldCtrl() && HeldAlt())
                    rescue = true;
                else if (down.Add(vk))
                {
                    notify = true;
                    if (!Passive(vk))
                        swallowed.Add(vk);
                    swallow = !Passive(vk);
                }
                else
                    swallow = !Passive(vk);
            }
            if (notify)
                sink = report;
        }
        if (rescue)
        {
            End(generation);
            return false;
        }
        sink?.Invoke(vk, up);
        return swallow;
    }
    bool HeldCtrl()
    {
        foreach (uint k in down)
            if (IsCtrl(k))
                return true;
        return false;
    }
    bool HeldAlt()
    {
        foreach (uint k in down)
            if (IsAlt(k))
                return true;
        return false;
    }
}
