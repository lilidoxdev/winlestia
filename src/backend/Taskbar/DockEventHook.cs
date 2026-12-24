// language: C# 12, file: DockEventHook.cs, target: Windows 11 / .NET 8. Remplace le sondage du dock par des événements : SetWinEventHook
// (OUTOFCONTEXT | SKIPOWNPROCESS) sur le thread UI (sa boucle de messages WPF), échéance unique regroupant les rafales, et fenêtre cachée
// recevant HSHELL_FLASH (attention). Porte aussi le menu système natif d'une fenêtre (Maj + clic droit).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace PanneauxGlass;

internal sealed class DockEventHook : IDisposable
{
    const uint WineventOutOfContext = 0, HshellFlash = 0x8006, HshellActivated = 4, HshellRudeActivated = 0x8004;
    [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool DeregisterShellHookWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetSystemMenu(IntPtr window, bool revert);
    [DllImport("user32.dll")] static extern bool EnableMenuItem(IntPtr menu, uint item, uint flags);
    [DllImport("user32.dll")] static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr owner, IntPtr parameters);
    [DllImport("user32.dll")] static extern uint GetMenuState(IntPtr menu, uint item, uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr window, uint message, IntPtr wp, IntPtr lp);

    readonly Action changed;
    readonly Func<bool> wanted;
    readonly Func<uint, bool> isOwnPid;
    readonly Action<uint>? menuEvent;
    readonly Action<IntPtr>? shown;
    readonly TaskbarNative.WinEvent callback;   // champ : le délégué doit rester vivant tant que les hooks existent
    readonly List<IntPtr> hooks = new();
    readonly DispatcherTimer timer;
    readonly HashSet<long> flashing = new();
    HwndSource? source, menuOwner;
    long lastApp;
    uint shellMessage;
    DateTime? due;
    bool disposed;

    // Vrai si les hooks sont posés : le sondage périodique peut alors s'arrêter.
    internal bool Active => hooks.Count > 0 && !disposed;

    // Dernière fenêtre d'application (hors shell) passée au premier plan ; 0 tant qu'aucun événement n'est reçu.
    internal long LastApp => System.Threading.Volatile.Read(ref lastApp);

