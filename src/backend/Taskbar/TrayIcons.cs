// language: C# 12, file: TrayIcons.cs, target: Windows 11 / .NET 8, observation des icônes de zone de notification
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PanneauxGlass;

internal sealed class TrayIcon
{
    public IntPtr Window, RawIcon, Icon;
    public uint Id, Callback, Version, Pid, State, StateMask;
    public string Tip = "", Exe = "", Ancestor = "";
    public bool ShowTip;
    public int IconRev;
    public Guid Guid;
    public long Started;        // heure de création du processus propriétaire (0 : illisible)
    public bool Listed;         // figurait dans le dernier relevé
    public bool Hidden => (State & TrayProtocol.StateHidden) != 0;
    public string Key => Window.ToInt64().ToString("x") + ":" + Id;
}

// Copie sérialisable d'une icône pour QML : aucun handle, rien de partagé avec le thread de la fenêtre.
internal readonly record struct TrayInfo(string Key, string Tip, string Exe, uint Pid, bool Hidden, int IconRev, bool HasIcon);

// Logique pure : lecture d'un SHELLTRAYDATA (NOTIFYICONDATAW à poignées 32 bits) et messages de menu contextuel.
// Disposition reçue en WM_COPYDATA : 0 signature, 4 message NIM_*, 8 cbSize, 12 hWnd, 16 uID, 20 uFlags, 24 uCallbackMessage, 28 hIcon,
// 32 szTip[128], 288 dwState, 292 dwStateMask, 296 szInfo[256], 808 uVersion, 812 szInfoTitle[64], 940 dwInfoFlags, 944 guidItem.
internal static class TrayProtocol
{
    internal const uint Signature = 0x34753423;
    internal const int Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    internal const uint FlagMessage = 1, FlagIcon = 2, FlagTip = 4, FlagState = 8, FlagGuid = 0x20, FlagShowTip = 0x80;
    internal const uint StateHidden = 1;
    internal const uint WmContextMenu = 0x007B, WmRButtonDown = 0x204, WmRButtonUp = 0x205;
    internal const uint WmLButtonDown = 0x201, WmLButtonUp = 0x202, WmLButtonDblClk = 0x203, NinSelect = 0x400, NinKeySelect = 0x401;
    internal const int MinimumSize = 32;
    internal static bool TryParse(ReadOnlySpan<byte> data, out int message, out TrayIcon icon, out uint flags)
    {
        message = 0;
        icon = new TrayIcon();
        flags = 0;
        if (data.Length < MinimumSize || BitConverter.ToUInt32(data[..4]) != Signature)
            return false;
        message = BitConverter.ToInt32(data.Slice(4, 4));
        icon.Window = (IntPtr)BitConverter.ToInt32(data.Slice(12, 4));
        icon.Id = BitConverter.ToUInt32(data.Slice(16, 4));
        flags = BitConverter.ToUInt32(data.Slice(20, 4));
        icon.Callback = BitConverter.ToUInt32(data.Slice(24, 4));
        icon.RawIcon = (IntPtr)BitConverter.ToInt32(data.Slice(28, 4));
        if (data.Length >= 288)
            icon.Tip = Encoding.Unicode.GetString(data.Slice(32, 256)).Split((char)0)[0];
        if (data.Length >= 296)
        {
            icon.State = BitConverter.ToUInt32(data.Slice(288, 4));
            icon.StateMask = BitConverter.ToUInt32(data.Slice(292, 4));
        }
        if (data.Length >= 812)
            icon.Version = BitConverter.ToUInt32(data.Slice(808, 4));
        if (data.Length >= 960 && (flags & FlagGuid) != 0)
            icon.Guid = new Guid(data.Slice(944, 16));
        return icon.Window != IntPtr.Zero;
    }
    // Clé de la même icône déjà connue : GUID (NIF_GUID) s'il est posé, sinon (hWnd, uID). Une application qui recrée sa fenêtre après
    // TaskbarCreated garde son GUID ; sans GUID, l'ancienne entrée est repérée par PID + exécutable et soit même uID et rappel, soit
    // ancienne fenêtre morte (alive la teste) et même info-bulle : deux icônes vivantes d'une même application restent distinctes.
    internal static bool Find(Dictionary<(long, uint), TrayIcon> icons, TrayIcon parsed, uint flags, bool collapse, out (long, uint) found,
        Func<IntPtr, bool>? alive = null)
    {
        var key = (parsed.Window.ToInt64(), parsed.Id);
        if ((flags & FlagGuid) != 0 && parsed.Guid != Guid.Empty)
        {
            foreach (var pair in icons)
                if (pair.Value.Guid == parsed.Guid)
                {
                    found = pair.Key;
                    return true;
                }
        }
        if (icons.ContainsKey(key))
        {
            found = key;
            return true;
        }
        if (collapse && parsed.Pid != 0 && parsed.Exe.Length > 0)
            foreach (var pair in icons)
            {
                var other = pair.Value;
                if (other.Pid == parsed.Pid && other.Guid == Guid.Empty
                    && string.Equals(other.Exe, parsed.Exe, StringComparison.OrdinalIgnoreCase)
                    && ((other.Id == parsed.Id && other.Callback == parsed.Callback)
                        || (alive != null && !alive(other.Window) && parsed.Tip.Length > 0 && other.Tip == parsed.Tip)))
                {
                    found = pair.Key;
                    return true;
                }
            }
        found = default;
        return false;
    }
    // release reçoit chaque HICON copié qui n'est plus référencé (remplacé ou supprimé).
    internal static bool Apply(Dictionary<(long, uint), TrayIcon> icons, int message, TrayIcon parsed, uint flags,
        Action<IntPtr>? release = null, Func<IntPtr, bool>? alive = null)
    {
        var key = (parsed.Window.ToInt64(), parsed.Id);
        switch (message)
        {
            case Add:
                if ((flags & FlagMessage) == 0)
                    parsed.Callback = 0;
                if ((flags & FlagTip) == 0)
                    parsed.Tip = "";
                if ((flags & FlagIcon) == 0)
                    parsed.Icon = IntPtr.Zero;
                parsed.State = (flags & FlagState) != 0 ? parsed.State & parsed.StateMask : 0;
                parsed.ShowTip = (flags & FlagShowTip) != 0;
                parsed.IconRev = 1;
                if ((flags & FlagGuid) == 0)
                    parsed.Guid = Guid.Empty;
                if (Find(icons, parsed, flags, true, out var oldKey, alive))
                {
                    var old = icons[oldKey];
                    // Réenregistrement : la version négociée est conservée (NIM_SETVERSION n'est pas renvoyé).
                    if (parsed.Version == 0)
                        parsed.Version = old.Version;
                    if (old.Icon != IntPtr.Zero && old.Icon != parsed.Icon)
                        release?.Invoke(old.Icon);
                    icons.Remove(oldKey);
                }
                if (icons.TryGetValue(key, out var clash) && clash.Icon != IntPtr.Zero && clash.Icon != parsed.Icon)
                    release?.Invoke(clash.Icon);
                icons[key] = parsed;
                return true;
            case Modify:
                if (!Find(icons, parsed, flags, false, out var knownKey))
                    return false;
                var known = icons[knownKey];
                // Même GUID, autre fenêtre ou uID (application recréée) : l'entrée suit la nouvelle fenêtre, sinon les clics visent un hWnd
                // mort.
                if (knownKey != key && (flags & FlagGuid) != 0 && known.Guid == parsed.Guid)
                {
                    icons.Remove(knownKey);
                    known.Window = parsed.Window;
                    known.Id = parsed.Id;
                    if (parsed.Pid != 0)
                    {
                        known.Pid = parsed.Pid;
                        known.Started = parsed.Started;
                    }
                    // La clé visée portait une autre entrée : son icône est libérée avant d'être écrasée.
                    if (icons.TryGetValue(key, out var taken) && taken.Icon != IntPtr.Zero && taken.Icon != known.Icon)
                        release?.Invoke(taken.Icon);
                    icons[key] = known;
                }
                if ((flags & FlagMessage) != 0)
                    known.Callback = parsed.Callback;
                if ((flags & FlagIcon) != 0)
                {
                    if (known.Icon != IntPtr.Zero && known.Icon != parsed.Icon)
                        release?.Invoke(known.Icon);
                    known.Icon = parsed.Icon;
                    known.IconRev++;
                }
                if ((flags & FlagTip) != 0)
                    known.Tip = parsed.Tip;
                if ((flags & FlagState) != 0)
                    known.State = (known.State & ~parsed.StateMask) | (parsed.State & parsed.StateMask);
                if ((flags & FlagShowTip) != 0)
                    known.ShowTip = true;
                if ((flags & FlagGuid) != 0)
                    known.Guid = parsed.Guid;
                return true;
            case Delete:
                if (!Find(icons, parsed, flags, false, out var goneKey))
                    return false;
                var gone = icons[goneKey];
                icons.Remove(goneKey);
                if (gone.Icon != IntPtr.Zero)
                    release?.Invoke(gone.Icon);
                return true;
            case SetVersion:
                if (!Find(icons, parsed, flags, false, out var versionKey))
                    return false;
                icons[versionKey].Version = parsed.Version;
                return true;
        }
        return false;
    }
    // Pose les 16 bits de poids faible de chaque coordonnée (short : un moniteur à gauche ou au-dessus donne des valeurs négatives).
    // windowPid : PID de la fenêtre, 0 si elle n'existe plus. started : heure de création d'un processus en cours, 0 s'il est
    // terminé ou illisible. Un hWnd réutilisé par un autre processus ne rend pas l'icône vivante.
    internal static bool Alive(TrayIcon icon, Func<IntPtr, uint> windowPid, Func<uint, long> started)
    {
        uint pid = windowPid(icon.Window);
        if (pid == 0 || icon.Pid != 0 && pid != icon.Pid)
            return false;
        long now = icon.Started == 0 ? 0 : started(pid);
        return now == 0 || now == icon.Started;
    }
    // Icône à GUID : gardée (sans être affichée) tant que son processus vit, il peut la rattacher à une nouvelle fenêtre.
    internal static bool Retained(TrayIcon icon, Func<IntPtr, uint> windowPid, Func<uint, long> started) =>
        Alive(icon, windowPid, started) || icon.Guid != Guid.Empty && icon.Started != 0 && started(icon.Pid) == icon.Started;
    // Arrêt du processus : identité complète exigée, dans le doute rien.
    internal static bool SameOwner(TrayIcon icon, Func<IntPtr, uint> windowPid, Func<uint, long> started) =>
        icon.Pid != 0 && icon.Started != 0 && windowPid(icon.Window) == icon.Pid && started(icon.Pid) == icon.Started;
    // Retire (et libère) les icônes mortes ; vrai si au moins une a été retirée.
    internal static bool RemoveDead(Dictionary<(long, uint), TrayIcon> icons, Func<TrayIcon, bool> keep, Action<IntPtr> free)
    {
        var dead = icons.Where(p => !keep(p.Value)).Select(p => p.Key).ToArray();
        foreach (var key in dead)
        {
            if (icons[key].Icon != IntPtr.Zero)
                free(icons[key].Icon);
            icons.Remove(key);
        }
        return dead.Length > 0;
    }
    internal static IntPtr PackPoint(int x, int y) => (IntPtr)(nint)(((uint)(ushort)(short)x) | ((uint)(ushort)(short)y << 16));
    // Le programme de l'icône est celui du dock : même PID, même exécutable, ancêtre non auxiliaire identique, ou — pour un
    // processus auxiliaire (steamwebhelper…) — même dossier d'installation.
    internal static bool Owns(TrayIcon icon, string path, uint pid = 0)
    {
        if (pid != 0 && icon.Pid == pid)
            return true;
        if (string.IsNullOrWhiteSpace(path))
            return false;
        if (string.Equals(icon.Exe, path, StringComparison.OrdinalIgnoreCase)
            || (icon.Ancestor.Length > 0 && string.Equals(icon.Ancestor, path, StringComparison.OrdinalIgnoreCase)))
            return true;
        return WindowIdentity.IsHelper(icon.Exe) && WindowIdentity.SameAppTree(icon.Exe, path);
    }
    // Clic sur l'icône, comme l'explorateur : version 4 = coordonnées dans wParam, (message, uID) dans lParam ; sinon uID dans wParam,
    // message souris dans lParam. NIN_SELECT et WM_CONTEXTMENU n'existent qu'en version 4.
    internal static (uint Message, IntPtr WParam, IntPtr LParam)[] ClickMessages(TrayIcon icon, string kind, int x, int y)
    {
        uint[] events = kind switch
        {
            "left" => icon.Version >= 4 ? new[] { WmLButtonDown, WmLButtonUp, NinSelect } : new[] { WmLButtonDown, WmLButtonUp },
            "double" => new[] { WmLButtonDblClk, WmLButtonUp },
            "right" => icon.Version >= 4 ? new[] { WmRButtonDown, WmRButtonUp, WmContextMenu } : new[] { WmRButtonDown, WmRButtonUp },
            "key" => icon.Version >= 4 ? new[] { NinKeySelect } : new[] { WmLButtonDown, WmLButtonUp },
            _ => Array.Empty<uint>()
        };
        IntPtr point = PackPoint(x, y);
        return events.Select(e => icon.Version >= 4
            ? (icon.Callback, point, (IntPtr)(nint)((icon.Id << 16) | e))
            : (icon.Callback, (IntPtr)(nint)icon.Id, (IntPtr)(nint)e)).ToArray();
    }
    // Décision pure : tout message est relayé à l'explorateur (WM_COMMAND, WM_SETTINGCHANGE, WM_HOTKEY, WM_SYSCOMMAND, messages privés…),
    // sauf ceux qui gèrent notre propre fenêtre (création, destruction, position, taille, activation, minuterie, peinture, focus),
    // WM_COPYDATA (traité à part) et la diffusion TaskbarCreated.
    internal static bool ShouldForward(uint message, uint taskbarCreated)
    {
        if (taskbarCreated != 0 && message == taskbarCreated)
            return false;
        switch (message)
        {
            case 0x0001: // WM_CREATE
            case 0x0002: // WM_DESTROY
            case 0x0003: // WM_MOVE
            case 0x0005: // WM_SIZE
            case 0x0006: // WM_ACTIVATE
            case 0x0007: // WM_SETFOCUS
            case 0x0008: // WM_KILLFOCUS
            case 0x000A: // WM_ENABLE
            case 0x000F: // WM_PAINT
            case 0x0010: // WM_CLOSE
            case 0x0014: // WM_ERASEBKGND
            case 0x0018: // WM_SHOWWINDOW
            case 0x001C: // WM_ACTIVATEAPP
            case 0x0020: // WM_SETCURSOR
            case 0x0021: // WM_MOUSEACTIVATE
            case 0x0024: // WM_GETMINMAXINFO
            case 0x0046: // WM_WINDOWPOSCHANGING
            case 0x0047: // WM_WINDOWPOSCHANGED
            case 0x004A: // WM_COPYDATA
            case 0x0081: // WM_NCCREATE
            case 0x0082: // WM_NCDESTROY
            case 0x0083: // WM_NCCALCSIZE
            case 0x0084: // WM_NCHITTEST
            case 0x0085: // WM_NCPAINT
            case 0x0086: // WM_NCACTIVATE
            case 0x0113: // WM_TIMER
                return false;
        }
        return true;
    }
}

