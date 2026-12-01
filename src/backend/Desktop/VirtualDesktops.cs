// C# 12 / VirtualDesktops.cs / Windows 11. Prise en charge de l'indicateur de bureaux virtuels SANS aucune interface COM non documentée.
// Lecture : registre HKCU uniquement (VirtualDesktopIDs, CurrentVirtualDesktop - clé par session d'abord, clé générale en repli,
// Desktops\{GUID}\Name facultatif). Changements : pas de notification du registre (Windows 11 ne signale pas RegNotifyChangeKeyValue pour
// ces écritures) : des hooks WinEvent hors contexte (premier plan, cloak/uncloak) sur un thread dédié à boucle de messages relisent le
// registre 150 ms et 900 ms après le dernier événement. Au repos le thread reste bloqué dans GetMessage : ni minuteur, ni sondage, ni
// réveil. Stop() poste WM_QUIT et le joint. Bascule : seulement sur geste de l'utilisateur ; Win+Ctrl+Gauche/Droite via SendInput,
// répété selon l'écart entre le bureau courant et la cible. Les modificateurs sont toujours relâchés.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace PanneauxGlass;

internal static class VirtualDesktops
{
    internal sealed record Snapshot(int Count, int Current, string[] Names, Guid DesktopId = default);
    const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer";
    const string General = Explorer + @"\VirtualDesktops";
    static readonly object gate = new();
    // Sérialise les gestes de l'utilisateur (bascule / création / fermeture) pour que deux actions rapides ne s'entremêlent jamais.
    // Distinct de gate : Refresh doit rester possible pendant que Close attend.
    static readonly object actionGate = new();
    static volatile Snapshot snapshot = new(0, 0, Array.Empty<string>());
    internal static Snapshot Current => snapshot;
    // Levé sur le thread du watcher seulement quand l'instantané change ; les abonnés ne doivent pas lever d'exception (avalée).
    internal static event Action? Changed;

    static Thread? worker;
    static uint workerId;
    static WinEventProc? proc;   // statique : le GC ne doit jamais collecter le délégué du hook

    internal static void Start()
    {
        var ready = new ManualResetEventSlim(false);
        lock (gate)
        {
            if (worker != null)
                return;
            worker = new Thread(() => Run(ready)) { IsBackground = true, Name = "VirtualDesktopsWatcher" };
            worker.Start();
        }
        ready.Wait(2000);
    }

