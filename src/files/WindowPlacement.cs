// Position, taille et état de la fenêtre, retrouvés d'une session à l'autre même après un écran débranché ou un changement d'échelle.
//
// Branchement :
//   dans SourceInitialized :  WindowPlacement.Restore(this, fichier, autresFenetres)
//                             fichier = Path.Combine(FilesSettings.Dir, "window.json") ; autresFenetres = les fenêtres Fichiers déjà
//                             ouvertes : la nouvelle est décalée pour ne pas les recouvrir. Mettre WindowStartupLocation.Manual.
//   dans Closing :            WindowPlacement.Save(this, fichier)
// Tout est en pixels physiques, avec l'échelle de l'écran d'origine : la taille logique est conservée sur un écran d'une autre échelle.
// Resolve et Cascade sont purs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Winlestia.Shared;

namespace WinlestiaFiles;

internal readonly record struct PxRect(int Left, int Top, int Width, int Height)
{
    internal int Right => Left + Width;
    internal int Bottom => Top + Height;
}

// Work : zone de travail (sans la barre des tâches ni les barres réservées).
internal sealed record ScreenArea(PxRect Work, double Dpi, bool Primary);

internal sealed record SavedPlacement(int Left, int Top, int Width, int Height, double Dpi, bool Maximized);

internal static class WindowPlacement
{
    const double BaseDpi = 96;
    // Décalage d'une deuxième fenêtre, et écart en dessous duquel deux fenêtres se recouvrent (pixels logiques).
    const double Step = 32, Near = 16;
    // Partie du haut de la fenêtre qui doit rester visible pour pouvoir la saisir (pixels logiques).
    const double GripWidth = 120, GripHeight = 32;

    // ---- calcul ----------------------------------------------------------------------------------------------------

    internal static (PxRect Bounds, bool Maximized) Resolve(SavedPlacement? saved, IReadOnlyList<ScreenArea> screens,
        IReadOnlyList<PxRect>? others = null)
    {
        var main = screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        bool valid = saved != null && saved.Width > 0 && saved.Height > 0 && double.IsFinite(saved.Dpi) && saved.Dpi is >= 48 and <= 960;
        PxRect bounds;
        var screen = main;
        if (!valid)
            bounds = Center(Metrics.DefaultWidth, Metrics.DefaultHeight, main);
        else
        {
            var old = new PxRect(saved!.Left, saved.Top, saved.Width, saved.Height);
            double width = saved.Width * BaseDpi / saved.Dpi, height = saved.Height * BaseDpi / saved.Dpi;
            var best = screens.OrderByDescending(s => Overlap(old, s.Work)).First();
            // L'écran d'origine a disparu, ou la barre de titre serait hors d'atteinte : centrer sur l'écran principal.
            if (!Reachable(old, best))
                bounds = Center(width, height, main);
            else
            {
                screen = best;
                bounds = Fit(new PxRect(saved.Left, saved.Top, Px(width, best), Px(height, best)), best);
            }
        }
        return (others is { Count: > 0 } ? Cascade(bounds, screen, others) : bounds, valid && saved!.Maximized);
    }

    // Descend en diagonale jusqu'à une place libre et repart du haut de l'écran arrivée au bord. Une fenêtre presque aussi grande que
    // l'écran est réduite de quelques pas plutôt que superposée. Aucune place : position d'origine.
    internal static PxRect Cascade(PxRect bounds, ScreenArea screen, IReadOnlyList<PxRect> others)
    {
        const int Shrink = 8;
        int step = Px(Step, screen), near = Px(Near, screen), wraps = 0, left = bounds.Left, top = bounds.Top;
        var work = screen.Work;
        int width = Math.Min(bounds.Width, Math.Max(MinWidth(screen), work.Width - Shrink * step));
        int height = Math.Min(bounds.Height, Math.Max(work.Height / 2, work.Height - Shrink * step));
        while (others.Any(o => Math.Abs((long)o.Left - left) < near && Math.Abs((long)o.Top - top) < near))
        {
            (left, top) = (left + step, top + step);
            if (left + width <= work.Right && top + height <= work.Bottom)
                continue;
            (left, top) = (work.Left + wraps++ * step, work.Top);
            if (left + width > work.Right)
                return bounds;
        }
        return new PxRect(left, top, Math.Min(bounds.Width, work.Right - left), Math.Min(bounds.Height, work.Bottom - top));
    }

    static int Px(double logical, ScreenArea s) => (int)Math.Round(logical * s.Dpi / BaseDpi);
    static int MinWidth(ScreenArea s) => Math.Min(Px(Metrics.MinWindowWidth, s), s.Work.Width);

    static PxRect Center(double width, double height, ScreenArea s)
    {
        int w = Math.Clamp(Px(width, s), MinWidth(s), s.Work.Width), h = Math.Min(Px(height, s), s.Work.Height);
        return new PxRect(s.Work.Left + (s.Work.Width - w) / 2, s.Work.Top + (s.Work.Height - h) / 2, w, h);
    }

