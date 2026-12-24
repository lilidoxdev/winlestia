// Surveillance des dossiers, côté fenêtre : un seul crochet de messages, chaque volet ayant son propre numéro (FilePane.Watch.cs).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    // Regroupe les frappes du filtre avant de recalculer la liste.
    const int FilterDebounceMs = 120;
    internal bool HookReady
    {
        get; private set;
    }

    void InitWatch()
    {
        SourceInitialized += (_, _) => AddHook();
        if (new WindowInteropHelper(this).Handle != IntPtr.Zero)
            AddHook();
    }

    void AddHook()
    {
        if (HookReady)
            return;
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        if (source == null)
            return;
        source.AddHook(WatchHook);
        HookReady = true;
        foreach (var pane in panes)
            if (pane.Shown && pane.Tab is { } tab)
                pane.WatchFolder(tab.Location);
    }

    IntPtr WatchHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        int index = msg - FilePane.WmChange;
        if (index < 0 || index >= PaneCount)
            return IntPtr.Zero;
        handled = true;
        if (index < panes.Count)
            panes[index].OnShellChange(wParam, lParam);
        return IntPtr.Zero;
    }

    void StopWatch()
    {
        foreach (var pane in panes)
            pane.StopWatch();
    }

    void Subscribe(FolderTab tab)
    {
        tab.Changed += OnTabChanged;
        tab.Mutating += (t, k) => PaneOf(t)?.OnMutating(t, k);
        tab.Notice += (_, message) => Toast(message);
    }

    // Sélection et défilement des dossiers qui ne sont pas à l'écran.
    internal readonly Dictionary<FolderTab, FilePane.ViewState> Saved = new();
}
