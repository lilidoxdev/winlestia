// Fenêtre de l'Explorateur apparue (« Afficher dans le dossier », explorer.exe <chemin> ou /select) : son dossier et sa sélection
// sont relus hors du thread d'interface, Fichiers est ouvert, puis la fenêtre fermée. Les évènements viennent de DockEventHook.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PanneauxGlass;

internal static class ExplorerRedirect
{
    const string FolderClass = "CabinetWClass";
    // Essais de lecture bornés ; la sélection d'un /select arrive parfois après la fenêtre.
    const int Attempts = 12, SelectionAttempts = 4, AttemptMs = 150;
    delegate bool EnumProc(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr state);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr window, StringBuilder name, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr window, uint message, IntPtr wp, IntPtr lp);

    static readonly HashSet<IntPtr> seen = new();
    static FilesTarget? last; static long lastMs;

    static bool IsFolderWindow(IntPtr window)
    {
        var name = new StringBuilder(64);
        return GetClassNameW(window, name, name.Capacity) > 0 && name.ToString() == FolderClass;
    }

    // Les fenêtres ouvertes avant Winlestia ne sont jamais touchées.
    internal static void Snapshot() => EnumWindows((window, _) =>
    {
        if (IsFolderWindow(window))
            lock (seen)
                seen.Add(window);
        return true;
    }, IntPtr.Zero);

    // Thread d'interface : classement seulement.
    internal static void OnShown(IntPtr window)
    {
        if (!IsFolderWindow(window))
            return;
        bool known;
        lock (seen)
        {
            seen.RemoveWhere(w => !Native.IsWindow(w));
            known = !seen.Add(window);
        }
        if (!ExplorerRedirectPolicy.ShouldInspect(Store.State.FilesDefaultHandler, true, known, ExplorerPass.Active()))
            return;
        var thread = new Thread(() => Redirect(window)) { IsBackground = true, Name = "ExplorerRedirect" };
        thread.SetApartmentState(ApartmentState.STA);   // Shell.Application
        thread.Start();
    }

    static void Redirect(IntPtr window)
    {
        try
        {
            GetWindowThreadProcessId(window, out uint pid);
            using (var process = Process.GetProcessById((int)pid))
                if (!process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase))
                    return;
            if (!FilesRouting.Usable())
                return;
            ExplorerView? view = null;
            FilesTarget? target = null;
            for (int i = 0; i < Attempts && Native.IsWindow(window); i++)
            {
                view = TryRead(window);
                target = ExplorerRedirectPolicy.Target(view, Directory.Exists, File.Exists);
                if (target != null && (target.Select || i >= SelectionAttempts))
                    break;
                Thread.Sleep(AttemptMs);
            }
            if (view == null || target == null)
                return;
            lock (seen)
            {
                long now = Environment.TickCount64;
                if (ExplorerRedirectPolicy.IsRecent(last, lastMs, target, now))
                    return;
                last = target;
                lastMs = now;
            }
            if (FilesRouting.Send(target.Path, target.Select) && ExplorerRedirectPolicy.MayClose(view, TryRead(window))
                && Native.IsWindow(window))
                PostMessageW(window, 0x10 /*WM_CLOSE*/, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex) { Store.Log("ExplorerRedirect: " + ex.Message); }
    }

    // null tant que la fenêtre n'est pas lisible.
    static ExplorerView? TryRead(IntPtr window)
    {
        object? shell = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
            dynamic windows = ((dynamic)shell!).Windows();
            string? folder = null;
            var selected = new List<string>();
            int tabs = 0, count = windows.Count;
            for (int i = 0; i < count; i++)
            {
                dynamic item = windows.Item(i);
                if (item == null || unchecked((int)Convert.ToInt64((object)item.HWND)) != unchecked((int)window.ToInt64()))
                    continue;
                tabs++;
                dynamic document = item.Document;
                folder = (string)document.Folder.Self.Path;
                foreach (dynamic chosen in document.SelectedItems())
                {
                    selected.Add((string)chosen.Path);
                    if (selected.Count > 1)
                        break;   // plusieurs éléments : la fenêtre restera à l'Explorateur
                }
            }
            return tabs == 0 ? null : new(folder, selected, tabs);
        }
        catch (Exception) { return null; }   // fenêtre pas encore prête, ou déjà fermée
        finally
        {
            if (shell != null)
                Marshal.FinalReleaseComObject(shell);
        }
    }
}