    internal static void Stop()
    {
        Thread? t;
        uint id;
        lock (gate)
        {
            t = worker;
            id = workerId;
            worker = null;
            workerId = 0;
        }
        if (t == null)
            return;
        try
        {
            if (id != 0)
                PostThreadMessageW(id, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            t.Join(2000);
        }
        catch (Exception)
        {
            // Arrêt au mieux : le fil a pu se terminer seul.
        }
    }

    static string SessionRoot => Explorer + @"\SessionInfo\" + Process.GetCurrentProcess().SessionId;
    static string SessionKey => SessionRoot + @"\VirtualDesktops";

    // État du thread de hook (touché uniquement par le thread du watcher : les callbacks WinEvent s'exécutent dans son
    // DispatchMessage).
    [ThreadStatic] static long lastEventTick;
    [ThreadStatic] static int step;   // 0 repos, 1 attente de la relecture à 150 ms, 2 attente de la relecture à 900 ms
    // un minuteur de thread (sans hwnd) reçoit son id de Windows : l'id demandé ne sert qu'à choisir un minuteur existant à remplacer
    [ThreadStatic] static uint timerId;

    static void Arm(uint ms)
    {
        var id = SetTimer(IntPtr.Zero, timerId, ms, IntPtr.Zero);
        if (id != UIntPtr.Zero)
            timerId = (uint)id;
    }
    static void Disarm()
    {
        if (timerId != 0)
            KillTimer(IntPtr.Zero, timerId);
        timerId = 0;
    }

    static void Run(ManualResetEventSlim ready)
    {
        PeekMessageW(out MSG m, IntPtr.Zero, 0, 0, 0);   // crée la file de messages de ce thread avant que Stop puisse y poster
        IntPtr hFg = IntPtr.Zero, hCloak = IntPtr.Zero;
        try
        {
            lock (gate)
            {
                if (worker == null)
                    return;
                workerId = GetCurrentThreadId();
            }   // Stop déjà exécuté : on part
            proc = OnEvent;
            hFg = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, proc, 0, 0,
                WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            hCloak = SetWinEventHook(EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED, IntPtr.Zero, proc, 0, 0,
                WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            ready.Set();
            Refresh();
            while (GetMessageW(out m, IntPtr.Zero, 0, 0) > 0)
            {
                if (m.hwnd == IntPtr.Zero && m.message == WM_TIMER && timerId != 0 && (uint)m.wParam == timerId)
                {
                    OnTimer();
                    continue;
                }
                TranslateMessage(ref m);
                DispatchMessageW(ref m);
            }
        }
        catch (Exception)
        {
            // Fil de messages : l'arrêt est géré par le finally, rien d'autre à rapporter.
        }
        finally
        {
            Disarm();
            if (hFg != IntPtr.Zero)
                UnhookWinEvent(hFg);
            if (hCloak != IntPtr.Zero)
                UnhookWinEvent(hCloak);
            ready.Set();
        }
    }

    static void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (evt != EVENT_SYSTEM_FOREGROUND && (idObject != OBJID_WINDOW || idChild != 0))
            return;
        lastEventTick = Environment.TickCount64;
        step = 1;
        Arm(150);   // passer l'id vivant remplace le minuteur en attente
    }

    static void OnTimer()
    {
        if (step == 0)
        {
            Disarm();
            return;
        }
        Refresh();
        if (step == 1)
        {
            step = 2;
            long left = lastEventTick + 900 - Environment.TickCount64;
            Arm((uint)Math.Max(left, 10));
        }
        else
        {
            step = 0;
            Disarm();
        }   // de nouveau inactif : rien d'armé
    }

    static void Refresh()
    {
        lock (gate)
        // le thread de surveillance et l'appelant de SwitchTo arrivent ici tous deux : une lecture lente ne doit pas écraser une plus
        // récente
        {
            Snapshot next;
            try
            {
                next = Read();
            }
            catch { next = new Snapshot(0, 0, Array.Empty<string>()); }
            var old = snapshot;
            if (old.Count == next.Count && old.Current == next.Current && old.DesktopId == next.DesktopId && old.Names.SequenceEqual(next.Names))
                return;
            snapshot = next;
        }
        try
        {
            Changed?.Invoke();
        }
        catch (Exception)
        {
            // Un abonné défaillant ne doit pas arrêter la veille des bureaux.
        }
    }

    internal static Snapshot Read()
    {
        using var general = Registry.CurrentUser.OpenSubKey(General, false);
        if (general == null)
            return new Snapshot(0, 0, Array.Empty<string>());
        var ids = ParseIds(general.GetValue("VirtualDesktopIDs") as byte[]);
        byte[]? cur = null;
        using (var session = Registry.CurrentUser.OpenSubKey(SessionKey, false))
            cur = session?.GetValue("CurrentVirtualDesktop") as byte[];
        cur ??= general.GetValue("CurrentVirtualDesktop") as byte[];
        int index = ResolveCurrentIndex(ids, cur, snapshot.Count, snapshot.Current);
        Guid desktopId = ResolveCurrentDesktopId(ids, cur, snapshot.Count, snapshot.DesktopId);
        var names = new string[ids.Count];
        for (int i = 0; i < ids.Count; i++)
        {
            try
            {
                using var d = general.OpenSubKey(@"Desktops\{" + new Guid(ids[i]).ToString().ToUpperInvariant() + "}", false);
                names[i] = (d?.GetValue("Name") as string) ?? "";
            }
            catch { names[i] = ""; }
        }
        return new Snapshot(ids.Count, index, names, desktopId);
    }

    internal static int ResolveCurrentIndex(
        IReadOnlyList<byte[]> ids, byte[]? currentId, int previousCount, int previousIndex)
    {
        if (ids.Count == 0)
            return 0;
        if (currentId is { Length: 16 })
        {
            for (int i = 0; i < ids.Count; i++)
                if (ids[i].AsSpan().SequenceEqual(currentId))
                    return i;
        }
        return previousCount == ids.Count && previousIndex >= 0 && previousIndex < ids.Count ? previousIndex : 0;
    }

    internal static Guid ResolveCurrentDesktopId(
        IReadOnlyList<byte[]> ids, byte[]? currentId, int previousCount, Guid previousDesktopId)
    {
        if (ids.Count == 0)
            return Guid.Empty;
        if (currentId is { Length: 16 })
            for (int i = 0; i < ids.Count; i++)
                if (ids[i].AsSpan().SequenceEqual(currentId))
                    return new Guid(currentId);
        return previousCount == ids.Count && previousDesktopId != Guid.Empty
            ? previousDesktopId
            : new Guid(ids[ResolveCurrentIndex(ids, currentId, previousCount, 0)]);
    }

    internal static List<byte[]> ParseIds(byte[]? data)
    {
        var list = new List<byte[]>();
        if (data == null)
            return list;
        for (int o = 0; o + 16 <= data.Length; o += 16)
            list.Add(data.AsSpan(o, 16).ToArray());
        return list;
    }

    // ---- switching ----
    const ushort VkLWin = 0x5B, VkControl = 0x11, VkLeft = 0x25, VkRight = 0x27, VkD = 0x44, VkF4 = 0x73;
    internal readonly record struct Key(ushort Vk, bool Up);

    // Plan pur, testé sans rien envoyer : modificateurs enfoncés, un appui de flèche par pas, modificateurs relâchés (toujours en
    // dernier).
    internal static List<Key> PlanKeys(int current, int target, int count)
    {
        var keys = new List<Key>();
        if (count < 2 || current < 0 || current >= count)
            return keys;
        target = Math.Clamp(target, 0, count - 1);
        int steps = target - current;
        if (steps == 0)
            return keys;
        ushort arrow = steps > 0 ? VkRight : VkLeft;
        keys.Add(new Key(VkLWin, false));
        keys.Add(new Key(VkControl, false));
        for (int i = 0; i < Math.Abs(steps); i++)
        {
            keys.Add(new Key(arrow, false));
            keys.Add(new Key(arrow, true));
        }
        keys.Add(new Key(VkControl, true));
        keys.Add(new Key(VkLWin, true));
        return keys;
    }

    // Point d'entrée du geste utilisateur. relative != 0 signifie molette (suivant/précédent), sinon index cible absolu.
    internal static bool SwitchTo(int target, int relative = 0)
    {
        lock (actionGate)
            return SwitchCore(target, relative);
    }

    static bool SwitchCore(int target, int relative)
    {
        Refresh();   // un geste peut précéder l'anti-rebond en attente : ne jamais agir sur un instantané périmé
        var s = snapshot;
        if (s.Count < 2)
            return false;
        int dest = relative != 0 ? Math.Clamp(s.Current + relative, 0, s.Count - 1) : target;
        return Send(PlanKeys(s.Current, dest, s.Count));
    }

    // Nouveau bureau : Win+Ctrl+D (Windows le crée et y bascule). Plan pur, même ordre de relâchement que PlanKeys.
    internal static List<Key> PlanNew() => new() { new Key(VkLWin, false), new Key(VkControl, false), new Key(VkD, false), new Key(VkD,
        true), new Key(VkControl, true), new Key(VkLWin, true) };

    // Point d'entrée du geste de l'utilisateur (le « + » du dock).
    internal static bool CreateNew()
    {
        lock (actionGate)
        {
            Refresh();
            bool ok = Send(PlanNew());
            Refresh();
            return ok;
        }
    }

    // Ferme le bureau courant : Win+Ctrl+F4 (les fenêtres passent au bureau voisin). Même ordre de relâchement que PlanNew.
    internal static List<Key> PlanClose() => new() { new Key(VkLWin, false), new Key(VkControl, false), new Key(VkF4, false), new Key(VkF4,
        true), new Key(VkControl, true), new Key(VkLWin, true) };

    // Bureau où revenir après la fermeture de `closed` pendant que l'utilisateur était sur `origin` ; -1 = rien à restaurer
    // (l'utilisateur était sur le bureau fermé).
    internal static int ReturnIndex(int origin, int closed) => origin == closed ? -1 : origin > closed ? origin - 1 : origin;

    const int SwitchTimeoutMs = 1500, CloseTimeoutMs = 1500, SettleMs = 120, StepMs = 30;

    static Snapshot? TryRead()
    {
        try
        {
            return Read();
        }
        catch { return null; }
    }

    // Attente bornée sur le registre (geste de l'utilisateur uniquement, jamais au repos).
    static bool WaitFor(Func<Snapshot, bool> ok, int timeoutMs)
    {
        long end = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            var r = TryRead();
            if (r != null && ok(r))
                return true;
            if (Environment.TickCount64 >= end)
                return false;
            Thread.Sleep(StepMs);
        }
    }

