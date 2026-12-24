// Taper le début d'un nom sélectionne l'élément, comme dans l'Explorateur (moteur : TypeSelect). Le filtre reste sur Ctrl+F.
using System.Linq;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WinlestiaFiles;

internal sealed partial class FilePane
{
    readonly TypeSelect typing = new();

    internal bool Typing(int timestamp) => typing.Active(timestamp);

    // Vrai si la frappe a été prise pour une recherche de nom, trouvée ou non.
    internal bool TypeTo(string text, int timestamp)
    {
        if (Renaming != null || List.Items.Count == 0)
            return false;
        var items = List.Items.OfType<FileItem>().ToList();
        int index = typing.Find(text, timestamp, items.Select(i => i.Name).ToList(), List.SelectedItem is FileItem current
            ? items.IndexOf(current) : -1);
        if (index < 0)
            return typing.Active(timestamp);
        var item = items[index];
        Unfold(new[] { item });
        List.SelectedItem = item;
        List.ScrollIntoView(item);
        Dispatcher.BeginInvoke(() =>
        {
            if (List.IsKeyboardFocusWithin && ReferenceEquals(List.SelectedItem, item)
                && List.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row)
                row.Focus();
        }, DispatcherPriority.Loaded);
        return true;
    }
}
