// Étape 4a : ouvrir, presse-papiers (CF_HDROP + Preferred DropEffect), renommer (en place), supprimer, nouveau dossier, tout sélectionner.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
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
    // Fichiers à coller ; null = rien à coller, ou presse-papiers gardé par un autre programme (message affiché).
    async Task<ClipFiles?> ReadClipboardAsync()
    {
        var clip = await ClipboardAccess.ReadAsync(Hwnd);
        if (clip.State == ClipState.Busy)
            Toast(L.T("clip.busy"));
        return clip.State == ClipState.Done ? clip : null;
    }

    // Lit CF_HDROP et Preferred DropEffect (ce qu'écrit l'Explorateur) et exécute une copie ou un déplacement vers le dossier courant
    // (ou donné).
    internal async Task<OpResult?> PasteAsync(string? destination = null, PaneTarget? at = null)
    {
        at ??= Target();
        string dest = destination ?? at.Folder;
        if (dest.Length == 0 || Places.IsPage(dest) || renaming != null)
            return null;
        if (VirtualFolders.IsRecycle(dest) || ArchivePath.TrySplit(dest, out _, out _))
        {
            Toast(L.T(VirtualFolders.IsRecycle(dest) ? "bin.restorefirst" : "zip.readonly"));
            return null;
        }
        if (await ReadClipboardAsync() is not { } clip)
            return null;
        bool move = (clip.Effect & 2) != 0;
        var watch = WatchSet();
        watch.Add(Norm(dest));
        var result = await FileOps.Copy(Hwnd, clip.Files, dest, move, watch);
        journal.Record(result);
        ApplyResult(result, true, at);
        if (move && !result.Aborted && result.Error == null && GetClipboardSequenceNumber() == clip.Sequence)
        {
            SetCut(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            await ClipboardAccess.ClearAsync(Hwnd, clip.Sequence);
        }
        return result;
    }

    // ---- suppression / nouveau dossier ----

    internal async Task<OpResult?> DeleteAsync(IReadOnlyList<FileItem> items, bool permanent, PaneTarget? at = null,
        bool outside = false)
    {
        at ??= Target();
        items = items.ToArray();   // figés avant la confirmation
        if (items.Count == 0)
            return null;
        // Une cible hors de la liste (dossier de l'arbre, favori) est un vrai dossier, même si l'onglet montre la Corbeille ou une archive.
        if (!outside)
        {
            if (at.Tab.Virtual == VirtualKind.Recycle)
            {
                await DeleteFromBinAsync(items, at);
                return null;
            }
            if (RefuseVirtual())
                return null;
        }
        if (RefuseAmbiguous(items.Select(i => i.FullPath).ToArray()))
            return null;
        if (permanent && !ConfirmDialog.Ask(this, L.T("del.perm.title"),
            items.Count == 1 ? L.T("del.perm.one", items[0].Name)
                             : L.N("del.perm.many.one", "del.perm.many.many", items.Count),
                                 L.T("del.perm.confirm")))
            return null;
        var result = await FileOps.Delete(Hwnd, items.Select(i => i.FullPath).ToList(), permanent, WatchSet());
        if (permanent)
        {
            if (result.Log.Count > 0)
                journal.RecordPermanentDelete();
        }
        else
            journal.Record(result);
        ApplyResult(result, false, at);
        return result;
    }

    Task<OpResult?> DeleteSelectedAsync(bool permanent) => renaming != null ? Task.FromResult<OpResult?>(null) : DeleteAsync(Selection(),
        permanent);

    internal Task<FileItem?> NewFolderAsync() => NewFolderAsync(Target());

    async Task<FileItem?> NewFolderAsync(PaneTarget at)
    {
        var tab = at.Tab;
        if (RefuseVirtual() || tab.Location.Length == 0 || Places.IsPage(tab.Location)
            || tab.State is LoadState.Denied or LoadState.NotFound or LoadState.Failed)
            return null;
        var watch = WatchSet();
        var result = await FileOps.NewFolder(Hwnd, tab.Location, L.T("cmd.newfolder"), watch);
        journal.Record(result);
        ApplyResult(result, true, at);
        var made = result.Added.FirstOrDefault(i => string.Equals(ParentOf(i.FullPath), Norm(tab.Location),
            StringComparison.OrdinalIgnoreCase));
        if (made == null || !StillCurrent(at))
            return null;
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        if (!StillCurrent(at))
            return null;
        // La surveillance du dossier a pu ajouter sa propre fiche avant la nôtre : on renomme celle que la liste montre.
        made = tab.Find(made.FullPath) ?? made;
        BeginRename(made);
        return made;
    }

    // Le renommage vit dans FilePane.Rename.cs ; la coque ne fait que le demander au volet actif.
    void RenameSelected() => ActivePane.RenameSelected();
    internal void BeginRename(FileItem item) => ActivePane.BeginRename(item);
    internal Task CommitRename() => ActivePane.CommitRename();
    void CancelRename() => ActivePane.CancelRename();

    // Masquage / dépôt d'onglet : rien ne doit rester armé.
    void EndOpsState()
    {
        foreach (var pane in panes)
        {
            pane.CancelRename();
            pane.ClickArm++;
        }
        SetCut(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    // ---- undo / redo -----------------------------------------------------------------------------------------

    // Commun à toutes les fenêtres, comme dans l'Explorateur : Ctrl+Z annule la dernière opération, où qu'elle ait été faite.
    static readonly UndoJournal sharedJournal = new();
    internal UndoJournal journal => sharedJournal;

    // Cette fenêtre, le temps d'une annulation. Fermée entre-temps : plus de propriétaire, et un doute vaut refus.
    UndoContext UndoFrom() => new(() => closed ? IntPtr.Zero : Hwnd, WatchSet, AskUnsure);

#if WINLESTIA_SELFTEST
    internal static Func<string, bool>? UnsureProbe;
#endif

    bool AskUnsure(string name)
    {
#if WINLESTIA_SELFTEST
        if (UnsureProbe != null)
            return UnsureProbe(name);
#endif
        return !closed && ConfirmDialog.Ask(this, L.T("undo.unsure.title"), L.T("undo.unsure.body", name), L.T("undo.unsure.confirm"));
    }

    // Renvoie le texte du toast (aussi affiché). Une suppression définitive ne peut pas être annulée et le dit.
    internal async Task<string> UndoAsync(PaneTarget? at = null)
    {
        at ??= Target();
        if (renaming != null)
            return "";
        var ran = await journal.UndoAsync(UndoFrom());
        return Report(ran, L.T("undo.done"), L.T("undo.nothing"), at);
    }

    internal async Task<string> RedoAsync(PaneTarget? at = null)
    {
        at ??= Target();
        if (renaming != null)
            return "";
        var ran = await journal.RedoAsync(UndoFrom());
        return Report(ran, L.T("redo.done"), L.T("redo.nothing"), at);
    }

    string Report((UndoEntry Entry, OpResult? Result)? ran, string verb, string none, PaneTarget at)
    {
        string text;
        if (ran == null)
            text = none;
        else if (ran.Value.Entry.Irreversible)
            text = L.T("undo.cannot", ran.Value.Entry.Why);
        else
        {
            var r = ran.Value.Result!;
            if (r.Aborted && r.Log.Count == 0 && r.Error == null)
                return "";   // refusé par l'utilisateur : rien n'a été fait
            ApplyResult(r, true, at);
            if (r.Error != null)
            {
                text = r.Refused ? r.Error : L.T("op.failed", r.Error);
                at.Tab.Reload();
            }
            else
                text = L.T("fmt.colon", verb, ran.Value.Entry.Label);
        }
        Toast(text);
        return text;
    }

}

// ListBox avec une multi-sélection ponctuelle publique (une seule notification de sélection, pas une par élément).
internal sealed class BulkListBox : ListBox
{
    internal void Select(System.Collections.IEnumerable items) => SetSelectedItems(items);
}
