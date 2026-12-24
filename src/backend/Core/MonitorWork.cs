// C# 12 / MonitorWork.cs / zone de travail (DIP) du moniteur d'une fenêtre, de son propriétaire ou du curseur, correcte en PerMonitorV2.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
namespace PanneauxGlass;

internal static class MonitorWork
{
    [StructLayout(LayoutKind.Sequential)]
    struct Pt
    {
        public int X, Y;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Rc
    {
        public int Left, Top, Right, Bottom;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        public int Size; public Rc Monitor, Work; public uint Flags;
    }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Pt p, uint flags);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr monitor, ref Info info);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    // Pur : pixels physiques + DPI du moniteur -> DIP. Un DPI nul ou absurde retombe sur 96.
    internal static Rect FromPixels(int left, int top, int right, int bottom, uint dpi)
    {
        double k = dpi >= 48 && dpi <= 1000 ? 96d / dpi : 1;
        return new Rect(left * k, top * k, Math.Max(0, right - left) * k, Math.Max(0, bottom - top) * k);
    }

    // Pur : taille voulue bornée à `available - margin`, jamais sous 1.
    internal static double Fit(double desired, double available, double margin = 0)
        => Math.Max(1, Math.Min(desired, available - margin));

    // Zone de travail du moniteur du propriétaire de `w` (centrage CenterOwner), sinon de `w` une fois créée, sinon du curseur ;
    // repli : écran principal. `cursor` : ignore les fenêtres (fenêtre préchargée dont le HWND n'est plus sur l'écran d'ouverture).
    internal static Rect For(Window? w = null, bool cursor = false)
    {
        try
        {
            IntPtr monitor = IntPtr.Zero;
            foreach (var win in cursor ? Array.Empty<Window?>() : new[] { w?.Owner, w })
            {
                var h = win == null ? IntPtr.Zero : new WindowInteropHelper(win).Handle;
                if (h != IntPtr.Zero && (monitor = MonitorFromWindow(h, 2)) != IntPtr.Zero)
                    break;
            }
            if (monitor == IntPtr.Zero)
                monitor = GetCursorPos(out var p) ? MonitorFromPoint(p, 2) : IntPtr.Zero;
            var info = new Info { Size = Marshal.SizeOf<Info>() };
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            {
                uint dpi = GetDpiForMonitor(monitor, 0, out var x, out _) == 0 ? x : 96;
                return FromPixels(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom, dpi);
            }
        }
        catch (Exception) { }
        return SystemParameters.WorkArea;
    }

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    // Centre `w` (taille en DIP) dans la zone de travail du moniteur du curseur, en pixels physiques (SetWindowPos) : un Left/Top en DIP
    // serait converti avec le DPI du moniteur courant du HWND. HWND absent : posé à SourceInitialized. Position seule (SWP_NOSIZE).
    internal static void CenterOnCursorMonitor(Window w, double widthDip, double heightDip)
    {
        try
        {
            var monitor = GetCursorPos(out var p) ? MonitorFromPoint(p, 2) : IntPtr.Zero;
            var info = new Info { Size = Marshal.SizeOf<Info>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
                return;
            uint dpi = GetDpiForMonitor(monitor, 0, out var x, out _) == 0 && x >= 48 && x <= 1000 ? x : 96;
            int px = info.Work.Left + (int)Math.Round((info.Work.Right - info.Work.Left - widthDip * dpi / 96) / 2);
            int py = info.Work.Top + (int)Math.Round((info.Work.Bottom - info.Work.Top - heightDip * dpi / 96) / 2);
            // NOZORDER | NOACTIVATE | NOSIZE
            void Place() => SetWindowPos(new WindowInteropHelper(w).Handle, IntPtr.Zero, px, py, 0, 0, 0x0015);
            if (new WindowInteropHelper(w).Handle != IntPtr.Zero)
                Place();
            else
                w.SourceInitialized += (_, _) => Place();
        }
        catch (Exception) { }
    }

    // Taille initiale bornée à la zone de travail du moniteur d'ouverture. Le propriétaire est souvent posé après le constructeur :
    // à SourceInitialized (avant le premier affichage, donc sans scintillement) la taille est recalculée une fois, et seulement si
    // le code n'y a pas touché entre-temps. Sans effet sur les tailles qui tenaient déjà.
    internal static void FitSize(Window w, double desiredW, double desiredH, double marginW, double marginH)
    {
        double fw = Fit(desiredW, For(w).Width, marginW), fh = Fit(desiredH, For(w).Height, marginH);
        w.Width = fw;
        w.Height = fh;
        w.SourceInitialized += (_, _) =>
        {
            var area = For(w);
            double nw = Fit(desiredW, area.Width, marginW), nh = Fit(desiredH, area.Height, marginH);
            if (w.Width == fw && Math.Abs(nw - fw) > .5)
                w.Width = nw;
            if (w.Height == fh && Math.Abs(nh - fh) > .5)
                w.Height = nh;
        };
    }

    // Idem pour la hauteur seule (largeur fixe du fenêtrage d'origine) ; renvoie la hauteur initiale.
    internal static double FitHeight(Window w, double desired, double margin)
    {
        double fh = Fit(desired, For(w).Height, margin);
        w.SourceInitialized += (_, _) =>
        {
            double nh = Fit(desired, For(w).Height, margin);
            if (w.Height == fh && Math.Abs(nh - fh) > .5)
                w.Height = nh;
        };
        return fh;
    }
}
