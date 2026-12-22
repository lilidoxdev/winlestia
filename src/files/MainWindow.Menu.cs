// Menu contextuel adapté à ce qui est sous le pointeur (fond / fichier / dossier / plusieurs éléments / lecteur), raccourcis affichés
// à droite. « Afficher plus d'options » (et Maj+F10, Maj+clic droit) ouvre le menu natif du shell (ShowShellMenu) avec toutes les
// extensions du shell. Aussi : Propriétés (Alt+Entrée) et « Ouvrir avec... ».
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace WinlestiaFiles;

internal enum CtxKind
{
    Background, File, Folder, Multi, Drive
}

public sealed partial class MainWindow
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern bool SHObjectProperties(IntPtr hwnd, uint type, string obj,
        string? page);
    [DllImport("shell32.dll")] static extern int SHMultiFileProperties(IntPtr dataObject, uint flags);

    // Points d'injection de test : ce pour quoi Propriétés a été demandé, et « ne pas ouvrir la fenêtre native ».
    internal static bool PropertiesQuiet;
    internal static string LastProperties = "";
    internal static string LastOpenWith = "";

    const uint CxNewFolder = 1, CxPaste = 2, CxRefresh = 3, CxUndo = 4, CxRedo = 5, CxPath = 6, CxFolderProps = 7, CxMore = 8,
        CxOpen = 10, CxOpenWith = 11, CxCut = 12, CxCopy = 13, CxRename = 14, CxDelete = 15, CxProps = 16, CxNewTab = 17, CxPin = 18,
        CxSortBase = 20, CxViewBase = 40, CxSettings = 9;

    // Fichiers cachés : état commun aux onglets, enregistré, puis rechargement de l'onglet actif.
    internal void SetShowHidden(bool value)
    {
        FolderTab.ShowHidden = value;
        FilesSettings.SaveShowHidden(value);
        Active.Reload();
    }

    static bool ClipboardHasFiles()
    {
        try
        {
            return Clipboard.ContainsFileDropList();
        }
        catch { return false; }
    }

    internal static CtxKind KindOf(IReadOnlyList<FileItem> sel, bool background) =>
        background || sel.Count == 0 ? CtxKind.Background : sel.Count > 1 ? CtxKind.Multi : sel[0].IsDir ? CtxKind.Folder : CtxKind.File;

    // Le modèle du menu (sans UI) : les ids sont les constantes Cx*, le texte « \tRaccourci » est aligné à droite par le système.
    internal List<NativeMenu.Item?> ContextItems(CtxKind kind, IReadOnlyList<FileItem> sel, string? drive = null)
    {
        var items = new List<NativeMenu.Item?>();
        var s = Active.Sort;
        string undo = journal.NextUndo is { } u ? (u.Irreversible ? L.T("cmd.undo.irreversible", u.Why) : L.T("cmd.undo") + " " + u.Label)
            : L.T("cmd.undo");
        string redo = journal.NextRedo is { } r ? L.T("cmd.redo") + " " + r.Label : L.T("cmd.redo");
        bool pinned = kind == CtxKind.Background ? QuickAccess.IsPinned(Active.Location) : sel.Count > 0 && sel.All(i
            => QuickAccess.IsPinned(i.FullPath));
        void Shell()
        {
            items.Add(null);
            items.Add(new(CxMore, L.M("cx.more", "Shift+F10")));
        }
        switch (drive != null ? CtxKind.Drive : kind)
        {
            case CtxKind.Drive:
                items.Add(new(CxOpen, L.M("cx.open", "Enter")));
                items.Add(new(CxNewTab, L.M("cx.opennewtab", "Ctrl+Enter")));
                items.Add(null);
                items.Add(new(CxPath, L.T("cmd.copypath")));
                items.Add(new(CxProps, L.M("cx.props", "Alt+Enter")));
                Shell();
                break;
            case CtxKind.Background:
                items.Add(new(CxNewFolder, L.M("cmd.newfolder", "Ctrl+Shift+N")));
                items.Add(new(CxPaste, L.M("cmd.paste", "Ctrl+V"), false, !ClipboardHasFiles()));
                items.Add(null);
                items.Add(new(0, L.T("sort.by"), false, false, new NativeMenu.Item?[] {
                    new(CxSortBase + 0, L.T("sort.name"), s.Column == SortColumn.Name), new(CxSortBase + 1, L.T("sort.modified"),
                        s.Column == SortColumn.Modified),
                    new(CxSortBase + 2, L.T("sort.type"), s.Column == SortColumn.Type), new(CxSortBase + 3, L.T("sort.size"), s.Column == SortColumn.Size),
                        null,
                    new(CxSortBase + 4, L.T("sort.asc"), s.Ascending), new(CxSortBase + 5, L.T("sort.desc"), !s.Ascending), null,
                    new(CxSortBase + 6, L.T("sort.foldersfirst"), s.FoldersFirst), null, new(CxSortBase + 7, L.T("sort.reset"))
                        }));
                items.Add(new(0, L.T("view.title"), false, false, new NativeMenu.Item?[] {
                    new(CxViewBase + 0, L.M("view.list", "Ctrl+Shift+5"), view == ViewMode.List), new(CxViewBase + 1, L.M("view.details", "Ctrl+Shift+6"),
                        view == ViewMode.Details),
                    new(CxViewBase + 2, L.M("view.medium", "Ctrl+Shift+3"), view == ViewMode.Medium), new(CxViewBase + 3,
                        L.M("view.large", "Ctrl+Shift+2"), view == ViewMode.Large) }));
                items.Add(new(CxRefresh, L.M("cx.refresh", "F5")));
                items.Add(null);
                items.Add(new(CxUndo, undo + "\t" + L.Sc("Ctrl+Z"), false, journal.NextUndo == null));
                items.Add(new(CxRedo, redo + "\t" + L.Sc("Ctrl+Y"), false, journal.NextRedo == null));
                items.Add(null);
                items.Add(new(CxPin, pinned ? L.T("cx.unpin") : L.T("cx.pin")));
                items.Add(new(CxPath, L.M("cmd.copypath", "Ctrl+Shift+C")));
                items.Add(new(CxFolderProps, L.M("cx.folderprops", "Alt+Enter")));
                items.Add(new(CxSettings, L.T("cx.settings")));
                Shell();
                break;
            default:
                items.Add(new(CxOpen, L.M("cx.open", "Enter")));
                if (kind == CtxKind.Folder)
                    items.Add(new(CxNewTab, L.M("cx.opennewtab", "Ctrl+Enter")));
                if (kind == CtxKind.File)
                    items.Add(new(CxOpenWith, L.T("cx.openwith")));   // jamais pour plusieurs éléments
                items.Add(null);
                items.Add(new(CxCut, L.M("cmd.cut", "Ctrl+X")));
                items.Add(new(CxCopy, L.M("cmd.copy", "Ctrl+C")));
                if (kind != CtxKind.Multi)
                    items.Add(new(CxRename, L.M("cmd.rename", "F2")));
                items.Add(new(CxDelete, L.M("cmd.delete", "Delete")));
                items.Add(null);
                if (kind == CtxKind.Folder)
                    items.Add(new(CxPin, pinned ? L.T("cx.unpin") : L.T("cx.pin")));
                items.Add(new(CxPath, L.M("cmd.copypath", "Ctrl+Shift+C")));
                items.Add(new(CxProps, L.M("cx.props", "Alt+Enter")));
                Shell();
                break;
        }
        return items;
    }

    void ShowContextMenu(DependencyObject? source, string? drive = null)
    {
        if (renaming != null || activeView == null)
            return;
        var tab = Active;
        if (drive == null && (tab.Location.Length == 0 || ThisPc.Is(tab.Location)
            || tab.State is LoadState.Denied or LoadState.NotFound or LoadState.Failed))
            return;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (shift && drive == null)
        {
            ShowShellMenu(false, source);
            return;
        }
        bool keyboard = source == null;
        bool onItem = keyboard ? list.SelectedItems.Count > 0 : source != null
            && System.Windows.Controls.ItemsControl.ContainerFromElement(list, source) is System.Windows.Controls.ListBoxItem;
        if (!keyboard && !onItem)
            list.UnselectAll();
        var sel = onItem ? Selection() : new List<FileItem>();
        uint id = NativeMenu.Show(Hwnd, ContextItems(KindOf(sel, !onItem), sel, drive));
        if (id != 0)
            Fire(() => RunContext(id, sel, !onItem, drive));
    }

    // Exécute un id de menu (ce qu'appelle aussi l'auto-test).
    internal async Task RunContext(uint id, IReadOnlyList<FileItem> sel, bool background, string? drive = null)
    {
        if (id >= CxSortBase && id < CxSortBase + 8)
        {
            var s = Active.Sort;
            switch (id - CxSortBase)
            {
                case 0:
                    ApplySort(s with
                    {
                        Column = SortColumn.Name
                    });
                    break;
                case 1:
                    ApplySort(s with
                    {
                        Column = SortColumn.Modified
                    });
                    break;
                case 2:
                    ApplySort(s with
                    {
                        Column = SortColumn.Type
                    });
                    break;
                case 3:
                    ApplySort(s with
                    {
                        Column = SortColumn.Size
                    });
                    break;
                case 4:
                    ApplySort(s with
                    {
                        Ascending = true
                    });
                    break;
                case 5:
                    ApplySort(s with
                    {
                        Ascending = false
                    });
                    break;
                case 6:
                    ApplySort(s with
                    {
                        FoldersFirst = !s.FoldersFirst
                    });
                    break;
                case 7:
                    ResetSort();
                    break;
            }
            return;
        }
        if (id >= CxViewBase && id < CxViewBase + 4)
        {
            SetView((ViewMode)(id - CxViewBase));
            return;
        }
        var paths = drive != null ? new List<string> { drive } : sel.Select(i => i.FullPath).ToList();
        switch (id)
        {
            case CxNewFolder:
                await NewFolderAsync();
                break;
            case CxPaste:
                await PasteAsync();
                break;
            case CxRefresh:
                Active.Reload();
                break;
            case CxUndo:
                await UndoAsync();
                break;
            case CxRedo:
                await RedoAsync();
                break;
            case CxPath:
                if (drive != null)
                {
                    try
                    {
                        Clipboard.SetText(drive);
                    }
                    catch (Exception ex)
                    {
                        App.LogLine("MainWindow.Menu.RunContext : " + ex.GetType().Name + ": " + ex.Message);
                    }
                }
                else
                    CopyPaths(background ? new List<FileItem>() : sel.ToList());
                break;
            case CxFolderProps:
                ShowProperties(new List<string>());
                break;
            case CxSettings:
                SettingsDialog.Show(this, SetShowHidden);
                break;
            case CxProps:
                ShowProperties(paths);
                break;
            case CxMore:
                ShowShellMenu(!background, null);
                break;
            case CxOpen:
                if (drive != null)
                    Active.Go(drive);
                else
                    foreach (var item in sel)
                        Open(item, sel.Count > 1 && item.IsDir);
                break;
            case CxNewTab:
                foreach (var p in paths)
                    AddTab(p);
                break;
            case CxOpenWith:
                if (sel.Count == 1)
                    OpenWith(sel[0].FullPath);
                break;
            case CxCut:
                await SetClipboardAsync(paths, true);
                break;
            case CxCopy:
                await SetClipboardAsync(paths, false);
                break;
            case CxRename:
                if (sel.Count == 1)
                {
                    var one = sel[0];
                    await Dispatcher.InvokeAsync(() => BeginRename(one), System.Windows.Threading.DispatcherPriority.Loaded);
                }
                break;
            case CxDelete:
                await DeleteAsync(sel.ToList(), false);
                break;
            case CxPin:
                TogglePin(background ? new List<string> { Active.Location } : paths);
                break;
        }
    }

    // ---- propriétés / ouvrir avec ----------------------------------------------------------------------------------------

    // Rien de sélectionné = le dossier courant ; un chemin = sa feuille de propriétés ; plusieurs = la feuille multi-fichiers du
    // shell.
    internal void ShowProperties(IReadOnlyList<string>? paths = null)
    {
        paths ??= Selection().Select(i => i.FullPath).ToList();
        if (paths.Count == 0)
            paths = ThisPc.Is(Active.Location) ? new List<string>() : new List<string> { Active.Location };
        if (paths.Count == 0)
            return;
        LastProperties = paths.Count == 1 ? "single:" + paths[0] : "multi:" + paths.Count;
        if (PropertiesQuiet)
            return;
        try
        {
            if (paths.Count == 1)
            {
                SHObjectProperties(Hwnd, 2 /* SHOP_FILEPATH */, paths[0], null);
                return;
            }
            using var items = ShellItems.Of(paths);
            IntPtr data = items?.DataObject(Hwnd) ?? IntPtr.Zero;
            if (data == IntPtr.Zero)
            {
                Toast(L.T("cx.props.unavailable"));
                return;
            }
            try
            {
                SHMultiFileProperties(data, 0);
            }
            finally { Marshal.Release(data); }
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    internal void OpenWith(string path)
    {
        LastOpenWith = path;
        if (PropertiesQuiet)
            return;
        IntPtr owner = Hwnd;
        var thread = new Thread(() =>
        {
            try
            {
                var info = new OpenAsInfo { File = path, Class = null, Flags = 0x1 | 0x4 };
                SHOpenWithDialog(owner, ref info);
            }
            catch (Exception ex) { App.CrashLog(ex); }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }
}
