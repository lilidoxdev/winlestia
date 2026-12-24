// Raccourcis de la coque vers le volet actif, pour les commandes lancées par l'utilisateur. Une opération qui attend capture Target()
// à son début et ne relit plus le volet actif ensuite.
using System.Windows.Controls;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    PaneTarget Target() => new(ActivePane, Active, Active.Location, Selection());
    bool StillCurrent(PaneTarget at) => at.Still(ActivePane, ActivePane.Tab);

    BulkListBox list => ActivePane.List;
    ViewMode view => ActivePane.View;
    TextBox renameBox => ActivePane.RenameBox;
    FileItem? renaming => ActivePane.Renaming;
    ref int clickArm => ref ActivePane.ClickArm;
}