    // Point d'entrée du geste de l'utilisateur (clic droit sur un point, index base 0). Sécurité : la combinaison de touches n'est
    // envoyée que lorsque le registre montre
    // la cible comme bureau courant avec le nombre attendu ; sinon rien n'est fermé et l'utilisateur est ramené où il était.
    internal static bool Close(int index)
    {
        lock (actionGate)
        {
            Refresh();
            var s = snapshot;
            if (s.Count <= 1 || index < 0 || index >= s.Count)
                return false;
            int origin = s.Current, count = s.Count;
            if (index != origin)
            {
                if (!SwitchCore(index, 0))
                    return false;
                if (!WaitFor(r => r.Count == count && r.Current == index, SwitchTimeoutMs))
                {
                    SwitchCore(origin, 0);
                    return false;
                }
                Thread.Sleep(SettleMs);
            }
            var now = TryRead();   // dernier contrôle juste avant l'accord destructif
            if (now == null || now.Count != count || now.Current != index)
            {
                if (index != origin)
                    SwitchCore(origin, 0);
                return false;
            }
            bool ok = Send(PlanClose());
            if (!ok)
            {
                if (index != origin)
                    SwitchCore(origin, 0);
                Refresh();
                return false;
            }
            WaitFor(r => r.Count == count - 1, CloseTimeoutMs);
            Refresh();
            int back = ReturnIndex(origin, index);
            if (ok && back >= 0 && snapshot.Count > back && snapshot.Current != back)
                SwitchCore(back, 0);
            Refresh();
            return ok;
        }
    }

