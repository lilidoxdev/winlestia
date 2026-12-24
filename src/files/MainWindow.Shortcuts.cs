// Raccourcis (.lnk), « Copier vers… », « Déplacer vers… » et menu du glisser au bouton droit (moteur : ShortcutOps).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    const int MK_RBUTTON = 2, MK_ALT = 0x20, DROPEFFECT_LINK = 4;
    // Bouton du glisser entrant : au dépôt, il est déjà relâché et n'est plus annoncé.
    bool dndRight;
    // Remplacé au banc : le menu natif est modal.
    internal static Func<IntPtr, IReadOnlyList<string>, string, int, DropChoice> AskRightDrop = ShortcutOps.ShowRightDropMenu;

    internal async Task<OpResult?> MakeLinksAsync(IReadOnlyList<string> targets, PaneTarget at) =>
        targets.Count == 0 || RefuseVirtual() ? null
            : Finish(await ShortcutOps.CreateAsync(Hwnd, targets, at.Folder, WatchSet()), true, at);

    internal async Task<OpResult?> PasteLinksAsync(PaneTarget at) =>
        RefuseVirtual() || await ReadClipboardAsync() is not { } clip ? null
            : Finish(await ShortcutOps.CreateAsync(Hwnd, clip.Files, at.Folder, WatchSet()), true, at);

    internal async Task<OpResult?> SendToFolderAsync(IReadOnlyList<string> paths, bool move, PaneTarget at) =>
        paths.Count == 0 || RefuseVirtual() ? null
            : Finish(await ShortcutOps.SendToAsync(this, paths, move, at.Folder, WatchSet()), false, at);

    // Un glisser droit vise un dossier dès qu'une des actions du menu y est possible.
    static int RightEffect(string[] files, string folder, int allowed) =>
        folder.Length > 0 && ShortcutOps.RightDropChoices(files, folder, allowed).Any(c => c.Choice != DropChoice.Cancel && c.Enabled)
            ? (allowed & DROPEFFECT_COPY) != 0 ? DROPEFFECT_COPY : allowed & -allowed : 0;

    async Task RunRightDrop(string[] files, string dest, int allowed, FilePane? over)
    {
        try
        {
            // Le menu est modal : la source doit d'abord avoir fini son glisser.
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            await DropAsAsync(AskRightDrop(Hwnd, files, dest, allowed), files, dest, over);
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    async Task RunLinkDrop(string[] files, string dest, FilePane? over)
    {
        try
        {
            await DropAsAsync(DropChoice.Link, files, dest, over);
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    internal async Task<OpResult?> DropAsAsync(DropChoice choice, IReadOnlyList<string> files, string dest, FilePane? over = null)
    {
        if (choice == DropChoice.Cancel)
            return null;
        var at = over?.Tab is { } shown ? new PaneTarget(over, shown, shown.Location, over.Selection()) : Target();
        var watch = WatchSet();
        watch.Add(Norm(dest));
        return Finish(await ShortcutOps.DropAsync(Hwnd, choice, files, dest, watch),
            string.Equals(Norm(dest), Norm(at.Folder), StringComparison.OrdinalIgnoreCase), at);
    }
}
