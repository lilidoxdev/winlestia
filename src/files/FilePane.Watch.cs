// Surveillance du dossier du volet (numéro de message propre à chaque volet) et conservation de la sélection et du défilement.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

internal sealed partial class FilePane
{
    // Regroupe les notifications du système de fichiers d'une même rafale.
    const int BurstFlushMs = 100;
    // ---- notifications de changement du shell ----

    internal const int WmChange = 0x8000 + 0x57;                                   // WM_APP + n, plus le numéro du volet
    const int RfInterrupt = 0x1, RfShell = 0x2, RfNewDelivery = 0x8000;
    // CREATE | DELETE | MKDIR | RMDIR | RENAMEITEM | RENAMEFOLDER | UPDATEITEM | UPDATEDIR | ATTRIBUTES
    const int Events = 0x2 | 0x4 | 0x8 | 0x10 | 0x1 | 0x20000 | 0x2000 | 0x1000 | 0x800;
    const int EvUpdateDir = 0x1000, EvRenameItem = 0x1, EvRenameFolder = 0x20000;
    const int MaxPendingEvents = 500;

    [StructLayout(LayoutKind.Sequential)]
    struct NotifyEntry
    {
        public IntPtr Pidl; [MarshalAs(UnmanagedType.Bool)] public bool Recursive;
    }
    [DllImport("shell32.dll")]
    static extern uint SHChangeNotifyRegister(IntPtr hwnd, int sources, int events, uint message, int count,
        ref NotifyEntry entries);
    [DllImport("shell32.dll")] static extern bool SHChangeNotifyDeregister(uint id);
    [DllImport("shell32.dll")] static extern IntPtr SHChangeNotification_Lock(IntPtr change, uint pid, out IntPtr pidls, out int events);
    [DllImport("shell32.dll")] static extern bool SHChangeNotification_Unlock(IntPtr handle);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHParseDisplayName(string name, IntPtr bind, out IntPtr pidl,
        uint attrsIn, out uint attrsOut);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool SHGetPathFromIDListW(IntPtr pidl, StringBuilder path);
    [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr pointer);

    // isolation des tests : les anciens auto-tests ops/dnd gardent des références FileItem qu'un rafraîchissement peut remplacer
    static readonly bool NoWatch = Environment.GetEnvironmentVariable("WINLESTIA_FILES_NOWATCH") == "1";
    internal static int WatchEvents, WatchBatches;                      // diagnostics (selftest)

