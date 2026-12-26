// language: C# 12, file: QtShellBridge.AltTab.cs, target: Windows 11 / .NET 8, session Alt+Tab : liste, sélection, activation
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using System.Windows.Threading;
namespace PanneauxGlass;

// Ce que le frontend reçoit pour chaque fenêtre.
internal sealed record AltTabItem(
    [property: JsonPropertyName("hwnd")] string Hwnd,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("app")] string App,
    [property: JsonPropertyName("iconId")] string IconId,
    [property: JsonPropertyName("w")] int W,
    [property: JsonPropertyName("h")] int H,
    [property: JsonPropertyName("minimized")] bool Minimized);

internal sealed partial class QtShellBridge
{
    // Relâché avant ce délai, Alt+Tab revient à la fenêtre précédente sans rien afficher.
    const int AltTabShowMs = 100, AltTabCheckMs = 150, AltTabNoUiMs = 1500;

    sealed class AltTabLive
    {
        public long Id, ShownAt;
        public required AltTabSelection Selection;
        public required AltTabRaw[] Windows;
        public List<AltTabItem>? Items;      // construits à l'affichage seulement : un appui bref n'attend rien
        public readonly HashSet<long> Closing = new();
        public bool Sticky, Pushed, Acknowledged;
        public int Revision, Delivered;
        public string Screen = "";
    }

    AltTabLive? altTab;
    long altTabId = Environment.TickCount64;
    object? altTabClosed;          // « fermé » à livrer au prochain échange
    bool altTabDirty;
    DispatcherTimer? altTabShow, altTabCheck;
    readonly Dictionary<string, Entry> altTabIcons = new();

    internal bool AltTabBlocked => sessionLocked || IsLocked;

    // Commandes du clavier (thread d'interface, dans l'ordre des touches).
    internal void OnAltTab(AltTabCommand command)
    {
        if (disposed)
            return;
        if (command.Action == AltTabAction.Start)
        {
            try
            {
                StartAltTab(command);
            }
            catch (Exception ex)
            {
                AbortAltTab(ex);
            }
            return;
        }
        var live = altTab;
        if (live == null)
            return;
        switch (command.Action)
        {
            case AltTabAction.Next or AltTabAction.Right:
                live.Selection.Step(1);
                break;
            case AltTabAction.Previous or AltTabAction.Left:
                live.Selection.Step(-1);
                break;
            case AltTabAction.Up:
                live.Selection.Step(-1);
                break;
            case AltTabAction.Down:
                live.Selection.Step(1);
                break;
            case AltTabAction.Commit:
                CommitAltTab(false);
                return;
            case AltTabAction.Cancel:
                FinishAltTab(false);
                return;
            case AltTabAction.Close:
                CloseAltTabWindow(live, live.Selection.Current);
                return;
            default:
                return;
        }
        PushAltTab();
    }

    void StartAltTab(AltTabCommand command)
    {
        FinishAltTab(false);
        var shellPids = new HashSet<uint> { (uint)Environment.ProcessId, System.Threading.Volatile.Read(ref frontendWindowPid) };
        var windows = AltTabList.Order(AltTabWindows.Read(), shellPids, owner.RecentWindows(), command.Foreground);
        if (windows.Length == 0)
        {
            owner.EndAltTab();
            return;
        }
        bool listed = windows[0].Hwnd == AltTabWindows.RootOwner(command.Foreground) || windows[0].Hwnd == command.Foreground;
        altTab = new AltTabLive
        {
            Id = ++altTabId,
            Selection = new AltTabSelection(windows.Select(w => w.Hwnd), listed, command.Reverse),
            Windows = windows,
            Sticky = command.Sticky,
            Screen = AltTabWindows.MonitorName(command.Foreground),
            Revision = 1
        };
        altTabShow ??= NewAltTabTimer(AltTabShowMs, () =>
        {
            altTabShow!.Stop();
            ShowAltTab();
        });
        altTabCheck ??= NewAltTabTimer(AltTabCheckMs, CheckAltTab);
        altTabShow.Start();
        altTabCheck.Start();
    }

    // Une session que le moteur ne sait pas tenir ne doit pas garder le clavier.
    void AbortAltTab(Exception ex)
    {
        Store.Log("Alt+Tab : " + ex.Message);
        FinishAltTab(false);
        owner.EndAltTab();
    }

