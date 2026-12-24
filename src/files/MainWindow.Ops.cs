// Étape 4a : ouvrir, presse-papiers (CF_HDROP + Preferred DropEffect), renommer (en place), supprimer, nouveau dossier, tout sélectionner.
// Toute partie qui touche au disque s'exécute dans FileOps sur un thread STA dédié ; la liste est corrigée sur place à partir des
// résultats RÉUSSIS.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    // Le presse-papiers est parfois verrouillé par une autre application : nouvel essai bref.
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    static extern int SHOpenWithDialog(IntPtr parent,
        ref OpenAsInfo info);
    const int WM_CLIPBOARDUPDATE = 0x031D;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OpenAsInfo
    {
        public string File; public string? Class; public uint Flags;
    }

    uint cutSequence;
    HwndSource? clipSource;

    internal IntPtr Hwnd => new WindowInteropHelper(this).Handle;
    static string Norm(string path) => path.TrimEnd('\\');
    static string? ParentOf(string path) => Path.GetDirectoryName(path) is { } p ? Norm(p) : null;
    internal HashSet<string> WatchSet() => new(AllTabs.Select(t => Norm(t.Location)), StringComparer.OrdinalIgnoreCase);
    internal static async void Fire(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    void WireOps()
    {
        SourceInitialized += (_, _) =>
        {
            clipSource = HwndSource.FromHwnd(Hwnd);
            ShellMenu.InitMenuTheme(Theme.Current.IsDark);
            clipSource?.AddHook(ClipHook);
            AddClipboardFormatListener(Hwnd);
        };
        Closed += (_, _) =>
        {
            if (clipSource != null)
            {
                RemoveClipboardFormatListener(clipSource.Handle);
                clipSource.RemoveHook(ClipHook);
                clipSource = null;
            }
        };
    }

    // La barre d'outils : pas de vol de focus, pour que les raccourcis fonctionnent juste après un clic.
    FrameworkElement OpsBar()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        void Add(string glyph, string tip, Action action)
        {
            var b = UI.Flat(UI.Glyph(glyph, 16), 36, new CornerRadius(18));
            b.Width = 36;
            b.ToolTip = tip;
            b.Focusable = false;
            b.Click += (_, _) => action();
            bar.Children.Add(b);
        }
        Add("", L.Tip("cmd.newfolder", "Ctrl+Shift+N"), () => Fire(NewFolderAsync));
        Add("", L.Tip("cmd.cut", "Ctrl+X"), () => CopySelected(true));
        Add("", L.Tip("cmd.copy", "Ctrl+C"), () => CopySelected(false));
        Add("", L.Tip("cmd.paste", "Ctrl+V"), () => Fire(() => PasteAsync()));
        Add("", L.Tip("cmd.rename", "F2"), RenameSelected);
        Add("", L.Tip("cmd.delete", "Delete"), () => Fire(() => DeleteSelectedAsync(false)));
        return bar;
    }

    List<FileItem> Selection() => ActivePane.Selection().ToList();

    // ---- open ------------------------------------------------------------------------------------------------

    internal void Open(FileItem item, bool newTab = false)
    {
        if (InRecycle && Active.Find(item.FullPath) != null)
        {
            Toast(L.T("bin.restorefirst"));
            return;
        }
        if (!item.IsDir && ArchivePath.IsInside(item.FullPath))
        {
            Fire(() => OpenFromArchive(item.FullPath, newTab));
            return;
        }
        // Un .zip s'ouvre ici, jamais par son association (qui peut être nous).
        if (item.IsDir || ArchivePath.IsZipName(item.FullPath))
        {
            if (newTab)
                AddTab(item.FullPath);
            else
                Active.Go(item.FullPath);
            return;
        }
        if (item.FullPath.EndsWith(".library-ms", StringComparison.OrdinalIgnoreCase)
            && Libraries.Folders(item.FullPath) is { Count: > 0 } folders)
        {
            string to = folders.Count == 1 ? folders[0] : Places.Libraries;
            if (newTab)
                AddTab(to);
            else
                Active.Go(to);
            return;
        }
        LaunchFile(item.FullPath);
    }

    void LaunchFile(string path)
    {
        IntPtr owner = Hwnd;
        // Verbe par défaut sur un thread STA éphémère (un gestionnaire lent ne bloque jamais l'UI). Sans association : la boîte «
        // Ouvrir avec » de Windows.
        var thread = new Thread(() =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode is 1155 or 31 or 1156)
            {
                try
                {
                    var info = new OpenAsInfo { File = path, Class = null, Flags = 0x1 | 0x4 };
                    SHOpenWithDialog(owner, ref info);
                }
                catch (Exception inner) { App.CrashLog(inner); }
            }
            catch (Exception ex) { App.CrashLog(ex); }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    internal void OpenSelected(bool newTab)
    {
        var sel = Selection();
        if (sel.Count == 1)
            Open(sel[0], newTab);
        else
            foreach (var item in sel)
                Open(item, item.IsDir);
    }

    // ---- result patching -------------------------------------------------------------------------------------

    // Corrige chaque onglet qui montre un dossier concerné, puis sélectionne les nouveaux éléments dans le volet de l'opération.
    internal void ApplyResult(OpResult r, bool select, PaneTarget at)
    {
        if (r.Error != null)
            Perf.Log("fileop: " + r.Error);
        if (r.Refused)
            Toast(r.Error!);   // Windows n'a rien affiché : l'opération n'a pas commencé
        foreach (var tab in AllTabs.ToList())
        {
            string where = Norm(tab.Location);
            var removed = r.Removed.Where(p => tab.DeepActive || string.Equals(ParentOf(p), where,
                StringComparison.OrdinalIgnoreCase)).ToList();
            var added = r.Added.Where(i => string.Equals(ParentOf(i.FullPath), where, StringComparison.OrdinalIgnoreCase)).ToList();
            if (removed.Count > 0 || added.Count > 0)
                tab.ApplyChanges(removed, added);
        }
        // Le résultat n'est sélectionné que si le volet d'origine montre encore l'onglet de l'opération.
        if (!select || !ReferenceEquals(at.Pane.Tab, at.Tab))
            return;
        var shown = r.Added.Select(i => at.Tab.Find(i.FullPath)).Where(i => i != null).Cast<FileItem>().ToList();
        if (shown.Count == 0)
            return;
        at.Pane.Unfold(shown);
        at.Pane.List.Select(shown);
        at.Pane.List.ScrollIntoView(shown[0]);
    }

    // ---- clipboard -------------------------------------------------------------------------------------------

    void CopySelected(bool cut) => Fire(() => CopySelectedAsync(cut));

    internal Task CopySelectedAsync(bool cut)
    {
        var sel = Selection();
        if (sel.Count == 0 || renaming != null)
            return Task.CompletedTask;
        if (InRecycle || (InArchive && cut))
        {
            RefuseVirtual();
            return Task.CompletedTask;
        }
        return SetClipboardAsync(sel.Select(i => i.FullPath).ToList(), cut);
    }

    // Séquence de l'écriture ; null = pas écrit, ou pas encore (message affiché dans les deux cas).
    async Task<uint?> Written(Task<ClipWrite> write)
    {
        var done = await write;
        if (done.Unsure)
            Toast(L.T(done.State == ClipState.Late ? "clip.late" : "clip.busy"));
        return done.State == ClipState.Done ? done.Sequence : null;
    }

    internal async Task<bool> SetClipboardAsync(IReadOnlyList<string> paths, bool cut)
    {
        // Éléments d'une archive : on met au presse-papiers des copies temporaires réelles.
        if (paths.Count > 0 && ArchivePath.IsInside(paths[0]))
        {
            if (await ExtractToTemp(paths.ToArray()) is not { Count: > 0 } copies)
                return false;
            paths = copies;
            cut = false;
        }
        // Un autre programme collerait le voisin.
        if (paths.Count == 0 || RefuseAmbiguous(paths.ToArray())
            || await Written(ClipboardAccess.WriteFilesAsync(Hwnd, paths, cut)) is not { } sequence)
            return false;
        // Toute séquence ultérieure signifie que quelqu'un d'autre a pris le presse-papiers.
        cutSequence = sequence;
        if (GetClipboardSequenceNumber() != sequence)
            return true;
        SetCut(cut ? new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return true;
    }

    // Un nom que Windows confondrait avec son voisin : rien n'est tenté, et le message dit lequel.
    bool RefuseAmbiguous(params string[] paths)
    {
        if (FileOps.Ambiguous(paths) is not { } told)
            return false;
        Toast(told);
        return true;
    }

    void SetCut(HashSet<string> next)
    {
        var before = FileItem.CutPaths;
        if (before.Count == 0 && next.Count == 0)
            return;
        FileItem.CutPaths = next;
        foreach (var tab in AllTabs)
            tab.RaiseCut(before, next);
    }

    IntPtr ClipHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE && FileItem.CutPaths.Count > 0 && GetClipboardSequenceNumber() != cutSequence)
            SetCut(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return IntPtr.Zero;
    }
}
