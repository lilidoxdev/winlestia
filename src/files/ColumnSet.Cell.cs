// Cellule d'une colonne : ne demande sa valeur que lorsqu'elle est à l'écran (la virtualisation fait le tri), annule au recyclage.
using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace WinlestiaFiles;

internal sealed class ColumnCell : TextBlock
{
    internal static readonly ColumnLoader Loader = new();
    internal static ColumnStore Store => store ??= new ColumnStore(Path.Combine(FilesSettings.Dir, "columns.json"));
    static ColumnStore? store;

    readonly ColumnDef column;
    CancellationTokenSource? pending;

    internal ColumnCell(ColumnId id)
    {
        column = ColumnDef.Of(id);
        TextTrimming = TextTrimming.CharacterEllipsis;
        VerticalAlignment = VerticalAlignment.Center;
        TextAlignment = column.Right ? TextAlignment.Right : TextAlignment.Left;
        Margin = column.Right ? new Thickness(8, 0, 16, 0) : new Thickness(12, 0, 12, 0);
        DataContextChanged += (_, _) => Load();
        Loaded += (_, _) => Load();
        Unloaded += (_, _) => Cancel();
    }

    void Cancel()
    {
        pending?.Cancel();
        pending = null;
    }

    void Load()
    {
        Cancel();
        if (DataContext is not FileItem item)
        {
            Text = "";
            return;
        }
        Text = ColumnText.Immediate(item, column.Id);
        System.Windows.Automation.AutomationProperties.SetName(this, column.Label);
        if (!column.Lazy || !IsLoaded)
            return;
        var mine = pending = new CancellationTokenSource();
        var token = mine.Token;
        Loader.Request(item.FullPath, column.Id, item.Modified, token, value => Dispatcher.BeginInvoke(() =>
        {
            if (!token.IsCancellationRequested)
                Text = value;
        }));
    }
}