    DispatcherTimer NewAltTabTimer(int ms, Action tick)
    {
        var created = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(ms) };
        created.Stop();
        created.Tick += (_, _) => Safe.Try(tick);
        return created;
    }

    List<AltTabItem> AltTabItems(AltTabRaw[] windows)
    {
        var apps = TaskbarNative.Applications().GroupBy(a => a.Handle.ToInt64()).ToDictionary(g => g.Key, g => g.First());
        var owners = new Dictionary<long, string>();
        foreach (var pair in dockWindows)
            foreach (var w in pair.Value)
                owners.TryAdd(w.Hwnd, pair.Key);
        altTabIcons.Clear();
        var items = new List<AltTabItem>(windows.Length);
        foreach (var w in windows)
        {
            string path = apps.TryGetValue(w.Hwnd, out var app) ? app.Path : TaskbarNative.ProcessImagePath(w.Pid);
            string name = app?.DisplayName ?? "", icon = "";
            if (owners.TryGetValue(w.Hwnd, out var id) && dockEntries.TryGetValue(id, out var entry))
                (name, icon) = (entry.Name, id);
            else if (path.Length > 0)
            {
                icon = "alt:" + path;
                altTabIcons[icon] = new Entry { Id = icon, Name = icon, Target = path, IconPath = path };
            }
            if (string.IsNullOrWhiteSpace(name))
                name = Path.GetFileNameWithoutExtension(path);
            var (width, height) = AltTabWindows.Size(w.Hwnd);
            items.Add(new AltTabItem(w.Hwnd.ToString(), w.Title, name, icon, width, height, w.Minimized));
        }
        return items;
    }

    void ShowAltTab()
    {
        if (altTab is not { Pushed: false } live)
            return;
        try
        {
            live.Items = AltTabItems(live.Windows.Where(w => live.Selection.Items.Contains(w.Hwnd)).ToArray());
        }
        catch (Exception ex)
        {
            AbortAltTab(ex);
            return;
        }
        live.Pushed = true;
        live.ShownAt = Environment.TickCount64;
        // Le frontend est autorisé à passer devant, sans jamais prendre le focus.
        if (frontendWindowPid > 0)
            AllowSetForegroundWindow(frontendWindowPid);
        PushAltTab();
    }

    void PushAltTab()
    {
        if (altTab is not { Pushed: true })
            return;
        altTabDirty = true;
        wake.Set();
    }

    // Une réponse porte au plus un état ; la liste n'y figure que si elle a changé.
    object? TakeAltTab()
    {
        var closed = altTabClosed;
        altTabClosed = null;
        if (!altTabDirty || altTab is not { Items: { } list } live)
            return closed;
        altTabDirty = false;
        var items = live.Delivered == live.Revision ? null : list.ToArray();
        live.Delivered = live.Revision;
        return new
        {
            id = live.Id,
            open = true,
            index = live.Selection.Index,
            sticky = live.Sticky,
            screen = live.Screen,
            items
        };
    }

    // `release` : la fin vient d'ailleurs que du clavier, qui doit alors être rendu.
    void FinishAltTab(bool release)
    {
        if (altTab is not { } live)
            return;
        altTab = null;
        altTabDirty = false;
        altTabShow?.Stop();
        altTabCheck?.Stop();
        if (release)
            owner.EndAltTab();
        if (live.Pushed)
        {
            altTabClosed = new
            {
                id = live.Id,
                open = false
            };
            wake.Set();
        }
    }

    void CommitAltTab(bool release)
    {
        long target = altTab?.Selection.Current ?? 0;
        FinishAltTab(release);
        if (target != 0 && !AltTabWindows.Activate(target))
            Store.Log("Alt+Tab : Windows a refusé de passer la fenêtre au premier plan.");
    }

    void CloseAltTabWindow(AltTabLive live, long window)
    {
        ShowAltTab();
        live.Closing.Add(window);
        owner.AltTabClosing();
        if (WindowOverview.Act(window, "close") is { } error)
            Store.Log("Alt+Tab : " + error);
    }

    // Pendant une session seulement : fenêtres parties (demande de fermeture aboutie, ou d'elles-mêmes) et interface absente.
    void CheckAltTab()
    {
        if (altTab is not { } live)
            return;
        if (live.Sticky && live.Pushed && !live.Acknowledged && Environment.TickCount64 - live.ShownAt > AltTabNoUiMs)
        {
            // Mode persistant sans rien à l'écran : le clavier ne doit pas rester pris.
            FinishAltTab(true);
            return;
        }
        var gone = live.Selection.Items.Where(AltTabWindows.Gone).ToArray();
        if (gone.Length == 0)
            return;
        foreach (long window in gone)
        {
            live.Selection.Remove(window);
            live.Items?.RemoveAll(i => i.Hwnd == window.ToString());
            live.Closing.Remove(window);
        }
        live.Revision++;
        if (live.Selection.Count == 0)
            FinishAltTab(true);
        else
            PushAltTab();
    }

    // Frontend disparu : rien n'est activé, le clavier est rendu.
    void AltTabLost()
    {
        FinishAltTab(true);
        altTabClosed = null;
    }

    [BridgeAction("altTabAct")]
    void OnAltTabAct(BridgeCall c)
    {
        if (altTab is not { Pushed: true } live || Text(c.Args, "id") != live.Id.ToString())
            return;
        long.TryParse(Text(c.Args, "hwnd"), out long window);
        switch (Text(c.Args, "action"))
        {
            case "shown":
                live.Acknowledged = true;
                break;
            case "hover" when live.Selection.Select(window):
                PushAltTab();
                break;
            case "commit" when live.Selection.Select(window):
                CommitAltTab(true);
                break;
            case "close" when live.Selection.Items.Contains(window):
                CloseAltTabWindow(live, window);
                break;
            case "cancel":
                FinishAltTab(true);
                break;
            case "unavailable":
                // Sans affichage, le mode maintenu continue au clavier ; le mode persistant est abandonné.
                live.Acknowledged = true;
                if (live.Sticky)
                    FinishAltTab(true);
                break;
        }
    }
}

