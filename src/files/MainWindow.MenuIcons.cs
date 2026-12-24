// Glyphes des menus, par famille d'identifiants : les mêmes que dans la barre de commandes.
using System.Collections.Generic;

namespace WinlestiaFiles;

public partial class MainWindow
{
    const string IcOpen = "\uE8E5", IcTab = "\uE8A7", IcWindow = "\uE78B", IcPane = "\uE89F", IcCopy = "\uE8C8", IcPath = "\uE71B",
        IcRename = "\uE8AC",
        IcDelete = "\uE74D", IcPin = "\uE718", IcTerminal = "\uE756", IcProps = "\uE946", IcMore = "\uE712", IcRefresh = "\uE72C",
        IcUndo = "\uE7A7",
        IcConnect = "\uE8CE", IcSort = "\uE8CB", IcView = "\uECA5", IcNew = "\uE710", IcFolder = "\uE8B7", IcMove = "\uE8DE",
        IcExtract = "\uE8DA",
        IcCopyTo = "\uF413", IcClose = "\uE8BB";

    static readonly Dictionary<uint, string> cxIcons = new()
    {
        [CxNewFolder] = "\uE8F4",
        [CxPaste] = "\uE77F",
        [CxRefresh] = IcRefresh,
        [CxUndo] = IcUndo,
        [CxRedo] = "\uE7A6",
        [CxPath] = IcPath,
        [CxFolderProps] = IcProps,
        [CxMore] = IcMore,
        [CxSettings] = "\uE713",
        [CxOpen] = IcOpen,
        [CxOpenWith] = "\uE7AC",
        [CxCut] = "\uE8C6",
        [CxCopy] = IcCopy,
        [CxRename] = IcRename,
        [CxDelete] = IcDelete,
        [CxProps] = IcProps,
        [CxNewTab] = IcTab,
        [CxPin] = IcPin,
        [CxTerminal] = IcTerminal,
        [CxInvert] = "\uE8B3",
        [CxOpenOther] = IcPane,
        [CxCopyTo] = IcCopyTo,
        [CxMoveTo] = IcMove,
        [CxExtractAll] = IcExtract,
        [CxCompress] = "\uF012",
        [CxRestore] = IcUndo,
        [CxDeleteForever] = IcDelete,
        [CxEmptyBin] = IcDelete,
        [CxConnect] = IcConnect,
        [CxDriveBase + (uint)DriveAction.Eject] = "\uF847",
        [CxDriveBase + (uint)DriveAction.Rename] = IcRename,
        [CxDriveBase + (uint)DriveAction.Clean] = "\uEA99",
        [CxDriveBase + (uint)DriveAction.Disconnect] = "\uE8CD"
    };

    static readonly Dictionary<uint, string> pageIcons = new()
    {
        [PgOpen] = IcOpen,
        [PgTab] = IcTab,
        [PgWindow] = IcWindow,
        [PgFavorite] = IcPin,
        [PgShow] = IcFolder,
        [PgCopy] = IcPath,
        [PgConnect] = IcConnect,
        [PgRefresh] = IcRefresh,
        [PgProperties] = IcProps
    };

    static readonly Dictionary<uint, string> tabIcons = new()
    {
        [TabNew] = IcNew,
        [TabDuplicate] = IcCopy,
        [TabDetach] = IcWindow,
        [TabReopen] = IcUndo,
        [TabClose] = IcClose
    };

    static readonly Dictionary<uint, string> treeIcons = new()
    {
        [1] = IcOpen,
        [2] = IcTab,
        [3] = IcPane,
        [4] = IcTerminal,
        [5] = IcPath,
        [6] = IcMore
    };

    static readonly Dictionary<uint, string> viewIcons = new()
    {
        [9] = "\uE8B3",
        [10] = IcTerminal,
        [11] = IcPane,
        [12] = IcCopy,
        [13] = IcMove,
        [14] = "\uE90D",
        [15] = IcProps
    };

#if WINLESTIA_SELFTEST
    internal static IEnumerable<string> AllMenuIcons()
    {
        foreach (var family in new[] { cxIcons, pageIcons, tabIcons, treeIcons, viewIcons, Sidebar.MenuIcons, ShortcutOps.DropIcons })
            foreach (var icon in family.Values)
                yield return icon;
        foreach (var icon in new[] { IcSort, IcView, IcNew })
            yield return icon;
    }
#endif
}
