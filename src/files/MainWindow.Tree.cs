// Menu d'un dossier de l'arborescence : chaque commande vise ce dossier, jamais la sélection de la liste.
using System.Collections.Generic;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    internal static List<NativeMenu.Item?> FolderMenuItems() => new()
    {
        new(1, L.T("cx.open")),
        new(2, L.T("cx.opennewtab")),
        new(3, L.T("pane.open")),
        null,
        new(4, L.T("cmd.terminal")),
        new(5, L.T("cx.copypath.full")),
        null,
        new(6, L.T("cx.more")),
    };

    void ShowFolderMenu(string path) => RunFolderMenu(path, NativeMenu.Show(Hwnd, FolderMenuItems(), treeIcons));

    internal void RunFolderMenu(string path, uint id)
    {
        switch (id)
        {
            case 1:
                Active.Go(path);
                break;
            case 2:
                OpenInNewTab(path);
                break;
            case 3:
                OpenInOther(path);
                break;
            case 4:
                OpenTerminal(path);
                break;
            case 5:
                CopyPaths(new List<FileItem> { PathItem(path) });
                break;
            case 6:
                ShowShellMenuFor(new List<FileItem> { PathItem(path) }, true);
                break;
        }
    }
}