// Lecture et activation Win32 de la liste Alt+Tab (tous les moniteurs, fenêtres réduites comprises).
internal static class AltTabWindows
{
    delegate bool EnumProc(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr window, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr window, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint thread, uint to, bool attach);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int size);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Native.Point point, uint flags);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfo
    {
        public uint Size; public Native.Rect Monitor, Work; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Native.Rect rect);
    internal static (int, int) Size(long window) =>
        GetWindowRect(new IntPtr(window), out var r) ? (r.Right - r.Left, r.Bottom - r.Top) : (0, 0);

    internal static long RootOwner(long window) => GetAncestor(new IntPtr(window), 3).ToInt64();

    static long Representative(IntPtr window) => AltTabList.Representative(GetAncestor(window, 3).ToInt64(),
        h => GetLastActivePopup(new IntPtr(h)).ToInt64(), h => IsWindowVisible(new IntPtr(h)),
        h => AltTabList.AppLike(GetWindowLongPtr(new IntPtr(h), -20).ToInt64()));

    internal static List<AltTabRaw> Read()
    {
        var result = new List<AltTabRaw>();
        var text = new StringBuilder(512);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h))
                return true;
            text.Clear();
            GetWindowTextW(h, text, text.Capacity);
            string title = text.ToString();
            text.Clear();
            GetClassNameW(h, text, text.Capacity);
            string name = text.ToString();
            GetWindowThreadProcessId(h, out uint pid);
            bool cloaked = DwmGetWindowAttribute(h, 14, out int c, 4) == 0 && c != 0;
            result.Add(new AltTabRaw(h.ToInt64(), title, name, pid, GetWindowLongPtr(h, -20).ToInt64(), true, cloaked,
                Representative(h), TaskbarNative.IsIconic(h)));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    internal static bool Gone(long window) => !IsWindow(new IntPtr(window)) || !IsWindowVisible(new IntPtr(window));

    internal static string MonitorName(long window)
    {
        IntPtr monitor = window != 0 && IsWindow(new IntPtr(window)) ? MonitorFromWindow(new IntPtr(window), 2) : IntPtr.Zero;
        if (monitor == IntPtr.Zero)
        {
            Native.GetCursorPos(out var mouse);
            monitor = MonitorFromPoint(new Native.Point { X = mouse.X, Y = mouse.Y }, 2);
        }
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfoW(monitor, ref info) ? info.Device : "";
    }

    // Restaure seulement une fenêtre réduite (une fenêtre agrandie le reste), active, puis vérifie. Une fenêtre figée n'est jamais
    // rattachée à notre file de saisie.
    internal static bool Activate(long window)
    {
        var handle = new IntPtr(window);
        if (!IsWindow(handle))
            return true;
        if (TaskbarNative.IsIconic(handle))
            ShowWindowAsync(handle, 9);
        IntPtr target = GetLastActivePopup(handle);
        if (!IsWindowVisible(target))
            target = handle;
        // Windows accorde le premier plan au processus qui a produit la dernière saisie.
        keybd_event(0xE8, 0, 0, UIntPtr.Zero);
        keybd_event(0xE8, 0, 2, UIntPtr.Zero);
        SetForegroundWindow(target);
        bool Reached()
        {
            IntPtr now = GetForegroundWindow();
            return now == target || now != IntPtr.Zero && GetAncestor(now, 3) == GetAncestor(handle, 3);
        }
        if (Reached())
            return true;
        IntPtr front = GetForegroundWindow();
        if (IsHungAppWindow(target) || front != IntPtr.Zero && IsHungAppWindow(front))
            return false;
        uint current = GetCurrentThreadId(), other = front == IntPtr.Zero ? 0 : GetWindowThreadProcessId(front, out _);
        bool attached = other != 0 && other != current && AttachThreadInput(current, other, true);
        try
        {
            BringWindowToTop(target);
            SetForegroundWindow(target);
        }
        finally
        {
            if (attached)
                AttachThreadInput(current, other, false);
        }
        return Reached();
    }
}