    // Ne se réinscrit que si le dossier surveillé change (changement d'onglet, navigation) ; une seule inscription à la fois.
    internal void WatchFolder(string path)
    {
        if (shell.IsGone || !shell.HookReady || NoWatch)
            return;
        var slot = Watch;
        if (!slot.Begin(path, out int ticket))
            return;
        DropPending();
        var hwnd = shell.Hwnd;
        if (hwnd == IntPtr.Zero || path.Length == 0 || Places.IsPage(path) || path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("::", StringComparison.Ordinal))
            return;
        if (VirtualFolders.IsUnc(path))
        {
            // Résoudre un chemin réseau peut bloquer : hors du thread UI, abonnement ensuite si on y est toujours.
            _ = Task.Run(() =>
            {
                int hr = SHParseDisplayName(path, IntPtr.Zero, out var found, 0, out _);
                Dispatcher.BeginInvoke(() =>
                {
                    if (!shell.IsGone && hr == 0)
                        slot.Complete(ticket, path, () => Register(found));   // refusé si le volet a changé de dossier
                    if (found != IntPtr.Zero)
                        CoTaskMemFree(found);
                });
            });
            return;
        }
        IntPtr pidl = IntPtr.Zero;
        try
        {
            if (SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, out _) == 0)
                slot.Complete(ticket, path, () => Register(pidl));
        }
        catch (Exception ex) { App.CrashLog(ex); }
        finally { if (pidl != IntPtr.Zero) CoTaskMemFree(pidl); }
    }

    uint Register(IntPtr pidl)
    {
        if (pidl == IntPtr.Zero)
            return 0;
        var hwnd = shell.Hwnd;
        try
        {
            var entry = new NotifyEntry { Pidl = pidl, Recursive = false };
            return SHChangeNotifyRegister(hwnd, RfInterrupt | RfShell | RfNewDelivery, Events, (uint)(WmChange + Index), 1, ref entry);
        }
        catch (Exception ex) { App.CrashLog(ex); return 0; }
    }

    internal static void Unregister(uint id) => Safe.Try(() => SHChangeNotifyDeregister(id));

    static string? PathOf(IntPtr pidl)
    {
        if (pidl == IntPtr.Zero)
            return null;
        var sb = new StringBuilder(520);
        return SHGetPathFromIDListW(pidl, sb) ? sb.ToString() : null;
    }

    // ---- préservation de la sélection / du défilement ----

    internal sealed class ViewState
    {
        internal HashSet<string> Selected = new(StringComparer.OrdinalIgnoreCase); internal string? TopPath; internal double Offset;
    }
    ViewState? mutation; int mutationDepth;

    internal ScrollViewer? ListScroller()
    {
        if (VisualTreeHelper.GetChildrenCount(List) == 0)
            return null;
        DependencyObject d = List;
        for (int guard = 0; guard < 6 && d != null; guard++)
        {
            if (d is ScrollViewer sv)
                return sv;
            d = VisualTreeHelper.GetChildrenCount(d) > 0 ? VisualTreeHelper.GetChild(d, 0) : null!;
        }
        return null;
    }

    internal int Cols() => GridMode ? Math.Max(1, (int)((ListScroller()?.ViewportWidth ?? Cell.W) / Cell.W)) : 1;

    internal ViewState Capture()
    {
        var s = new ViewState();
        foreach (FileItem item in List.SelectedItems)
            s.Selected.Add(item.FullPath);
        var sv = ListScroller();
        if (sv != null)
        {
            s.Offset = sv.VerticalOffset;
            int index = Map.On ? Map.FirstAt(sv.VerticalOffset) : Pixels ? (int)(sv.VerticalOffset / Cell.H) * Cols()
                : (int)sv.VerticalOffset;
            if (index > 0 && index < List.Items.Count && List.Items[index] is FileItem top)
                s.TopPath = top.FullPath;
        }
        return s;
    }

    // keepScroll : ancre (la première ligne visible reste la première si elle existe encore) ou décalage brut.
    internal void Restore(ViewState s, Keep kind)
    {
        if (Tab is not { } tab)
            return;
        var items = tab.Items;
        if (s.Selected.Count > 0)
        {
            bool same = List.SelectedItems.Count == s.Selected.Count;
            if (same)
                foreach (FileItem it in List.SelectedItems)
                    if (!s.Selected.Contains(it.FullPath))
                    {
                        same = false;
                        break;
                    }
            if (!same)
                List.Select(items.Where(i => s.Selected.Contains(i.FullPath)).ToList());
        }
        if (kind == Keep.Selection || (s.Offset <= 0 && s.TopPath == null))
            return;
        var sv = ListScroller();
        if (sv == null)
            return;
        double target = s.Offset;
        if (kind == Keep.Anchor && s.TopPath != null)
        {
            int at = -1;
            for (int i = 0; i < items.Count; i++)
                if (string.Equals(items[i].FullPath, s.TopPath, StringComparison.OrdinalIgnoreCase))
                {
                    at = i;
                    break;
                }
            if (at >= 0)
                target = Map.On ? Map.Cell(at).Top - (Map.Of(at)?.First == at ? GroupMap.HeaderHeight : 0) : Pixels ? (at / Cols()) * Cell.H
                    : at;
        }
        if (Math.Abs(sv.VerticalOffset - target) < 0.5)
            return;
        // le panneau doit connaître la nouvelle étendue avant que le décalage soit borné
        List.UpdateLayout();
        sv.ScrollToVerticalOffset(target);
    }

    internal void OnMutating(FolderTab tab, Keep? kind)
    {
        if (kind != null)
            lastKeep = kind.Value;
        if (!ReferenceEquals(tab, Tab) || shell.IsGone)
            return;
        if (kind != null)
        {
            if (mutationDepth++ == 0)
                mutation = Capture();
            return;
        }
        if (--mutationDepth > 0 || mutation == null)
            return;
        var state = mutation;
        mutation = null;
        mutationDepth = 0;
        Restore(state, lastKeep);
    }
    Keep lastKeep;

    // Notification reçue par la fenêtre avec le numéro de message de CE volet.
    internal void OnShellChange(IntPtr wParam, IntPtr lParam)
    {
        IntPtr lockHandle = IntPtr.Zero;
        try
        {
            lockHandle = SHChangeNotification_Lock(wParam, (uint)lParam.ToInt64(), out var pidls, out int ev);
            if (lockHandle == IntPtr.Zero || pidls == IntPtr.Zero || Watch.Id == 0)
                return;
            string? a = PathOf(Marshal.ReadIntPtr(pidls, 0)), b = PathOf(Marshal.ReadIntPtr(pidls, IntPtr.Size));
            WatchEvents++;
            if ((ev & EvUpdateDir) != 0 || (a == null && b == null))
                ChangedFull = true;
            if (a != null && Under(a))
                Changed.Add(a);
            else if (a != null && string.Equals(a.TrimEnd('\\'), Watch.Path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                ChangedFull = true;   // le dossier lui-même a changé
            if ((ev & (EvRenameItem | EvRenameFolder)) != 0 && b != null && Under(b))
                Changed.Add(b);
            if (Changed.Count > MaxPendingEvents)
            {
                Changed.Clear();
                ChangedFull = true;
            }
            if (Burst == null)
            {
                Burst = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(BurstFlushMs) };
                Burst.Tick += (_, _) => FlushChanges();
            }
            if (!Burst.IsEnabled)
                Burst.Start();
        }
        catch (Exception ex) { App.CrashLog(ex); }
        finally { if (lockHandle != IntPtr.Zero) SHChangeNotification_Unlock(lockHandle); }
    }

    bool Under(string path) => string.Equals(Path.GetDirectoryName(path)?.TrimEnd('\\'), Watch.Path.TrimEnd('\\'),
        StringComparison.OrdinalIgnoreCase);

    void FlushChanges()
    {
        Burst?.Stop();
        var paths = Changed.ToList();
        bool full = ChangedFull;
        Changed.Clear();
        ChangedFull = false;
        if (shell.IsGone || Tab is not { } tab)
            return;
        WatchBatches++;
        tab.Sync(paths, full || paths.Count == 0);
    }

    // ---- affichage d'un onglet : sélection et défilement conservés par dossier ----

    // Le volet cesse de montrer (ou de suivre) son dossier : resynchronisé au retour.
    internal void Leave()
    {
        StopWatch();
        if (Tab is not { } tab)
            return;
        if (tab.State is LoadState.Ready)
            shell.Saved[tab] = Capture();
        tab.Stale = true;
    }

    // Rien ne reste accroché à l'ancien onglet : ni source de liste, ni brouillon de renommage, ni mutation en cours.
    internal void Release()
    {
        StopWatch();
        CancelRename();
        ClickArm++;
        mutation = null;
        mutationDepth = 0;
        List.ItemsSource = null;
        Tab = null;
        ShownKey = "";
        ShownFolder = "";
    }

    internal void Enter(FolderTab tab)
    {
        if (!ReferenceEquals(tab, Tab))
        {
            ClickArm++;
            mutation = null;
            mutationDepth = 0;
        }
        Show(tab);
        ShownKey = "";
        Refresh();
        tab.SyncIfStale();
        if (!shell.Saved.Remove(tab, out var s))
            return;
        Dispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(tab, Tab) && !shell.IsGone)
                Restore(s, Keep.Anchor);
        }, DispatcherPriority.Loaded);
    }
}