// Fenêtre "Shell_TrayWnd" cachée : observe les WM_COPYDATA des icônes et relaie tout, inchangé, à la vraie barre de l'explorateur.
internal sealed class TrayHost : IDisposable
{
    delegate IntPtr WndProcDelegate(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WndClass
    {
        public uint Size, Style;
        public IntPtr Proc;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string? Menu, Name;
        public IntPtr SmallIcon;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Msg
    {
        public IntPtr Window;
        public uint Message;
        public IntPtr WParam, LParam;
        public uint Time;
        public int X, Y;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct CopyData
    {
        public UIntPtr Kind;
        public uint Size;
        public IntPtr Data;
    }
    const string ClassName = "Shell_TrayWnd";
    const uint WmDestroy = 2, WmClose = 0x10, WmMouseActivate = 0x21, WmWindowPosChanging = 0x46, WmWindowPosChanged = 0x47,
        WmCopyData = 0x4A, WmCommand = 0x111, WmUser = 0x400;
    static readonly WndProcDelegate proc = WindowProc;
    static TrayHost? current;
    static int users;
    [ThreadStatic] static TrayHost? threadHost;
    static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    volatile bool cancelled;
    internal static TrayHost? Current => current;
    readonly Dictionary<(long, uint), TrayIcon> icons = new();
    readonly object gate = new();
    readonly ManualResetEventSlim started = new(false);
    Thread? thread;
    IntPtr window, explorer;
    bool asserting, disposed;
    // Antirebond (~100 ms, coup unique) des changements d'icônes, puis second TaskbarCreated 3 s après le démarrage : aucun sondage.
    readonly Timer changeTimer, replayTimer;
    internal event Action? Changed;
    TrayHost()
    {
        changeTimer = new Timer(_ => RaiseChanged(), null, Timeout.Infinite, Timeout.Infinite);
        replayTimer = new Timer(_ => Replay(), null, Timeout.Infinite, Timeout.Infinite);
    }
    void Touch()
    {
        try
        {
            changeTimer.Change(100, Timeout.Infinite);
        }
        catch (ObjectDisposedException) { /* Arrêt en cours. */ }
    }
    void RaiseChanged()
    {
        if (disposed)
            return;
        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex) { Store.Log("Icônes de notification : " + ex.Message); }
    }
    // Une diffusion au démarrage de l'hôte (Run) et un rejeu à +3 s ; jamais lors d'un rafraîchissement de la liste.
    static void Rebroadcast()
    {
        if (TaskbarCreated != 0)
            PostMessage((IntPtr)0xFFFF, TaskbarCreated, IntPtr.Zero, IntPtr.Zero);
    }
    void Replay()
    {
        if (!disposed)
            Rebroadcast();
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WndClass data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool UnregisterClass(string name, IntPtr instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(uint exStyle, string name, string title, uint style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessage(out Msg message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref Msg message);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref Msg message);
    [DllImport("user32.dll")] static extern void PostQuitMessage(int code);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam,
        IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string? name, string? title);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout,
        out IntPtr result);
    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] static extern IntPtr CopyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr change);