    // wanted : le dock veut des rafraîchissements (sinon aucun minuteur : l'événement marque seulement l'état périmé).
    internal DockEventHook(Dispatcher dispatcher, Action changed, Func<bool> wanted, Func<uint, bool> isOwnPid,
        Action<uint>? menuEvent = null,
        Action<IntPtr>? shown = null)
    {
        this.menuEvent = menuEvent;
        this.shown = shown;
        this.changed = changed;
        this.wanted = wanted;
        this.isOwnPid = isOwnPid;
        callback = OnEvent;
        timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            due = null;
            if (!disposed)
                changed();
        };
        try
        {
            // Menu système et attention : fenêtre cachée (mêmes styles que les marges du cadre).
            source = new HwndSource(new HwndSourceParameters("Panneaux · pastille")
            {
                WindowStyle = unchecked((int)0x80000000),
                ExtendedWindowStyle = 0x08000080,
                Width = 1,
                Height = 1
            });
            shellMessage = TaskbarNative.RegisterWindowMessage("SHELLHOOK");
            source.AddHook(Hook);
            if (!RegisterShellHookWindow(source.Handle))
                shellMessage = 0;
        }
        catch (Exception) { shellMessage = 0; }
        // Les plages sont posées une à une ; si l'une échoue, tout est retiré et l'appelant garde le sondage.
        (uint, uint)[] ranges = { (DockRules.EventForeground, DockRules.EventForeground),
            (DockRules.EventMenuStart, DockRules.EventMenuEnd),
            (DockRules.EventMinimizeStart, DockRules.EventMinimizeEnd),
            (DockRules.EventCreate, DockRules.EventHide), (DockRules.EventNameChange, DockRules.EventNameChange),
            (DockRules.EventCloaked, DockRules.EventUncloaked) };
        foreach (var (first, last) in ranges)
        {
            IntPtr hook = TaskbarNative.SetWinEventHook(first, last, IntPtr.Zero, callback, 0, 0, WineventOutOfContext);
            if (hook == IntPtr.Zero)
            {
                Unhook();
                break;
            }
            hooks.Add(hook);
        }
        IntPtr current = Native.GetForegroundWindow();
        GetWindowThreadProcessId(current, out uint currentPid);
        lastApp = DockRules.TrackForeground(0, current.ToInt64(), isOwnPid(currentPid));
    }

    void OnEvent(IntPtr hook, uint kind, IntPtr window, int obj, int child, uint thread, uint time)
    {
        if (disposed)
            return;
        // Début / fin d'un menu natif (toute application) : transmis tel quel, sans rafraîchir le dock.
        if (kind is DockRules.EventMenuStart or DockRules.EventMenuEnd)
        {
            menuEvent?.Invoke(kind);
            return;
        }
        if (!DockRules.EventRelevant(kind, obj, child))
            return;
        if (kind >= DockRules.EventCreate && (window == IntPtr.Zero || GetAncestor(window, 2) != window))
            return;
        if (kind == DockRules.EventShow)
            shown?.Invoke(window);
        if (kind == DockRules.EventForeground)
        {
            flashing.Remove(window.ToInt64());
            GetWindowThreadProcessId(window, out uint pid);
            System.Threading.Volatile.Write(ref lastApp, DockRules.TrackForeground(lastApp, window.ToInt64(), isOwnPid(pid)));
        }
        Arm(kind);
    }
    void Arm(uint kind)
    {
        // Dock masqué ou barre désactivée : pas de minuteur, l'état est seulement marqué périmé et le prochain rafraîchissement réel le
        // lit.
        if (!wanted())
        {
            changed();
            return;
        }
        due = DockRules.NextDue(due, DateTime.UtcNow, kind);
        var left = due.Value - DateTime.UtcNow;
        timer.Stop();
        timer.Interval = left > TimeSpan.Zero ? left : TimeSpan.FromMilliseconds(1);
        timer.Start();
    }
    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (shellMessage == 0 || (uint)msg != shellMessage)
            return IntPtr.Zero;
        uint code = (uint)(wParam.ToInt64() & 0xFFFFFFFF);
        long target = lParam.ToInt64();
        if (code == HshellFlash && target != Native.GetForegroundWindow().ToInt64())
        {
            flashing.Add(target);
            Arm(DockRules.EventShow);
        }
        else if (code is HshellActivated or HshellRudeActivated && flashing.Remove(target))
            Arm(DockRules.EventShow);
        return IntPtr.Zero;
    }

    internal bool IsFlashing(long hwnd) => flashing.Contains(hwnd);
    // Oublie les fenêtres disparues : l'attention ne survit pas à la fenêtre.
    internal void Retain(IEnumerable<long> live) => flashing.IntersectWith(live);

    // Menu système natif (Maj + clic droit) : états alignés sur la fenêtre puis restaurés, commande renvoyée à la fenêtre par
    // WM_SYSCOMMAND.
    // Le propriétaire du menu est une fenêtre cachée activable (sans NOACTIVATE) passée au premier plan : le menu se ferme alors au clic
    // extérieur ; aucune touche synthétique n'est utilisée.
    internal void ShowSystemMenu(IntPtr target)
    {
        if (!Native.IsWindow(target))
            return;
        menuOwner ??= new HwndSource(new HwndSourceParameters("Panneaux · menu système")
        {
            WindowStyle = unchecked((int)0x80000000),
            ExtendedWindowStyle = 0x80,
            Width = 1,
            Height = 1
        });
        IntPtr menu = GetSystemMenu(target, false), owner = menuOwner.Handle;
        if (menu == IntPtr.Zero)
            return;
        bool iconic = TaskbarNative.IsIconic(target), zoomed = IsZoomed(target);
        var saved = new List<(uint Command, uint State)>();
        void Set(uint command, bool enabled)
        {
            uint prior = GetMenuState(menu, command, 0);
            if (prior == 0xFFFFFFFF)
                return;
            saved.Add((command, prior & 3));
            EnableMenuItem(menu, command, enabled ? 0u : 3u);
        }
        Set(0xF120, iconic || zoomed);
        Set(0xF010, !iconic && !zoomed);
        Set(0xF000, !iconic && !zoomed);
        Set(0xF020, !iconic);
        Set(0xF030, !zoomed);
        Native.GetCursorPos(out var cursor);
        TaskbarNative.SetForegroundWindow(owner);
        uint command = TrackPopupMenuEx(menu, 0x100 | 0x2 | 0x20, cursor.X, cursor.Y, owner, IntPtr.Zero);
        PostMessageW(owner, 0, IntPtr.Zero, IntPtr.Zero);
        foreach (var (item, state) in saved)
            EnableMenuItem(menu, item, state);
        if (command != 0 && Native.IsWindow(target))
            PostMessageW(target, 0x112, new IntPtr(command), IntPtr.Zero);
    }

    void Unhook()
    {
        foreach (var hook in hooks)
            TaskbarNative.UnhookWinEvent(hook);
        hooks.Clear();
    }
    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        timer.Stop();
        Unhook();
        menuOwner?.Dispose();
        if (source != null)
        {
            if (shellMessage != 0)
                DeregisterShellHookWindow(source.Handle);
            source.Dispose();
        }
    }
}
