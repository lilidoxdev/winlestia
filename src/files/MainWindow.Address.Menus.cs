// Menus du fil d'Ariane : sous-dossiers derrière chaque chevron, segments repliés, emplacements récents.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    Button recent = null!;

    // Au-delà, un menu ne se parcourt plus ; le dossier lui-même montre tout.
    const int MenuFolders = 200;

    static string MenuText(string name) => name.Replace("&", "&&");

    Button Chevron(string parent, string? next)
    {
        var b = UI.Flat(UI.Glyph("\uE76C", 9), 30, new CornerRadius(M3.Small));
        b.Width = 20;
        b.Padding = new Thickness(0);
        b.Foreground = UI.Label;
        b.Tag = "chevron";
        string name = Words.Of("Folders in ", "Dossiers de ", "Carpetas de ", "Папки в ")
            + (Path.GetFileName(parent.TrimEnd('\\')) is { Length: > 0 } n ? n : parent);
        Accessible(b, name);
        b.ToolTip = name;
        b.Click += (_, _) => Fire(() => ShowSubfolders(parent, next));
        return b;
    }

    async Task ShowSubfolders(string parent, string? next)
    {
        var tab = Active;
        string from = tab.Location;
        bool hidden = FolderTab.ShowHidden;
        var found = await Task.Run(() => FolderTreeView.List(parent, hidden));
        // Un partage lent a pu répondre après un changement de dossier : ce menu ne correspond plus à rien.
        if (closed || !ReferenceEquals(tab, Active) || tab.Location != from)
            return;
        var items = found.Take(MenuFolders).Select((f, i) => (NativeMenu.Item?)new NativeMenu.Item((uint)i + 1, MenuText(f.Name),
            next != null && string.Equals(f.Name, next, StringComparison.OrdinalIgnoreCase))).ToList();
        if (items.Count == 0)
            items.Add(new(0, Words.Of("No subfolder", "Aucun sous-dossier", "Ninguna subcarpeta", "Нет вложенных папок"), false, true));
        if (found.Count > MenuFolders)
            items.Add(new(0,
                Words.Of("Open the folder to see the rest", "Ouvrez le dossier pour voir la suite", "Abra la carpeta para ver el resto",
                "Откройте папку, чтобы увидеть остальное"), false, true));
        uint id = NativeMenu.Show(Hwnd, items);
        if (id != 0 && id <= found.Count)
            tab.Go(found[(int)id - 1].Path);
    }

    Button MoreCrumbs()
    {
        var b = UI.Flat("…", 30, new CornerRadius(M3.Small));
        b.Width = 36;
        b.Padding = new Thickness(0);
        b.Foreground = UI.Label;
        string name = Words.Of("Folders above", "Dossiers parents", "Carpetas superiores", "Родительские папки");
        Accessible(b, name);
        b.ToolTip = name;
        b.Click += (_, _) => ShowFoldedCrumbs();
        return b;
    }

    // Segments repliés faute de place.
    void ShowFoldedCrumbs()
    {
        var folded = crumbs.Children.OfType<Button>().Where(b => b.Visibility != Visibility.Visible && b.Tag is string t
            && t != "chevron").ToList();
        var items = folded.Select((b, i) => (NativeMenu.Item?)new NativeMenu.Item((uint)i + 1, MenuText(
            System.IO.Path.GetFileName(((string)b.Tag).TrimEnd('\\')) is { Length: > 0 } n ? n : ((string)b.Tag).TrimEnd('\\')))).ToList();
        uint id = NativeMenu.Show(Hwnd, items);
        if (id != 0 && id <= folded.Count)
            Active.Go((string)folded[(int)id - 1].Tag);
    }

    // Tout l'historique de l'onglet, du plus récent au plus ancien, l'emplacement actuel coché.
    void ShowHistory()
    {
        var tab = Active;
        var entries = Enumerable.Reverse(tab.History(false)).Select(h => (h.Path, h.Offset)).Append((Path: tab.Location, Offset: 0))
            .Concat(tab.History(true).Select(h => (h.Path, h.Offset))).ToList();
        uint id = NativeMenu.Show(Hwnd, entries.Select((h, i) =>
            (NativeMenu.Item?)new NativeMenu.Item((uint)i + 1, MenuText(PlaceLabel(h.Path)), h.Offset == 0)).ToList());
        if (id != 0 && id <= entries.Count && entries[(int)id - 1].Offset != 0)
            tab.Jump(entries[(int)id - 1].Offset);
    }
}