    // Démarre l'hôte une seule fois pour tout le processus (WINLESTIA_NO_TRAYHOST=1 le désactive).
    internal static TrayHost? Acquire()
    {
        if (Environment.GetEnvironmentVariable("WINLESTIA_NO_TRAYHOST") == "1")
            return null;
        if (current != null)
        {
            users++;
            return current;
        }
        var host = Start();
        users = host != null ? 1 : 0;
        return host;
    }
    // Compté (thread UI) : l'hôte s'arrête quand le dernier utilisateur (barre remplacée, Coordinator) le relâche.
    internal static void Release(TrayHost? host)
    {
        if (host == null || --users > 0)
            return;
        users = 0;
        host.Dispose();
    }

    // Échec = fonctionnalité absente : le bureau et l'explorateur ne sont jamais touchés.
    internal static TrayHost? Start()
    {
        try
        {
            var host = new TrayHost();
            host.thread = new Thread(host.Run) { IsBackground = true, Name = "TrayHost" };
            host.thread.SetApartmentState(ApartmentState.STA);
            host.thread.Start();
            if (!host.started.Wait(3000) || host.window == IntPtr.Zero)
            {
                host.cancelled = true;
                host.Dispose();
                Store.Log("Icônes de notification : fenêtre indisponible.");
                return null;
            }
            return host;
        }
        catch (Exception ex)
        {
            Store.Log("Icônes de notification : " + ex);
            return null;
        }
    }
    void Run()
    {
        IntPtr instance = GetModuleHandle(null);
        bool registered = false;
        // L'instance est publiée avant que la fenêtre existe : aucun WM_COPYDATA ne voit un hôte absent.
        threadHost = this;
        current = this;
        try
        {
            if (cancelled)
                return;
            var data = new WndClass
            {
                Size = (uint)Marshal.SizeOf<WndClass>(),
                Proc = Marshal.GetFunctionPointerForDelegate(proc),
                Instance = instance,
                Name = ClassName
            };
            registered = RegisterClassEx(ref data) != 0;
            if (!registered || cancelled)
                return;
            // Fenêtre jamais affichée : WS_POPUP sans WS_VISIBLE, outil, sans activation, topmost pour passer avant l'explorateur.
            window = CreateWindowEx(0x80 | 0x08000000 | 0x8, ClassName, "", 0x80000000, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero,
                instance, IntPtr.Zero);
            if (window == IntPtr.Zero)
                return;
            // Laisse passer les WM_COPYDATA des programmes de niveau d'intégrité supérieur (comme la vraie barre).
            ChangeWindowMessageFilterEx(window, WmCopyData, 1, IntPtr.Zero);
            Assert();
            SyncRect();
            if (FindWindow(ClassName, null) != window)
                Store.Log("Icônes de notification : notre fenêtre n'est pas la première Shell_TrayWnd.");
        }
        catch (Exception ex)
        {
            Store.Log("Icônes de notification : " + ex);
        }
        finally
        {
            if (window == IntPtr.Zero || cancelled)
                ClearCurrent();
            started.Set();
        }
        if (window == IntPtr.Zero || cancelled)
        {
            if (window != IntPtr.Zero)
                DestroyWindow(window);
            if (registered)
                UnregisterClass(ClassName, instance);
            return;
        }
        // Les applications déjà lancées réenregistrent leurs icônes ; elles passent par notre fenêtre puis par l'explorateur.
        // Un second envoi 3 s plus tard rattrape celles qui n'étaient pas encore prêtes. Les applications élevées ne réenregistrent
        // pas (UIPI) sauf si elles autorisent la diffusion ; le filtre ci-dessus ne couvre que WM_COPYDATA vers notre fenêtre.
        Rebroadcast();
        replayTimer.Change(3000, Timeout.Infinite);
        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
        UnregisterClass(ClassName, instance);
    }
    void ClearCurrent()
    {
        if (ReferenceEquals(current, this))
            current = null;
    }
    void Assert()
    {
        if (asserting || window == IntPtr.Zero)
            return;
        asserting = true;
        try
        {
            // HWND_TOPMOST, sans déplacer, redimensionner, activer ni afficher.
            SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x400);
        }
        finally { asserting = false; }
    }
    IntPtr ExplorerWindow()
    {
        if (explorer != IntPtr.Zero && IsWindow(explorer) && TaskbarNative.ClassName(explorer) == ClassName
            && explorer != window && !Native.Owns(explorer))
            return explorer;
        explorer = IntPtr.Zero;
        foreach (var bar in TaskbarNative.ExplorerBars())
            if (bar != window && TaskbarNative.ClassName(bar) == ClassName)
            {
                explorer = bar;
                break;
            }
        return explorer;
    }
    // Un seul envoi, jamais rejoué après un délai dépassé (un NIM_ADD serait dupliqué). Rejoué une fois, après redécouverte de la barre
    // de l'explorateur, seulement si la fenêtre cible a disparu (périmée). absent = aucune barre explorateur trouvée.
    bool TryForward(uint message, IntPtr wParam, IntPtr lParam, out IntPtr result, out bool absent, uint timeout = 1000)
    {
        result = IntPtr.Zero;
        absent = false;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var target = IntPtr.Zero;
            try
            {
                target = ExplorerWindow();
                if (target == IntPtr.Zero)
                {
                    absent = true;
                    return false;
                }
                // SMTO_ABORTIFHUNG : un explorateur bloqué ne fige pas les applications qui notifient.
                if (SendMessageTimeout(target, message, wParam, lParam, 0x2, timeout, out result) != IntPtr.Zero)
                    return true;
            }
            catch (Exception) { /* Traité comme un échec. */ }
            result = IntPtr.Zero;
            explorer = IntPtr.Zero;
            if (target == IntPtr.Zero || IsWindow(target))
                return false;
        }
        return false;
    }
    long lastFailureLog;
    void LogForwardFailure(uint message)
    {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref lastFailureLog) < 30000 && lastFailureLog != 0)
            return;
        Interlocked.Exchange(ref lastFailureLog, now);
        Store.Log("Icônes de notification : relais à l'explorateur échoué (message 0x" + message.ToString("X") + ").");
    }
    // Même rectangle que la barre de l'explorateur, toujours masquée et sans activation.
    void SyncRect()
    {
        try
        {
            var target = ExplorerWindow();
            if (target == IntPtr.Zero || window == IntPtr.Zero || !GetWindowRect(target, out var r))
                return;
            SetWindowPos(window, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x4 | 0x10 | 0x80);
        }
        catch (Exception) { /* Cosmétique : sans effet sur le relais. */ }
    }
    // Message relayé tel quel, résultat de l'explorateur renvoyé ; 0 si l'explorateur est absent ou bloqué.
    IntPtr HandlePrivate(uint message, IntPtr wParam, IntPtr lParam)
    {
        if (!TryForward(message, wParam, lParam, out var result, out bool absent, 500))
        {
            if (!absent)
                LogForwardFailure(message);
            return IntPtr.Zero;
        }
        return result;
    }
    bool Parse(IntPtr lParam, out int message, out TrayIcon icon, out uint flags)
    {
        message = 0;
        icon = null!;
        flags = 0;
        try
        {
            var copy = Marshal.PtrToStructure<CopyData>(lParam);
            if (copy.Kind != (UIntPtr)1 || copy.Size < TrayProtocol.MinimumSize || copy.Size > 4096 || copy.Data == IntPtr.Zero)
                return false;
            var bytes = new byte[copy.Size];
            Marshal.Copy(copy.Data, bytes, 0, bytes.Length);
            if (!TrayProtocol.TryParse(bytes, out message, out icon, out flags))
                return false;
            GetWindowThreadProcessId(icon.Window, out uint pid);
            icon.Pid = pid;
            icon.Started = StartedAt(pid);
            if (message == TrayProtocol.Add)
            {
                icon.Exe = TaskbarNative.ProcessImagePath(pid);
                if (WindowIdentity.IsHelper(icon.Exe))
                    icon.Ancestor = WindowIdentity.AncestorExe(pid, icon.Exe);
            }
            return true;
        }
        catch (Exception ex)
        {
            Store.Log("Icônes de notification : " + ex.Message);
            return false;
        }
    }
    // WM_COPYDATA : l'icône n'est enregistrée qu'après un relais réussi (ou sans explorateur).
    IntPtr HandleCopyData(uint message, IntPtr wParam, IntPtr lParam)
    {
        bool parsed = Parse(lParam, out int nim, out var icon, out uint flags);
        // Le HICON appartient à l'expéditeur, bloqué dans SendMessage : copié avant le relais, détruit quand il n'est plus référencé.
        if (parsed && (nim == TrayProtocol.Add || nim == TrayProtocol.Modify) && (flags & TrayProtocol.FlagIcon) != 0
            && icon.RawIcon != IntPtr.Zero)
            icon.Icon = CopyIcon(icon.RawIcon);
        bool forwarded = TryForward(message, wParam, lParam, out var result, out bool absent);
        // Conservée même si l'explorateur refuse ou est absent : la liste décrit ce que les applications ont demandé.
        if (parsed)
        {
            bool changed;
            lock (gate)
            {
                // Purge après Apply : un NIM_MODIFY à GUID peut rattacher l'icône dont la fenêtre vient d'être détruite.
                bool applied = TrayProtocol.Apply(icons, nim, icon, flags, Free, IsWindow);
                if (!applied && icon.Icon != IntPtr.Zero)
                    Free(icon.Icon);
                changed = Prune() | applied;
            }
            if (changed)
                Touch();
        }
        if (forwarded)
            return result;
        if (!absent)
        {
            LogForwardFailure(message);
            return IntPtr.Zero;
        }
        // Sans explorateur : barre autonome, les messages d'icônes réussissent (comme ManagedShell).
        try
        {
            return Marshal.ReadIntPtr(lParam) == (IntPtr)1 ? (IntPtr)1 : IntPtr.Zero;
        }
        catch (Exception) { return IntPtr.Zero; }
    }
    static IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        var host = threadHost ?? current;
        try
        {
            if (message == TaskbarCreated && TaskbarCreated != 0)
            {
                host?.Assert();
                host?.SyncRect();
                return DefWindowProc(hwnd, message, wParam, lParam);
            }
            switch (message)
            {
                case WmClose:
                    DestroyWindow(hwnd);
                    return IntPtr.Zero;
                case WmDestroy:
                    PostQuitMessage(0);
                    return IntPtr.Zero;
                case WmMouseActivate:
                    return (IntPtr)3;
                case WmWindowPosChanging when lParam != IntPtr.Zero:
                    int flagsAt = IntPtr.Size * 2 + 16;
                    Marshal.WriteInt32(lParam, flagsAt, Marshal.ReadInt32(lParam, flagsAt) & ~0x40);
                    break;
                case WmWindowPosChanged:
                    host?.Assert();
                    break;
                case WmCopyData when host != null:
                    return host.HandleCopyData(message, wParam, lParam);
                case var m when host != null && TrayProtocol.ShouldForward(m, TaskbarCreated):
                    return host.HandlePrivate(message, wParam, lParam);
            }
        }
        catch (Exception) { /* La procédure de fenêtre ne doit jamais lever. */ }
        return DefWindowProc(hwnd, message, wParam, lParam);
    }
    static void Free(IntPtr icon)
    {
        try
        {
            DestroyIcon(icon);
        }
        catch (Exception) { /* Poignée déjà invalide. */ }
    }
    // Retire les icônes dont la fenêtre n'existe plus ; appelé sous le verrou, à l'arrivée d'un message seulement.
    bool Prune() => TrayProtocol.RemoveDead(icons, i => TrayProtocol.Retained(i, WindowPid, StartedAt), Free);
    static bool Alive(TrayIcon icon) => TrayProtocol.Alive(icon, WindowPid, StartedAt);
    static uint WindowPid(IntPtr window) => IsWindow(window) && GetWindowThreadProcessId(window, out uint pid) != 0 ? pid : 0;
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32.dll")]
    static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel,
        out long user);
    static long Running(IntPtr process) =>
        GetExitCodeProcess(process, out uint code) && code == 259 && GetProcessTimes(process, out long created, out _, out _, out _)
            ? created : 0;
    internal static long StartedAt(uint pid)
    {
        IntPtr handle = pid == 0 ? IntPtr.Zero : OpenProcess(0x1000, false, pid);
        if (handle == IntPtr.Zero)
            return 0;
        try
        {
            return Running(handle);
        }
        finally { CloseHandle(handle); }
    }
    // Poignée qui réserve le PID jusqu'à Unpin, si c'est toujours le même processus ; zéro sinon.
    internal static IntPtr Pin(uint pid, long started)
    {
        IntPtr handle = started == 0 ? IntPtr.Zero : OpenProcess(0x1001, false, pid);
        if (handle == IntPtr.Zero || Running(handle) == started)
            return handle;
        CloseHandle(handle);
        return IntPtr.Zero;
    }
    internal static void Unpin(IntPtr handle) => CloseHandle(handle);
    // Une application plantée n'envoie aucun message : la liste est revérifiée quand l'interface la relit.
    internal bool PruneDead()
    {
        lock (gate)
            return Prune() | icons.Values.Any(i => i.Listed && !Alive(i));
    }
    internal TrayInfo[] Snapshot()
    {
        lock (gate)
            return icons.Values.Where(i => i.Listed = Alive(i))
                .Select(i => new TrayInfo(i.Key, i.Tip, i.Exe, i.Pid, i.Hidden, i.IconRev, i.Icon != IntPtr.Zero)).ToArray();
    }
    // Processus propriétaire d'une icône, pour l'arrêter ; faux s'il n'est pas identifié avec certitude.
    internal bool Owner(string key, out uint pid, out long started)
    {
        TrayIcon? icon;
        lock (gate)
            icon = icons.Values.FirstOrDefault(i => i.Key == key);
        bool sure = icon != null && TrayProtocol.SameOwner(icon, WindowPid, StartedAt);
        pid = sure ? icon!.Pid : 0;
        started = sure ? icon!.Started : 0;
        return sure;
    }
    internal void Refresh()
    {
        lock (gate)
            Prune();
        RaiseChanged();
    }
    // Clé de la première icône vivante du programme (vide si aucune).
    internal string KeyFor(string path, uint pid = 0)
    {
        lock (gate)
            return icons.Values.FirstOrDefault(i => Alive(i) && TrayProtocol.Owns(i, path, pid))?.Key ?? "";
    }
    // Dessine l'icône dans un PNG nommé d'après le hachage de ses pixels : une icône inchangée n'est ni ré-encodée ni réécrite.
    // Renvoie le fichier, ou null si l'icône a changé ou disparu entre-temps.
    internal string? RenderIcon(string key, int rev, string directory)
    {
        System.Windows.Media.Imaging.BitmapSource bitmap;
        lock (gate)
        {
            var icon = icons.Values.FirstOrDefault(i => i.Key == key);
            if (icon == null || icon.Icon == IntPtr.Zero || icon.IconRev != rev)
                return null;
            bitmap = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Icon, System.Windows.Int32Rect.Empty,
                System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        }
        bitmap.Freeze();
        int stride = (bitmap.PixelWidth * bitmap.Format.BitsPerPixel + 7) / 8;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels))[..16];
        string file = System.IO.Path.Combine(directory, "tray-" + bitmap.PixelWidth + "x" + bitmap.PixelHeight + "-" + hash + ".png");
        if (new System.IO.FileInfo(file) is { Exists: true, Length: > 0 })
            return file;
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        // Écriture dans un fichier temporaire puis renommage atomique : le nom définitif n'existe jamais à moitié écrit
        // (une deuxième clé de même contenu ou QML ne peut pas lire un PNG tronqué).
        string temp = file + "." + Environment.CurrentManagedThreadId + ".tmp";
        try
        {
            using (var stream = System.IO.File.Create(temp))
                encoder.Save(stream);
            System.IO.File.Move(temp, file, true);
        }
        finally
        {
            Safe.Try(() => System.IO.File.Delete(temp));
        }
        return file;
    }
    // Clic gauche, droit ou double : mêmes messages que l'explorateur. x, y : ancre en pixels écran.
    internal bool Click(string key, string kind, int x, int y)
    {
        TrayIcon? icon;
        lock (gate)
            icon = icons.Values.FirstOrDefault(i => i.Key == key);
        return icon != null && Send(icon, kind, x, y);
    }
    bool Send(TrayIcon icon, string kind, int x, int y)
    {
        if (!Alive(icon))
        {
            Refresh();
            return false;
        }
        if (icon.Callback == 0)
            return false;
        var messages = TrayProtocol.ClickMessages(icon, kind, x, y);
        if (messages.Length == 0)
            return false;
        // Comme l'explorateur : l'application doit pouvoir prendre le premier plan pour que son menu reste ouvert.
        if (kind != "double")
        {
            GetWindowThreadProcessId(icon.Window, out uint targetPid);
            AllowSetForegroundWindow(targetPid != 0 ? targetPid : icon.Pid);
            TaskbarNative.SetForegroundWindow(icon.Window);
        }
        bool posted = true;
        foreach (var m in messages)
            if (!PostMessage(icon.Window, m.Message, m.WParam, m.LParam))
            {
                posted = false;
                Store.Log("Icônes de notification : PostMessage 0x" + m.Message.ToString("X") + " échoué (erreur "
                    + Marshal.GetLastWin32Error() + ", PID " + icon.Pid + ").");
                break;
            }
        return posted;
    }
    // Menu contextuel de la première icône vivante d'un programme (Ctrl+F2) ; faux si aucune icône n'est connue.
    internal bool ShowMenu(string path, int x, int y, uint pid = 0)
    {
        TrayIcon[] snapshot;
        lock (gate)
            snapshot = icons.Values.ToArray();
        foreach (var icon in snapshot)
            if (TrayProtocol.Owns(icon, path, pid) && Send(icon, "right", x, y))
                return true;
        return false;
    }
    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        try
        {
            changeTimer.Dispose();
            replayTimer.Dispose();
            if (window != IntPtr.Zero)
                PostMessage(window, WmClose, IntPtr.Zero, IntPtr.Zero);
            thread?.Join(2000);
        }
        catch (Exception) { /* Arrêt best effort : le thread est en arrière-plan. */ }
        lock (gate)
        {
            foreach (var icon in icons.Values)
                if (icon.Icon != IntPtr.Zero)
                    Free(icon.Icon);
            icons.Clear();
        }
        ClearCurrent();
    }
}
