// Bouton et sous-menu « Nouveau » : dossier, raccourci, puis les modèles de documents de Windows (NewItems).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    // Au-delà, le menu s'ouvre avec ce qui est déjà lu : un clic ne doit jamais paraître sans effet.
    const int MenuWaitMs = 500;
    const uint CxNewBase = 200;

    static Task PrepareNewItems() => Task.WhenAny(NewItems.LoadAsync(), Task.Delay(MenuWaitMs));

    // Le raccourci d'abord, les documents ensuite.
    static List<NativeMenu.Item?> NewItemEntries(IReadOnlyList<NewItemTemplate> models)
    {
        var items = new List<NativeMenu.Item?>();
        for (int i = 0; i < models.Count; i++)
            if (models[i].Kind == NewItemKind.Shortcut)
                items.Add(new(CxNewBase + (uint)i, models[i].Name));
        if (items.Count > 0 && models.Count > items.Count)
            items.Add(null);
        for (int i = 0; i < models.Count; i++)
            if (models[i].Kind != NewItemKind.Shortcut)
                items.Add(new(CxNewBase + (uint)i, models[i].Name));
        return items;
    }

    async Task ShowNewMenuAsync()
    {
        var at = Target();
        await PrepareNewItems();
        if (closed || !StillCurrent(at) || RefuseVirtual())
            return;
        var models = NewItems.Cached;
        var items = new List<NativeMenu.Item?> { new(CxNewFolder, L.M("cmd.newfolder", "Ctrl+Shift+N")) };
        items.AddRange(NewItemEntries(models));
        uint id = NativeMenu.Show(Hwnd, items, cxIcons);
        if (id == CxNewFolder)
            await NewFolderAsync(at);
        else if (id >= CxNewBase && id - CxNewBase < models.Count)
            await NewItemAsync(models[(int)(id - CxNewBase)], at);
    }

    // Crée dans le dossier visé à l'ouverture du menu, puis propose aussitôt le nom.
    internal async Task<FileItem?> NewItemAsync(NewItemTemplate model, PaneTarget at)
    {
        if (RefuseVirtual() || at.Folder.Length == 0 || Places.IsPage(at.Folder))
            return null;
        var result = await NewItems.CreateAsync(Hwnd, at.Folder, model, WatchSet());
        Finish(result, true, at);
        // Le raccourci est nommé par l'assistant de Windows.
        if (model.Kind == NewItemKind.Shortcut || NewItems.CreatedPath(result) is not { } path || !StillCurrent(at))
            return null;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (!StillCurrent(at) || at.Tab.Find(path) is not { } made)
            return null;
        BeginRename(made);
        return made;
    }

    // Suite commune d'une opération : journal d'annulation, listes, et l'erreur dite à l'utilisateur.
    OpResult? Finish(OpResult? result, bool select, PaneTarget at)
    {
        if (result == null)
            return null;
        journal.Record(result);
        ApplyResult(result, select, at);
        if (result.Error != null)
            Toast(result.Error);
        return result;
    }
}
