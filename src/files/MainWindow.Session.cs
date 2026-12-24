// Fenêtre entière : plein écran (F11), onglets rouverts au démarrage, réglages de la boîte Paramètres.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    // ---- plein écran ---------------------------------------------------------------------------------------------------------

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    (EdgeRect Bounds, WindowState State)? beforeFull;
    internal bool FullScreen => beforeFull != null;

    void ToggleMaximized()
    {
        if (FullScreen)
            ToggleFullScreen();
        else
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    internal void ToggleFullScreen()
    {
        const uint NoZOrder = 0x0004, FrameChanged = 0x0020;
        if (beforeFull is { } old)
        {
            beforeFull = null;
            var b = old.Bounds;
            SetWindowPos(Hwnd, IntPtr.Zero, b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top, NoZOrder | FrameChanged);
            WindowState = old.State;
            return;
        }
        var state = WindowState;
        var info = new ScreenInfo { Size = Marshal.SizeOf<ScreenInfo>() };
        if (!ScreenData(ScreenOf(Hwnd, 2), ref info))
            return;
        if (state != WindowState.Normal)
            WindowState = WindowState.Normal;
        WindowRect(Hwnd, out var bounds);
        beforeFull = (bounds, state);
        var m = info.Monitor;
        SetWindowPos(Hwnd, IntPtr.Zero, m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top, NoZOrder | FrameChanged);
    }

    // ---- onglets de la dernière fenêtre --------------------------------------------------------------------------------------

    // « | » marque l'onglet qui était devant.
    void SaveTabs()
    {
        var open = FilesSettings.Data.ReopenTabs && activeView != null
            ? tabs.Select(t => (t == activeView ? "|" : "") + t.Active.Location).ToList() : null;
        if (open != null || FilesSettings.Data.Tabs != null)
            FilesSettings.Update(s => s.Tabs = open);
    }

    internal static List<string>? SavedTabs() =>
        FilesSettings.Data is { ReopenTabs: true, Tabs: { Count: > 0 } saved }
        ? saved.Where(t => t.Trim('|').Length > 0).Take(MaxTabs).ToList() is { Count: > 0 } kept
            ? kept : null : null;

    // Le premier est déjà ouvert.
    internal void RestoreTabs(List<string>? saved)
    {
        if (saved == null || closed || activeView == null)
            return;
        var front = activeView;
        foreach (var path in saved.Skip(1))
        {
            var view = AddTab(path.TrimStart('|'));
            if (path[0] == '|')
                front = view;
        }
        Activate(front);
    }

    // ---- réglages ------------------------------------------------------------------------------------------------------------

    internal static void SetShowSystem(bool on)
    {
        FilesSettings.Update(s => s.ShowSystem = on);
        HiddenRule.System = on;
        foreach (var window in Windows())
        {
            _ = window.sidebar.RefreshTree();
            foreach (var pane in window.panes)
                if (pane.Shown)
                    pane.Tab?.Reload();
        }
    }

    internal static void SetStatusBar(bool on)
    {
        FilesSettings.Update(s => s.HideStatus = !on);
        foreach (var window in Windows())
            window.ApplyItemOptions();
    }
}
