// language: C# 12, file: AltTabHook.cs, target: Windows 11 / .NET 8, Alt+Tab de Winlestia sur le hook de WindowsDockKey
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace PanneauxGlass;

// Ce que le clavier envoie à la session (thread d'interface).
internal readonly record struct AltTabCommand(AltTabAction Action, bool Reverse = false, bool Sticky = false, long Foreground = 0);

// Vit sur le thread du hook de WindowsDockKey : aucun hook clavier propre. Au repos, seuls des abonnements WinEvent (premier plan,
// changement de bureau) tiennent à jour ce que le rappel clavier lit ; le minuteur n'existe que pendant une session.
internal sealed class AltTabHook
{
    delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    delegate void TimerProc(IntPtr hwnd, uint message, UIntPtr id, uint time);
    [DllImport("user32.dll")]
    static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid,
        uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern UIntPtr SetTimer(IntPtr hwnd, UIntPtr id, uint ms, TimerProc proc);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr hwnd, UIntPtr id);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfo
    {
        public uint Size; public Native.Rect Monitor, Work; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int read);

    const uint Foreground = 0x0003, DesktopSwitch = 0x0020;
    const uint WatchMs = 100;
    // Une fermeture demandée déplace le premier plan : le mode persistant ne doit pas s'en croire congédié.
    const long CloseGraceMs = 1500;

    readonly AltTabPolicy policy = new();
    readonly Func<bool> allowed;
    readonly Action<AltTabCommand> sink;
    readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    readonly WinEventProc onEvent;
    readonly TimerProc onTick;
    readonly List<long> recent = new();   // verrouillé : lu par le thread d'interface
    IntPtr foregroundHook, desktopHook;   // thread du hook
    UIntPtr timer;
    long startForeground;
    long closedAt;   // aussi écrit par le thread d'interface (fermeture à la souris) : accès Interlocked
    volatile bool elevated;
    volatile string monitor = "";
    readonly bool selfElevated = IsElevated((uint)Environment.ProcessId);

    internal AltTabHook(Func<bool> allowed, Action<AltTabCommand> sink)
    {
        this.allowed = allowed;
        this.sink = sink;
        onEvent = OnEvent;
        onTick = OnTick;
    }

    // Fenêtres par dernier premier plan, la plus récente d'abord.
    internal long[] Recent()
    {
        lock (recent)
            return recent.ToArray();
    }

    // Thread du hook (avant la boucle de messages / après).
    internal void Attach()
    {
        foregroundHook = SetWinEventHook(Foreground, Foreground, IntPtr.Zero, onEvent, 0, 0, 0);
        desktopHook = SetWinEventHook(DesktopSwitch, DesktopSwitch, IntPtr.Zero, onEvent, 0, 0, 0);
        Note(GetForegroundWindow());
    }
    internal void Detach()
    {
        StopWatch();
        if (foregroundHook != IntPtr.Zero)
            UnhookWinEvent(foregroundHook);
        if (desktopHook != IntPtr.Zero)
            UnhookWinEvent(desktopHook);
        foregroundHook = desktopHook = IntPtr.Zero;
        policy.Reset();
    }

    // Rappel clavier : aucune énumération ni attente. Retourne vrai si la touche est avalée.
    internal bool Feed(byte key, bool up, bool winHeld)
    {
        var result = policy.Feed(key, up, KeyDown, Allowed, winHeld);
        if (result.Action == AltTabAction.Start)
        {
            startForeground = GetForegroundWindow().ToInt64();
            Interlocked.Exchange(ref closedAt, 0);
            timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, WatchMs, onTick);
        }
        else if (result.Action == AltTabAction.Close)
            Closing();
        if (!policy.Active)
            StopWatch();
        if (result.Action != AltTabAction.None)
            Post(new(result.Action, result.Reverse, result.Sticky, startForeground));
        if (result.Dummy)
        {
            // Touche neutre, marquée injectée (donc ignorée ici) : relâcher Alt n'ouvrira pas de menu.
            keybd_event(0xE8, 0, 0, UIntPtr.Zero);
            keybd_event(0xE8, 0, 2, UIntPtr.Zero);
        }
        return result.Consume;
    }

    // Une fermeture va être demandée (Suppr ici, croix ou clic milieu depuis le thread d'interface).
    internal void Closing() => Interlocked.Exchange(ref closedAt, Environment.TickCount64);

    // Mode persistant : le premier plan a changé sans qu'une fermeture récente l'explique.
    internal static bool Dismisses(long closedAt, long now) => closedAt == 0 || now - closedAt >= CloseGraceMs;

    // Fin imposée depuis le thread du hook : la session est annulée.
    internal void Abort()
    {
        bool active = policy.Active;
        policy.Reset();
        StopWatch();
        if (active)
            Post(new(AltTabAction.Cancel));
    }
    // La session est terminée côté interface (clic, liste vidée) : le clavier est rendu.
    internal void End()
    {
        policy.End();
        StopWatch();
    }

    void Post(AltTabCommand command) => dispatcher.BeginInvoke(DispatcherPriority.Input, () => sink(command));
    bool Allowed() => !elevated && (monitor.Length == 0 || Array.IndexOf(FullscreenWatcher.Current, monitor) < 0) && allowed();
    static bool KeyDown(byte key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    void StopWatch()
    {
        if (timer != UIntPtr.Zero)
            KillTimer(IntPtr.Zero, timer);
        timer = UIntPtr.Zero;
    }
    // Seulement pendant une session : relâchement d'Alt perdu, ou mode persistant quitté par un autre chemin.
    void OnTick(IntPtr hwnd, uint message, UIntPtr id, uint time)
    {
        try
        {
            if (!policy.Sticky)
            {
                if (!KeyDown(0xA4) && !KeyDown(0xA5))
                    Abort();
                return;
            }
            long now = GetForegroundWindow().ToInt64();
            if (now != startForeground && now != 0)
            {
                if (Dismisses(Interlocked.Read(ref closedAt), Environment.TickCount64))
                    Abort();
                else
                    startForeground = now;
            }
        }
        catch (Exception ex) { Store.Log("Alt+Tab : " + ex.Message); }
    }

    void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (evt == DesktopSwitch)
                Abort();
            else
                Note(hwnd);
        }
        catch (Exception ex) { Store.Log("Alt+Tab : " + ex.Message); }
    }

    // Premier plan : élévation et moniteur mis en cache pour le rappel clavier, ordre de récence tenu à jour.
    void Note(IntPtr window)
    {
        if (window == IntPtr.Zero)
            return;
        GetWindowThreadProcessId(window, out uint pid);
        elevated = !selfElevated && IsElevated(pid);
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        monitor = GetMonitorInfoW(MonitorFromWindow(window, 2), ref info) ? info.Device : "";
        long root = GetAncestor(window, 3).ToInt64();   // GA_ROOTOWNER
        lock (recent)
        {
            recent.Remove(window.ToInt64());
            recent.Remove(root);
            recent.Insert(0, window.ToInt64());
            if (root != window.ToInt64() && root != 0)
                recent.Insert(1, root);
            if (recent.Count > 128)
                recent.RemoveRange(128, recent.Count - 128);
        }
    }

    // Processus illisible : tenu pour élevé (Windows garde alors la main).
    static bool IsElevated(uint pid)
    {
        IntPtr process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero)
            return true;
        try
        {
            if (!OpenProcessToken(process, 0x0008, out IntPtr token))
                return true;
            try
            {
                return GetTokenInformation(token, 20, out int value, 4, out _) && value != 0;   // TokenElevation
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }
}