    static PxRect Fit(PxRect r, ScreenArea s)
    {
        int w = Math.Clamp(r.Width, MinWidth(s), s.Work.Width), h = Math.Min(r.Height, s.Work.Height);
        return new PxRect(Math.Clamp(r.Left, s.Work.Left, s.Work.Right - w), Math.Clamp(r.Top, s.Work.Top, s.Work.Bottom - h), w, h);
    }

    static long Overlap(PxRect a, PxRect b) => Math.Max(0L, Math.Min((long)a.Left + a.Width, b.Right) - Math.Max(a.Left, b.Left))
        * Math.Max(0L, Math.Min((long)a.Top + a.Height, b.Bottom) - Math.Max(a.Top, b.Top));

    static bool Reachable(PxRect r, ScreenArea s) =>
        Math.Min((long)r.Left + r.Width, s.Work.Right) - Math.Max(r.Left, s.Work.Left) >= Px(GripWidth, s)
        && r.Top + Px(GripHeight, s) > s.Work.Top && r.Top < s.Work.Bottom - Px(GripHeight, s);

    // ---- fichier ---------------------------------------------------------------------------------------------------

    internal static SavedPlacement? Read(string file)
    {
        try
        {
            return new FileInfo(file) is { Exists: true, Length: < 4096 }
                ? JsonSerializer.Deserialize<SavedPlacement>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static void Write(string file, SavedPlacement placement)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            AtomicFile.WriteAllText(file, JsonSerializer.Serialize(placement));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Perf.Log("placement: " + ex.Message); }
    }

    // ---- fenêtre ---------------------------------------------------------------------------------------------------

    internal static void Restore(Window window, string file, IEnumerable<Window>? others = null)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var screens = Screens();
        if (hwnd == IntPtr.Zero || screens.Count == 0)
            return;
        var taken = (others ?? Array.Empty<Window>()).Where(w => !ReferenceEquals(w, window)).Select(w => new WindowInteropHelper(w).Handle)
            .Where(h => h != IntPtr.Zero).Select(NormalBounds).OfType<PxRect>().ToList();
        var (b, maximized) = Resolve(Read(file), screens, taken);
        // Deux fois : le passage sur un écran d'une autre échelle fait redimensionner la fenêtre par WPF entre les deux.
        for (int i = 0; i < 2; i++)
            SetWindowPos(hwnd, IntPtr.Zero, b.Left, b.Top, b.Width, b.Height, SWP_NOZORDER | SWP_NOACTIVATE);
        if (maximized)
            window.WindowState = WindowState.Maximized;
    }

    internal static void Save(Window window, string file)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || NormalBounds(hwnd) is not { } b)
            return;
        var place = new Placement { Length = Marshal.SizeOf<Placement>() };
        // Une fenêtre réduite revient à l'état qu'elle avait avant (WPF_RESTORETOMAXIMIZED).
        bool maximized = GetWindowPlacement(hwnd, ref place)
            && (place.ShowCmd == SW_MAXIMIZE || (place.ShowCmd == SW_SHOWMINIMIZED && (place.Flags & 2) != 0));
        var native = new NativeRect { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Bottom };
        Write(file, new SavedPlacement(b.Left, b.Top, b.Width, b.Height, DpiOf(MonitorFromRect(ref native, 2)), maximized));
    }

    // Rectangle de la fenêtre hors agrandissement, en coordonnées d'écran.
    static PxRect? NormalBounds(IntPtr hwnd)
    {
        var place = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (!GetWindowPlacement(hwnd, ref place))
            return null;
        if (place.ShowCmd is not (SW_MAXIMIZE or SW_SHOWMINIMIZED) && GetWindowRect(hwnd, out var now))
            return Of(now);
        // rcNormalPosition est relatif à la zone de travail de l'écran.
        var r = place.Normal;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (GetMonitorInfoW(MonitorFromRect(ref r, 2), ref info))
        {
            int dx = info.Work.Left - info.Monitor.Left, dy = info.Work.Top - info.Monitor.Top;
            r = new NativeRect { Left = r.Left + dx, Top = r.Top + dy, Right = r.Right + dx, Bottom = r.Bottom + dy };
        }
        return Of(r);
    }

    internal static IReadOnlyList<ScreenArea> Screens()
    {
        var list = new List<ScreenArea>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref NativeRect _, IntPtr _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfoW(monitor, ref info) && Of(info.Work) is { Width: > 0, Height: > 0 } work)
                list.Add(new ScreenArea(work, DpiOf(monitor), (info.Flags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    static PxRect Of(NativeRect r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    static double DpiOf(IntPtr monitor) => GetDpiForMonitor(monitor, 0, out uint x, out _) == 0 && x > 0 ? x : BaseDpi;

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Placement
    {
        public int Length, Flags, ShowCmd, MinX, MinY, MaxX, MaxY; public NativeRect Normal;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size; public NativeRect Monitor, Work; public uint Flags;
    }
    delegate bool MonitorProc(IntPtr monitor, IntPtr dc, ref NativeRect rect, IntPtr data);
    const int SW_SHOWMINIMIZED = 2, SW_MAXIMIZE = 3;
    const uint SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10;

    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement placement);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref NativeRect rect, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
}
