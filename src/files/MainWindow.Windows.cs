// Plusieurs fenêtres dans un seul processus : la dernière active reçoit les demandes extérieures (Application.MainWindow la désigne).
// Une fenêtre fermée disparaît vraiment tant qu'il en reste une autre ; la dernière garde le comportement du mode résident.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    static string PlacementFile => Path.Combine(FilesSettings.Dir, "window.json");

    internal static List<MainWindow> Windows() => Application.Current.Windows.OfType<MainWindow>().Where(w => !w.closed).ToList();
    List<MainWindow> Others() => Windows().Where(w => w != this && w.IsVisible).ToList();

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (!closed && IsVisible)
            Application.Current.MainWindow = this;
    }

    // Avant la destruction : WPF arrête l'application avec sa fenêtre principale.
    void HandOver()
    {
        if (Application.Current.MainWindow == this && Others().FirstOrDefault() is { } next)
            Application.Current.MainWindow = next;
    }

    // Place retrouvée d'une session à l'autre ; une fenêtre de plus est décalée pour ne pas recouvrir les autres.
    void RestorePlace()
    {
        var others = Others();
        if (others.Count > 0 || File.Exists(PlacementFile))
            WindowPlacement.Restore(this, PlacementFile, others);
    }

    internal static MainWindow? OpenWindow(string path, ClosedTab? from = null)
    {
        if (!App.CanOpenWindow)
            return null;
        // La place courante sert de modèle à la nouvelle fenêtre.
        if (Application.Current.MainWindow is MainWindow { closed: false, IsVisible: true, FullScreen: false } front)
            WindowPlacement.Save(front, PlacementFile);
        var window = new MainWindow(path);
        if (from != null)
            window.Active.Restore(from.History, from.Index);
        window.Show();
        window.Activate();
        return window;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ScreenPoint
    {
        public int X, Y;
    }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(ScreenPoint point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    // Fenêtre Fichiers réellement visible sous ce point de l'écran (pixels).
    static MainWindow? WindowUnder(Point screen)
    {
        var top = GetAncestor(WindowFromPoint(new ScreenPoint { X = (int)screen.X, Y = (int)screen.Y }), 2);
        return Windows().FirstOrDefault(w => w.IsVisible && new WindowInteropHelper(w).Handle == top);
    }
}
