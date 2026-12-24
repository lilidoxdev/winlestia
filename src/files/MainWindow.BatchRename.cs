// Renommage en série : la fenêtre propose, FileOps exécute, le journal garde une seule entrée.
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    internal void BatchRename(PaneTarget at)
    {
        if (RefuseVirtual() || at.Selection.Count < 2)
            return;
        BatchRenameWindow.Show(this, at.Selection.Select(i => i.FullPath).ToList(), steps => Fire(() => RenameManyAsync(steps, at)));
    }

    internal async Task<OpResult> RenameManyAsync(IReadOnlyList<RenamePair> steps, PaneTarget at)
    {
        var result = await FileOps.RenameMany(Hwnd, steps, WatchSet);
        journal.Record(result);
        ApplyResult(result, true, at);
        if (result.Error != null)
        {
            Toast(result.Refused ? result.Error : L.T("op.failed", result.Error));
            at.Tab.Reload();
        }
        return result;
    }
}
