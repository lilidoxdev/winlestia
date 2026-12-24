// Menu du glisser au bouton droit, affiché au curseur avec NativeMenu (voir l'en-tête de ShortcutOps.cs).
using System;
using System.Collections.Generic;

namespace WinlestiaFiles;

internal static partial class ShortcutOps
{
    internal static readonly Dictionary<uint, string> DropIcons = new()
    {
        [(uint)DropChoice.Copy + 1] = "\uE8C8",
        [(uint)DropChoice.Move + 1] = "\uE8DE",
        [(uint)DropChoice.Link + 1] = "\uE71B"
    };

    // Modal ; Cancel si le menu est fermé sans choix. À appeler sur le fil d'interface, après la fin du glisser.
    internal static DropChoice ShowRightDropMenu(IntPtr hwnd, IReadOnlyList<string> files, string folder, int effects)
    {
        var items = new List<NativeMenu.Item?>();
        foreach (var e in RightDropChoices(files, folder, effects))
        {
            if (e.Choice == DropChoice.Cancel)
                items.Add(null);
            items.Add(new NativeMenu.Item((uint)e.Choice + 1, e.Text, Disabled: !e.Enabled));
        }
        uint id = NativeMenu.Show(hwnd, items, DropIcons);
        return id == 0 ? DropChoice.Cancel : (DropChoice)(id - 1);
    }
}
