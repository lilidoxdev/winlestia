// language: C# 12, file: WindowsDockKey.cs, target: Windows 11 / .NET 8, routage de la touche Windows avec préservation de l'accord
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace PanneauxGlass;

internal readonly record struct DockKeyDecision(bool Consume, bool Reveal, byte Down = 0, byte Up = 0);
internal sealed class DockKeyPolicy
{
    int held; bool chord; byte forwarded, first;
    volatile bool lastChord;
    // Vrai si le dernier appui sur Win a servi à un accord (Win+A, Win+N, Win+W...) : le filet de secours ne doit alors rien fermer.
    internal bool LastWasChord => lastChord;
    internal DockKeyDecision Feed(byte key, bool up)
    {
        bool windows = key is 0x5B or 0x5C;
        if (windows)
        {
            int bit = key == 0x5B ? 1 : 2;
            if (!up)
            {
                if (held == 0)
                {
                    chord = false;
                    lastChord = false;
                    first = key;
                }
                held |= bit;
                return new(true, false);
            }
            held &= ~bit;
            if (held != 0)
                return new(true, false);
            byte release = forwarded;
            forwarded = 0;
            bool reveal = !chord;
            chord = false;
            return new(true, reveal, Up: release);
        }
        if (held != 0 && !up)
        {
            chord = true;
            lastChord = true;
            if (forwarded == 0)
            {
                forwarded = first;
                return new(false, false, Down: first);
            }
        }
        return new(false, false);
    }
    internal byte Reset()
    {
        byte key = forwarded;
        held = 0;
        forwarded = 0;
        chord = false;
        return key;
    }
}
// Filet de secours : en plein écran, si le menu Démarrer natif passe au premier plan juste après un appui sur Win (le hook clavier
// a été retiré par Windows ou n'a pas pu avaler la touche), on le ferme et on révèle le dock à la place.
internal static class StartBackstop
{
    internal const long WindowMs = 1500;
    internal static bool IsStartProcess(string? process)
    {
        if (string.IsNullOrEmpty(process))
            return false;
        string name = Path.GetFileNameWithoutExtension(process);
        // ShellExperienceHost héberge aussi Réglages rapides, Notifications et Widgets : jamais traité comme Démarrer.
        return name.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase);
    }
    internal static bool ShouldDismiss(bool fullscreen, long sinceWinMs, string? process, bool chord = false) =>
        fullscreen && !chord && sinceWinMs >= 0 && sinceWinMs <= WindowMs && IsStartProcess(process);
}
// Le hook WH_KEYBOARD_LL vit sur un thread dédié avec sa propre boucle de messages : un thread d'interface occupé ne peut plus
// dépasser LowLevelHooksTimeout (Windows retire alors le hook en silence, et le menu Démarrer natif s'ouvre). Le rappel ne fait
// que classer la touche ; la révélation du dock est postée à la boucle du thread. Le rejeu keybd_event (touche Windows avant
// l'accord) reste dans le rappel : il doit précéder la touche suivante. Le hook est réinstallé aux transitions plein écran et,
// seulement pendant un plein écran, toutes les 5 s.
internal sealed class WindowsDockKey : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct KeyData
    {
        public uint Key, Scan, Flags, Time; public UIntPtr Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Msg
    {
        public IntPtr Hwnd; public uint Message; public UIntPtr W; public IntPtr L; public uint Time; public int X, Y;
    }
    delegate IntPtr Callback(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookExW(int id, Callback callback, IntPtr module,
        uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern int GetMessageW(out Msg m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PeekMessageW(out Msg m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint msg, UIntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder text, ref int size);
    const uint WmReveal = 0x8000 + 0x51, WmRearm = 0x8000 + 0x52, WmStop = 0x8000 + 0x53;
    const int RearmMs = 5000;
    readonly Callback callback; readonly DockKeyPolicy policy = new(); readonly Action reveal;
    readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    readonly Thread thread; readonly object gate = new();
    IntPtr hook;                 // thread de hook uniquement (lu par le constructeur après `ready`)
    uint threadId;               // écrit avant `ready`
    int pendingReveals, disposed;
    long lastWin;                // Environment.TickCount64 du dernier événement Win
    Timer? recheck;              // armé seulement tant qu'un moniteur est en plein écran
    readonly byte[] winPress = new byte[2];   // thread du hook uniquement : voie prise par l'appui en cours de chaque touche Windows
    readonly Func<bool>? passThrough;   // vrai : la touche Windows seule reste au système (cible "none")
    internal WindowsDockKey(Action action, Func<bool>? passThrough = null)
    {
        reveal = action;
        this.passThrough = passThrough;
        callback = Handle;
        var ready = new ManualResetEventSlim(false);
        thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "WindowsDockKey" };
        thread.Start();
        ready.Wait(2000);
        if (Volatile.Read(ref hook) == IntPtr.Zero)
        {
            Interlocked.Exchange(ref disposed, 1);
            throw new InvalidOperationException("La touche Windows ne peut pas être reliée au dock.");
        }
        FullscreenWatcher.Changed += OnFullscreenChanged;
        FullscreenWatcher.ForegroundChanged += OnForeground;
        ChordMatcher.Shared.HookActive = true;
        Sync(false);
    }
    void Loop(ManualResetEventSlim ready)
    {
        PeekMessageW(out Msg m, IntPtr.Zero, 0, 0, 0);   // crée la file de messages avant que d'autres threads y postent
        threadId = GetCurrentThreadId();
        Volatile.Write(ref hook, SetWindowsHookExW(13, callback, Native.GetModuleHandleW(null), 0));
        if (hook != IntPtr.Zero)
            Store.Log("Touche Windows : hook clavier installé");
        ready.Set();
        if (hook == IntPtr.Zero)
            return;
        while (GetMessageW(out m, IntPtr.Zero, 0, 0) > 0)
        {
            if (m.Message == WmStop)
                break;
            if (m.Message == WmReveal)
            {
                while (Interlocked.Decrement(ref pendingReveals) >= 0)
                    dispatcher.BeginInvoke(DispatcherPriority.Input, reveal);
                Interlocked.Increment(ref pendingReveals);
            }
            else if (m.Message == WmRearm)
                Reinstall(m.W != UIntPtr.Zero);
        }
        byte release = policy.Reset();
        if (release != 0)
            keybd_event(release, 0, 2, UIntPtr.Zero);
        if (hook != IntPtr.Zero)
            UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }
    // Nouveau hook posé avant de retirer l'ancien : aucune fenêtre sans hook. L'état de la politique est conservé.
    void Reinstall(bool periodic)
    {
        var fresh = SetWindowsHookExW(13, callback, Native.GetModuleHandleW(null), 0);
        if (fresh == IntPtr.Zero)
        {
            Store.Log("Touche Windows : réinstallation du hook impossible (" + Marshal.GetLastWin32Error() + ")");
            return;
        }
        var old = hook;
        hook = fresh;
        if (old != IntPtr.Zero)
            UnhookWindowsHookEx(old);
        if (!periodic)
            Store.Log("Touche Windows : hook clavier réinstallé (transition plein écran)");
    }
    // Une exception qui sortirait du rappel natif tuerait le processus, barre Windows masquée : elle est consignée et la touche passe.
    IntPtr Handle(int code, IntPtr message, IntPtr data)
    {
        try
        {
            return HandleCore(code, message, data);
        }
        catch (Exception ex)
        {
            Store.Log("Touche Windows : " + ex.Message);
            return CallNextHookEx(hook, code, message, data);
        }
    }
    IntPtr HandleCore(int code, IntPtr message, IntPtr data)
    {
        if (code < 0)
            return CallNextHookEx(hook, code, message, data);
        var key = Marshal.PtrToStructure<KeyData>(data);
        if ((key.Flags & 0x10) != 0)
            return CallNextHookEx(hook, code, message, data);
        long kind = message.ToInt64();
        if (kind is not (0x100 or 0x101 or 0x104 or 0x105))
            return CallNextHookEx(hook, code, message, data);
        // Enregistrement d'un raccourci : l'interface reçoit chaque touche d'ici et les touches (Win comprise) n'atteignent personne.
        if (KeyCapture.Shared.Feed(key.Key, kind is 0x101 or 0x105))
            return new IntPtr(1);
        if (key.Key is 0x5B or 0x5C)
            Volatile.Write(ref lastWin, Environment.TickCount64);
        // Accords à plusieurs touches (Ctrl+1+2) : le même hook alimente ChordMatcher, qui ne fait rien sans accord enregistré.
        (string? Id, bool Swallow) chord = (null, false);
        try { chord = ChordMatcher.Shared.Feed(key.Key, kind is 0x101 or 0x105); }
        catch { }
        if (chord.Id != null)
        {
            string chordId = chord.Id;
            dispatcher.BeginInvoke(DispatcherPriority.Input, () => ChordMatcher.Shared.Fired?.Invoke(chordId));
        }
        if (key.Key is 0x5B or 0x5C)
        {
            // État par appui (thread du hook) : 0 aucun, 1 laissé au système, 2 traité par la politique. L'appui et son relâchement
            // suivent la même voie même si la cible change entre les deux, pour ne jamais laisser Windows enfoncée.
            int slot = key.Key == 0x5B ? 0 : 1;
            bool up = kind is 0x101 or 0x105;
            byte state = winPress[slot];
            if (state == 0)
                state = passThrough?.Invoke() == true ? (byte)1 : (byte)2;
            winPress[slot] = up ? (byte)0 : state;
            if (state == 1)
                return CallNextHookEx(hook, code, message, data);
        }
        var result = policy.Feed((byte)key.Key, kind is 0x101 or 0x105);
        if (result.Down != 0)
            keybd_event(result.Down, 0, 0, UIntPtr.Zero);
        if (result.Up != 0)
            keybd_event(result.Up, 0, 2, UIntPtr.Zero);
        if (result.Reveal)
        {
            Interlocked.Increment(ref pendingReveals);
            PostThreadMessageW(threadId, WmReveal, UIntPtr.Zero, IntPtr.Zero);
        }
        return result.Consume || chord.Swallow ? new IntPtr(1) : CallNextHookEx(hook, code, message, data);
    }
    void OnFullscreenChanged() => Sync(true);
    // Transition plein écran : réinstaller le hook, et ne garder le contrôle périodique que pendant le plein écran.
    void Sync(bool rearm)
    {
        if (Volatile.Read(ref disposed) != 0)
            return;
        bool full = FullscreenWatcher.Current.Length > 0;
        lock (gate)
        {
            if (Volatile.Read(ref disposed) != 0)
                return;
            if (full)
                recheck ??= new Timer(_ => Post(true), null, RearmMs, RearmMs);
            else
            {
                recheck?.Dispose();
                recheck = null;
            }
        }
        if (rearm)
            Post(false);
    }
    void Post(bool periodic)
    {
        if (Volatile.Read(ref disposed) == 0 && threadId != 0)
            PostThreadMessageW(threadId, WmRearm, periodic ? new UIntPtr(1) : UIntPtr.Zero, IntPtr.Zero);
    }
    void OnForeground(IntPtr window)
    {
        long since = Environment.TickCount64 - Volatile.Read(ref lastWin);
        if (since < 0 || since > StartBackstop.WindowMs || Volatile.Read(ref disposed) != 0)
            return;
        if (!StartBackstop.ShouldDismiss(true, since, ProcessOf(window), policy.LastWasChord))
            return;
        Store.Log("Touche Windows : menu Démarrer natif fermé en plein écran, révélation du dock");
        keybd_event(0x1B, 0, 0, UIntPtr.Zero);
        keybd_event(0x1B, 0, 2, UIntPtr.Zero);
        dispatcher.BeginInvoke(DispatcherPriority.Input, reveal);
    }
    static string? ProcessOf(IntPtr window)
    {
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out uint pid) == 0 || pid == 0)
            return null;
        var handle = OpenProcess(0x1000, false, pid);
        if (handle == IntPtr.Zero)
            return null;
        try
        {
            var text = new StringBuilder(260);
            int size = text.Capacity;
            return QueryFullProcessImageNameW(handle, 0, text, ref size) ? text.ToString(0, size) : null;
        }
        finally { CloseHandle(handle); }
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;
        ChordMatcher.Shared.HookActive = false;
        FullscreenWatcher.Changed -= OnFullscreenChanged;
        FullscreenWatcher.ForegroundChanged -= OnForeground;
        lock (gate)
        {
            recheck?.Dispose();
            recheck = null;
        }
        if (threadId != 0)
            PostThreadMessageW(threadId, WmStop, UIntPtr.Zero, IntPtr.Zero);
        thread.Join(2000);
    }
}
