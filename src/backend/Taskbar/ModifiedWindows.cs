// C# 12 / ModifiedWindows.cs / journal durable des fenêtres d'autres applications rognées par le cadre, pour les rendre après un plantage.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
namespace PanneauxGlass;

internal static class ModifiedWindows
{
    // Identité : le handle seul est réutilisé par Windows ; le processus et son heure de démarrage lèvent le doute.
    internal readonly record struct Identity(long Hwnd, uint Pid, long Start);
    internal readonly record struct Box(int Left, int Top, int Right, int Bottom);
    // Original/Placed nuls : fenêtre non déplacée. Shape nul : région non posée par nous.
    internal sealed record Entry(Identity Window, Box? Original, Box? Placed, string? Shape);
    internal sealed record Journal(Identity Owner, List<Entry> Windows);

    internal interface IWindows
    {
        bool OwnerAlive(Identity owner);
        Identity? Identify(long hwnd);
        bool IsHung(long hwnd);
        // Position d'une fenêtre ni agrandie ni réduite, sinon null.
        Box? NormalBox(long hwnd);
        bool HasShape(long hwnd, string shape);
        void Move(long hwnd, Box box);
        void ClearShape(long hwnd);
    }

    internal static string DefaultPath => Path.Combine(Store.Root, "modified-windows.json");

    internal static void Save(string path, Journal journal)
    {
        if (journal.Windows.Count == 0)
            File.Delete(path);
        else
            Winlestia.Shared.AtomicFile.WriteAllText(path, JsonSerializer.Serialize(journal, Store.Json));
    }

    // Original à retenir quand la fenêtre est à nouveau recadrée : déplacée par l'utilisateur depuis, sa position actuelle fait foi.
    internal static Box Original((Box original, Box placed)? previous, Box current) =>
        previous is { } p && p.placed == current ? p.original : current;

    // Rien tant que l'auteur vit (il rend lui-même ses fenêtres). Rend les entrées à retenter, gardées dans le journal.
    internal static List<Entry> Restore(string path, IWindows windows, int timeoutMs = 500)
    {
        try
        {
            if (!File.Exists(path) || JsonSerializer.Deserialize<Journal>(File.ReadAllText(path), Store.Json) is not { } journal
                || windows.OwnerAlive(journal.Owner))
                return new();
            var left = Apply(journal.Windows, windows, timeoutMs);
            Save(path, journal with
            {
                Windows = left
            });
            return left;
        }
        catch (Exception ex)
        {
            // Secours : un journal illisible ne doit jamais bloquer le rétablissement de la barre.
            Store.Log("Fenêtres modifiées non rétablies : " + ex.Message);
            return new();
        }
    }

    // Chaque fenêtre à part, sur un fil abandonnable : une application figée ou lente (SetWindowRgn est synchrone) ne retient pas les
    // autres. Identité différente ou fenêtre fermée : entrée oubliée. Figée, trop lente ou en échec : entrée rendue à l'appelant.
    internal static List<Entry> Apply(IEnumerable<Entry> entries, IWindows windows, int timeoutMs = 500)
    {
        var left = new List<Entry>();
        foreach (var entry in entries)
        {
            bool done = false;
            var work = new Thread(() =>
            {
                try
                {
                    long hwnd = entry.Window.Hwnd;
                    if (windows.Identify(hwnd) == entry.Window)
                    {
                        if (windows.IsHung(hwnd))
                            return;
                        if (entry.Shape != null && windows.HasShape(hwnd, entry.Shape))
                            windows.ClearShape(hwnd);
                        // Une fenêtre déplacée depuis notre recadrage ne bouge pas.
                        if (entry.Original is { } original && entry.Placed is { } placed && windows.NormalBox(hwnd) == placed)
                            windows.Move(hwnd, original);
                    }
                    done = true;
                }
                catch (Exception ex)
                {
                    Store.Log("Fenêtre modifiée non rétablie : " + ex.Message);
                }
            })
            {
                IsBackground = true
            };
            work.Start();
            if (!work.Join(timeoutMs) || !done)
                left.Add(entry);
        }
        return left;
    }

    internal static List<Entry> RestoreOrphaned() => Restore(DefaultPath, new Win32());
    internal static List<Entry> Retry(List<Entry> entries) => Apply(entries, new Win32());

    internal static Identity? Identify(long hwnd) => new Win32().Identify(hwnd);
    internal static Identity Self() => new(0, (uint)Environment.ProcessId,
        System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks);

    sealed class Win32 : IWindows
    {
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr window, IntPtr region);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int ew, int eh);
        [DllImport("gdi32.dll")] static extern bool EqualRgn(IntPtr first, IntPtr second);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr value);

        static long? StartTicks(uint pid)
        {
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById((int)pid);
                return process.StartTime.ToUniversalTime().Ticks;
            }
            catch (Exception) { return null; }   // processus terminé ou protégé : identité inconnue, on n'y touche pas
        }
        public bool IsHung(long hwnd) => IsHungAppWindow(new IntPtr(hwnd));
        public bool OwnerAlive(Identity owner) => StartTicks(owner.Pid) == owner.Start;
        public Identity? Identify(long hwnd)
        {
            var h = new IntPtr(hwnd);
            if (!Native.IsWindow(h))
                return null;
            GetWindowThreadProcessId(h, out uint pid);
            return StartTicks(pid) is { } start ? new Identity(hwnd, pid, start) : null;
        }
        public Box? NormalBox(long hwnd)
        {
            var h = new IntPtr(hwnd);
            return !IsZoomed(h) && !TaskbarNative.IsIconic(h) && TaskbarNative.GetWindowRect(h, out var r)
                ? new Box(r.Left, r.Top, r.Right, r.Bottom) : null;
        }
        // Forme « gauche,haut,droite,bas,rayon » : la région posée par ScreenFrameReservations.RoundMaximized.
        public bool HasShape(long hwnd, string shape)
        {
            var p = Array.ConvertAll(shape.Split(','), int.Parse);
            IntPtr ours = CreateRoundRectRgn(p[0], p[1], p[2] + 1, p[3] + 1, p[4] * 2, p[4] * 2), actual = CreateRectRgn(0, 0, 0, 0);
            bool same = GetWindowRgn(new IntPtr(hwnd), actual) != 0 && EqualRgn(actual, ours);
            DeleteObject(ours);
            DeleteObject(actual);
            return same;
        }
        // SWP_ASYNCWINDOWPOS : une application figée ne bloque pas le secours.
        public void Move(long hwnd, Box box) => TaskbarNative.SetWindowPos(new IntPtr(hwnd), IntPtr.Zero, box.Left, box.Top,
            box.Right - box.Left, box.Bottom - box.Top, 0x4014);
        public void ClearShape(long hwnd) => SetWindowRgn(new IntPtr(hwnd), IntPtr.Zero, true);
    }
}