    static bool Send(List<Key> keys)
    {
        if (keys.Count == 0)
            return false;
        bool ok = true;
        try
        {
            foreach (var k in keys)
            {
                if (!SendKey(k.Vk, k.Up))
                {
                    ok = false;
                    break;
                }
            }
        }
        catch { ok = false; }
        finally { ReleaseModifiers(); }
        return ok;
    }

    static bool IsExtended(ushort vk) => vk is VkLeft or VkRight or VkLWin;

    static bool SendKey(ushort vk, bool up)
    {
        var input = new INPUT
        {
            type = 1,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    dwFlags = (up ? 2u : 0u) | (IsExtended(vk)
            ? 1u : 0u)
                }
            }
        };
        return SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) == 1;
    }

    static void ReleaseModifiers()
    {
        foreach (ushort vk in new[] { VkControl, VkLWin })
        {
            try
            {
                SendKey(vk, true);
            }
            catch (Exception)
            {
                // Relâchement de touche au mieux : la touche peut déjà être relâchée.
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT
    {
        public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT
    {
        public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo;
    }
    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct INPUT
    {
        public uint type; public InputUnion U;
    }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_OBJECT_CLOAKED = 0x8017, EVENT_OBJECT_UNCLOAKED = 0x8018, WINEVENT_OUTOFCONTEXT = 0,
        WINEVENT_SKIPOWNPROCESS = 2, WM_QUIT = 0x12, WM_TIMER = 0x113;
    const int OBJID_WINDOW = 0;
    delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [StructLayout(LayoutKind.Sequential)]
    struct MSG
    {
        public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int ptX, ptY, lPrivate;
    }
    [DllImport("user32.dll")]
    static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid,
        uint thread,
        uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern int GetMessageW(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PeekMessageW(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref MSG m);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint tid, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern UIntPtr SetTimer(IntPtr h, uint id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr h, uint id);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
