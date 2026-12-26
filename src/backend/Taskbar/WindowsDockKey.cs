// language: C# 12, file: WindowsDockKey.cs, target: Windows 11 / .NET 8, routage de la touche Windows avec préservation de l'accord
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace PanneauxGlass;

internal readonly record struct DockKeyDecision(bool Consume, bool Reveal, byte Down = 0, byte Up = 0, bool Lock = false,
    bool Files = false);
internal sealed class DockKeyPolicy
{
    int held, buttonsAtPress, typed; bool chord, repeated, quiet; byte forwarded, first, lastDown, injected;
    volatile bool lastChord;
    // Vrai si le dernier appui sur Win a servi à un accord (Win+A, Win+N, Win+W...) : le filet de secours ne doit alors rien fermer.
    internal bool LastWasChord => lastChord;
    // Voie mémorisée d'un appui (hook) : au-delà, un nouvel appui n'est plus une répétition du clavier.
    internal const long StaleMs = 1500;
    // Répétition arrêtée : au-delà du plus lent intervalle des touches filtres (2 s).
    internal const long RepeatStopMs = 2500;
    internal const long ChordStaleMs = 10_000;
    // Touches filtres désactivées : une Win tenue se répète forcément après le délai du clavier, plus cette marge.
    internal const long RepeatMarginMs = 1000;
    // Au-delà d'un tel âge du dernier événement Win, le verrouillage est laissé au chemin ordinaire de Windows.
    internal const long LockFreshMs = 1500;
    // Lettres différentes tapées sans nouvel événement physique de Win : la Win rejouée est abandonnée à la dernière.
    internal const int MaxTyped = 3;
    // Réglages du clavier, lus hors du rappel du hook.
    internal volatile bool FilterKeys;
    internal volatile int RepeatDelayMs = 500;
    long lastSeen;               // dernier événement reçu pendant que Win était tenue (répétitions comprises)
    long lastWinSeen;            // dernier événement d'une touche Windows
    bool eating; long eatenAt;   // Win+E pris pour Fichiers : répétitions et relâchement de E avalés aussi
    static int Bit(byte key) => key == 0x5B ? 1 : key == 0x5C ? 2 : 0;
    internal bool Held => held != 0;
    // Win + clic ou Win + molette : c'est un accord, le relâchement n'ouvre rien.
    internal void Mouse()
    {
        if (held != 0)
        {
            chord = true;
            lastChord = true;
        }
    }
    // `now` en millisecondes ; `down` lit l'état réel d'une touche (fiable seulement pour une touche que Windows a reçue) ;
    // `buttons` : boutons de souris enfoncés, lus aux appuis et relâchements de Win.
    // `files` : Win+E doit ouvrir Fichiers ; `systemWin` : Win tenue mais laissée à Windows (cible none).
    internal DockKeyDecision Feed(byte key, bool up, long now = 0, Func<byte, bool>? down = null, int buttons = 0,
        Func<bool>? files = null, bool systemWin = false)
    {
        if (eating && key == 0x45 && (up || now - eatenAt <= RepeatStopMs))
        {
            eating = !up;
            eatenAt = lastSeen = now;
            if (up && held != 0)
                quiet = true;
            return new(true, false);
        }
        byte stale = 0;
        if (held != 0 && !up)
        {
            if ((held & Bit(key)) != 0)
            {
                // Le clavier ne répète que la dernière touche enfoncée : après une autre, c'est un nouvel appui, donc le
                // relâchement précédent a été perdu.
                if (lastDown == key && now - lastSeen <= RepeatStopMs)
                {
                    repeated = true;
                    quiet = false;
                }
                else
                    stale = Drop(key);
            }
            else if (IsStale(key, now, down))
                stale = Reset();
        }
        // Flèches, chiffres, Tab et une même lettre redoublée ne comptent pas : Win tenue les enchaîne sans se répéter.
        if (!up && held != 0 && key != lastDown && key is (>= 0x41 and <= 0x5A) or 0x20 or 0x0D or 0x08
            && ++typed >= MaxTyped && forwarded != 0)
            stale = Reset();
        if (Bit(key) != 0)
        {
            typed = 0;
            lastWinSeen = now;
        }
        // Win+L seul (sans Maj, Ctrl ni Alt) : Windows peut ignorer une touche Win rejouée pour verrouiller.
        bool lockNow = !up && key == 0x4C && held != 0 && lastDown != key && now - lastWinSeen <= LockFreshMs && down != null && !down(0x10)
            && !down(0x11) && !down(0x12);
        DockKeyDecision result;
        if (!up && key == 0x45 && (held != 0 || systemWin) && files != null && (down == null || !down(0x10) && !down(0x11) && !down(0x12))
            && files())
        {
            eating = true;
            eatenAt = now;
            if (held != 0)
                chord = lastChord = true;
            result = new(true, false, Files: true);
        }
        else
            result = FeedCore(key, up, buttons);
        // Un relâchement pendant que Win est tenue peut arrêter sa répétition : son silence ne prouve alors plus rien.
        if (up && held != 0)
            quiet = true;
        lastSeen = now;
        if (!up)
            lastDown = key;
        if (lockNow)
            result = result with
            {
                Lock = true
            };
        return stale != 0 ? result with
        {
            Up = stale
        } : result;
    }
    // Relâchement de cette touche perdu : elle repart de zéro ; l'autre touche Windows encore tenue est gardée.
    byte Drop(byte key)
    {
        held &= ~Bit(key);
        return held == 0 ? Reset() : (byte)0;
    }
    bool IsStale(byte key, long now, Func<byte, bool>? down)
    {
        long silence = now - lastSeen;
        // L'autre touche Windows après un long silence : la première n'est plus répétée, son relâchement a pu se perdre.
        if (Bit(key) != 0)
            return silence > RepeatStopMs;
        // Win rejouée : l'état réel la contredit. Le silence exigé protège les accords devant une fenêtre élevée, où l'état des
        // touches se lit à zéro.
        if (forwarded != 0)
            return down != null && !down(forwarded) && silence > ChordStaleMs;
        // Win avalée, état illisible. Après le relâchement d'une autre touche, elle peut être tenue sans se répéter.
        if (quiet)
            return silence > ChordStaleMs;
        // Elle se répétait et s'est tue : relâchement perdu.
        if (repeated)
            return silence > ((held & Bit(lastDown)) != 0 ? RepeatStopMs : ChordStaleMs);
        // Jamais répétée : relâchement perdu, sauf si les touches filtres empêchent la répétition.
        return silence > (FilterKeys ? ChordStaleMs : RepeatDelayMs + RepeatMarginMs);
    }
    // Déverrouillage : une Win rejouée dont le relâchement a été refusé par le bureau sécurisé. Rend la touche à relâcher,
    // seulement si le système la voit encore enfoncée et qu'aucun appui physique n'est en cours.
    internal byte Unlock(Func<byte, bool> down)
    {
        byte key = injected;
        injected = 0;
        return key != 0 && (held & Bit(key)) == 0 && down(key) ? key : (byte)0;
    }
    DockKeyDecision FeedCore(byte key, bool up, int buttons)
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
                    buttonsAtPress = buttons;
                }
                if ((held & bit) == 0)
                    repeated = quiet = false;
                held |= bit;
                return new(true, false);
            }
            // Appui inconnu (état remis à zéro entre-temps) : le relâchement revient à Windows et n'ouvre rien.
            if ((held & bit) == 0)
                return new(false, false);
            // Seul un bouton enfoncé pendant l'appui compte (le hook souris n'était peut-être pas encore posé).
            if ((buttons & ~buttonsAtPress) != 0)
                Mouse();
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
                // La première touche Windows a pu être relâchée avant l'accord : rejouer celle qui est encore tenue.
                forwarded = (held & (first == 0x5B ? 1 : 2)) != 0 ? first : held == 1 ? (byte)0x5B : (byte)0x5C;
                injected = forwarded;
                return new(false, false, Down: forwarded);
            }
        }
        return new(false, false);
    }
    internal byte Reset()
    {
        byte key = forwarded;
        held = 0;
        forwarded = 0;
        lastDown = 0;
        chord = repeated = quiet = eating = false;
        typed = 0;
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
    // `passed` : l'appui a été laissé à Windows (cible none ou interface muette), Démarrer est voulu.
    internal static bool ShouldDismiss(bool fullscreen, long sinceWinMs, string? process, bool chord = false, bool passed = false) =>
        fullscreen && !chord && !passed && sinceWinMs >= 0 && sinceWinMs <= WindowMs && IsStartProcess(process);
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
    [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref Msg m);
    [DllImport("user32.dll")] static extern bool PeekMessageW(out Msg m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint msg, UIntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder text, ref int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool LockWorkStation();
    [StructLayout(LayoutKind.Sequential)]
    struct FilterKeysInfo
    {
        public uint Size, Flags; public int Wait, Delay, Repeat, Bounce;
    }
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool FilterKeysParameter(uint action, uint size, ref FilterKeysInfo info, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool IntParameter(uint action, uint size, ref int value, uint flags);
    const uint WmReveal = 0x8000 + 0x51, WmRearm = 0x8000 + 0x52, WmStop = 0x8000 + 0x53, WmWatchMouse = 0x8000 + 0x54,
        WmUnwatchMouse = 0x8000 + 0x55, WmReset = 0x8000 + 0x56, WmLock = 0x8000 + 0x57,
        WmFiles = 0x8000 + 0x58, WmAltTabEnd = 0x8000 + 0x59, WmAltTabAbort = 0x8000 + 0x5A;
    const int RearmMs = 5000;
    readonly Callback callback; readonly DockKeyPolicy policy = new(); readonly Action reveal;
    readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    readonly Thread thread; readonly object gate = new();
    IntPtr hook;                 // thread de hook uniquement (lu par le constructeur après `ready`)
    // Hook souris éphémère, posé seulement pendant qu'une touche Windows prise en charge est enfoncée (thread du hook).
    IntPtr mouseHook; Callback? mouseCallback;
    volatile bool lastPassed;    // le dernier appui Win a été laissé à Windows
    uint threadId;               // écrit avant `ready`
    int pendingReveals, disposed;
    long lastWin;                // Environment.TickCount64 du dernier événement Win
    Timer? recheck;              // armé seulement tant qu'un moniteur est en plein écran
    readonly byte[] winPress = new byte[2];   // thread du hook uniquement : voie prise par l'appui en cours de chaque touche Windows
    readonly long[] pressedAt = new long[2];
    readonly Func<bool>? passThrough;   // vrai : la touche Windows seule reste au système (cible "none" ou interface muette)
    readonly Func<bool>? opensFiles; readonly Action? openFiles;   // Win+E ; les deux doivent rester légers
    readonly AltTabHook? altTab;   // Alt+Tab de Winlestia, sur ce même hook
    internal WindowsDockKey(Action action, Func<bool>? passThrough = null, Func<bool>? opensFiles = null, Action? openFiles = null,
        AltTabHook? altTab = null)
    {
        this.altTab = altTab;
        reveal = action;
        this.opensFiles = opensFiles;
        this.openFiles = openFiles;
        this.passThrough = passThrough;
        callback = Handle;
        ReadKeyboardSettings();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        var ready = new ManualResetEventSlim(false);
        thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "WindowsDockKey" };
        thread.Start();
        ready.Wait(2000);
        if (Volatile.Read(ref hook) == IntPtr.Zero)
        {
            Interlocked.Exchange(ref disposed, 1);
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
            throw new InvalidOperationException("La touche Windows ne peut pas être reliée au dock.");
        }
        FullscreenWatcher.Changed += OnFullscreenChanged;
        FullscreenWatcher.ForegroundChanged += OnForeground;
        ChordMatcher.Shared.RetainsWin = () => policy.Held;
        ChordMatcher.Shared.HookActive = true;
        // Win+L, changement d'utilisateur : le relâchement part vers un autre bureau, l'état est remis à zéro.
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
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
        altTab?.Attach();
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
            else if (m.Message == WmWatchMouse)
                WatchMouse(true);
            else if (m.Message == WmUnwatchMouse)
                WatchMouse(false);
            else if (m.Message == WmReset)
                ResetKeys(m.W != UIntPtr.Zero);
            else if (m.Message == WmLock)
                LockWorkStation();
            else if (m.Message == WmFiles && openFiles != null)
                dispatcher.BeginInvoke(DispatcherPriority.Input, openFiles);
            else if (m.Message == WmAltTabEnd)
                altTab?.End();
            else if (m.Message == WmAltTabAbort)
                altTab?.Abort();
            else if (m.Hwnd == IntPtr.Zero && m.Message == 0x113)
                DispatchMessageW(ref m);   // minuteur de la session Alt+Tab
        }
        altTab?.Detach();
        WatchMouse(false);
        byte release = policy.Reset();
        if (release != 0)
            keybd_event(release, 0, 2, UIntPtr.Zero);
        if (hook != IntPtr.Zero)
            UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }
    void OnSessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        if (Volatile.Read(ref disposed) == 0 && threadId != 0)
        {
            bool back = e.Reason is Microsoft.Win32.SessionSwitchReason.SessionUnlock
                or Microsoft.Win32.SessionSwitchReason.ConsoleConnect or Microsoft.Win32.SessionSwitchReason.RemoteConnect;
            PostThreadMessageW(threadId, WmReset, back ? new UIntPtr(1) : UIntPtr.Zero, IntPtr.Zero);
        }
    }
    void OnPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.Accessibility or Microsoft.Win32.UserPreferenceCategory.Keyboard)
            ReadKeyboardSettings();
    }
    // SPI_GETFILTERKEYS (FKF_FILTERKEYSON) et SPI_GETKEYBOARDDELAY (0 à 3, soit 250 à 1000 ms). Lecture impossible : prudence.
    void ReadKeyboardSettings()
    {
        var info = new FilterKeysInfo { Size = (uint)Marshal.SizeOf<FilterKeysInfo>() };
        policy.FilterKeys = !FilterKeysParameter(0x32, info.Size, ref info, 0) || (info.Flags & 1) != 0;
        int delay = 0;
        policy.RepeatDelayMs = IntParameter(0x16, 0, ref delay, 0) ? (delay + 1) * 250 : 1000;
    }
    static bool KeyDown(byte key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    void ResetKeys(bool unlocked)
    {
        byte late = unlocked ? policy.Unlock(KeyDown) : (byte)0;
        if (late != 0)
            keybd_event(late, 0, 2, UIntPtr.Zero);
        byte release = policy.Reset();
        if (release != 0)
            keybd_event(release, 0, 2, UIntPtr.Zero);
        winPress[0] = winPress[1] = 0;
        WatchMouse(false);
        altTab?.Abort();
    }
    void WatchMouse(bool on)
    {
        if (on && mouseHook == IntPtr.Zero)
            mouseHook = SetWindowsHookExW(14, mouseCallback ??= HandleMouse, Native.GetModuleHandleW(null), 0);
        else if (!on && mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(mouseHook);
            mouseHook = IntPtr.Zero;
        }
    }
    // Ne consomme rien : boutons et molettes (verticale et horizontale) marquent seulement l'accord.
    IntPtr HandleMouse(int code, IntPtr message, IntPtr data)
    {
        try
        {
            if (code >= 0 && message.ToInt64() is 0x201 or 0x204 or 0x207 or 0x20A or 0x20B or 0x20E)
                policy.Mouse();
        }
        catch { }
        return CallNextHookEx(mouseHook, code, message, data);
    }
    static int ButtonMask()
    {
        int mask = 0;
        foreach (int button in new[] { 1, 2, 4, 5, 6 })
            if ((GetAsyncKeyState(button) & 0x8000) != 0)
                mask |= 1 << button;
        return mask;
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
        // Alt+Tab avant les accords : une touche prise par la session n'atteint personne d'autre.
        if (altTab != null && altTab.Feed((byte)key.Key, kind is 0x101 or 0x105, policy.Held))
            return new IntPtr(1);
        if (key.Key is 0x5B or 0x5C)
            Volatile.Write(ref lastWin, Environment.TickCount64);
        // Accords à plusieurs touches (Ctrl+1+2) : le même hook alimente ChordMatcher, qui ne fait rien sans accord enregistré.
        (string? Id, bool Swallow) chord = (null, false);
        try
        {
            chord = ChordMatcher.Shared.Feed(key.Key, kind is 0x101 or 0x105);
        }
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
            long now = Environment.TickCount64;
            // Voie mémorisée d'un appui dont le relâchement a été perdu : elle ne vaut plus.
            if (!up && now - pressedAt[slot] > DockKeyPolicy.StaleMs)
                state = 0;
            if (!up)
                pressedAt[slot] = now;
            if (state == 0)
                state = passThrough?.Invoke() == true ? (byte)1 : (byte)2;
            winPress[slot] = up ? (byte)0 : state;
            lastPassed = state == 1;
            if (state == 1)
                return CallNextHookEx(hook, code, message, data);
        }
        bool wasHeld = policy.Held;
        var result = policy.Feed((byte)key.Key, kind is 0x101 or 0x105, Environment.TickCount64, KeyDown,
            key.Key is 0x5B or 0x5C ? ButtonMask() : 0, chord.Id == null ? opensFiles : null,
            winPress[0] == 1 && KeyDown(0x5B) || winPress[1] == 1 && KeyDown(0x5C));
        if (policy.Held != wasHeld)
            PostThreadMessageW(threadId, policy.Held ? WmWatchMouse : WmUnwatchMouse, UIntPtr.Zero, IntPtr.Zero);
        if (result.Down != 0)
            keybd_event(result.Down, 0, 0, UIntPtr.Zero);
        if (result.Up != 0)
            keybd_event(result.Up, 0, 2, UIntPtr.Zero);
        if (result.Files)
        {
            // Touche neutre : sans elle, une Win vue par Windows puis relâchée seule ouvrirait Démarrer.
            keybd_event(0xE8, 0, 0, UIntPtr.Zero);
            keybd_event(0xE8, 0, 2, UIntPtr.Zero);
            PostThreadMessageW(threadId, WmFiles, UIntPtr.Zero, IntPtr.Zero);
        }
        if (result.Lock)
            PostThreadMessageW(threadId, WmLock, UIntPtr.Zero, IntPtr.Zero);
        if (result.Reveal)
        {
            Interlocked.Increment(ref pendingReveals);
            PostThreadMessageW(threadId, WmReveal, UIntPtr.Zero, IntPtr.Zero);
        }
        return result.Consume || chord.Swallow ? new IntPtr(1) : CallNextHookEx(hook, code, message, data);
    }
    // Depuis le thread d'interface : la session s'est terminée là-bas, ou doit être annulée.
    internal void EndAltTab(bool abort)
    {
        if (Volatile.Read(ref disposed) == 0 && threadId != 0)
            PostThreadMessageW(threadId, abort ? WmAltTabAbort : WmAltTabEnd, UIntPtr.Zero, IntPtr.Zero);
    }
    internal void AltTabClosing() => altTab?.Closing();
    internal long[] RecentWindows() => altTab?.Recent() ?? Array.Empty<long>();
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
        if (!StartBackstop.ShouldDismiss(FullscreenWatcher.Current.Length > 0, since, ProcessOf(window), policy.LastWasChord,
                lastPassed || passThrough?.Invoke() == true))
            return;
        Store.Log("Touche Windows : menu Démarrer natif fermé en plein écran, ouverture de la cible");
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
        ChordMatcher.Shared.RetainsWin = null;
        Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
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
