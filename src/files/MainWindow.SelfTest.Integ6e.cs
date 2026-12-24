// Banc d'intégration : affichage par dossier et vues.
#if WINLESTIA_SELFTEST
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinlestiaFiles;

public partial class MainWindow
{
    async Task Integ6E()
    {
        string root = await OpenFixture("lot6e", "a.txt", "b.txt", "c.log", "images\\", "autre\\");
        string images = Path.Combine(root, "images"), other = Path.Combine(root, "autre");
        for (int i = 0; i < 40; i++)
            File.WriteAllText(Path.Combine(images, $"photo{i:00}.txt"), "x");
        File.WriteAllText(Path.Combine(other, "x.txt"), "x");
        async Task At(string folder)
        {
            Active.Go(folder);
            await WaitLoaded();
            list.UpdateLayout();
        }
        await At(images);
        SetView(ViewMode.Large);
        ApplySort(new SortSpec(SortColumn.Name, false));
        SetGroup(GroupSpec.For(GroupBy.Type));
        await At(other);
        Check("(6e) un autre dossier garde l'affichage commun", view == ViewMode.Details && Active.Sort == FilesSettings.InitialSort()
            && Active.Group.By == GroupBy.None,
            $"{view} {Active.Sort} {Active.Group}");
        await At(images);
        Check("(6e) le dossier retrouve sa vue, son tri et son groupe", view == ViewMode.Large
            && Active.Sort == new SortSpec(SortColumn.Name, false)
            && Active.Group.By == GroupBy.Type, $"{view} {Active.Sort} {Active.Group}");
        Check("(6e) ordre appliqué au chargement", Active.Items[0].Name == "photo39.txt", Active.Items[0].Name);
        Active.Back();
        await WaitLoaded();
        Check("(6e) Précédent rend l'affichage du dossier d'avant", view == ViewMode.Details && !Active.Group.By.Equals(GroupBy.Type));
        await At(images);
        ActivePane.Zoom(1);
        Check("(6e) molette : un cran de plus dans Grandes icônes", view == ViewMode.Large && ActivePane.IconSize == 136);
        await At(root);
        await At(images);
        Check("(6e) taille d'icône mémorisée", ActivePane.IconSize == 136, ActivePane.IconSize + "");
        ResetFolderView();
        Check("(6e) rétablir l'affichage du dossier", view == ViewMode.Details && !Prefs.Has(images) && Active.Group.By == GroupBy.None);

        await At(images);
        var seen = Enumerable.Range(0, 12).Select(_ => { ActivePane.Zoom(-1); return (view, ActivePane.IconSize); }).ToList();
        Check("(6e) molette : le plus petit cran est Contenu", view == ViewMode.Content, string.Join(" ", seen));
        var sizes = Enumerable.Range(0, 12).Select(_ => { ActivePane.Zoom(1); return (view, ActivePane.IconSize); }).Distinct().Count();
        Check("(6e) molette : dix crans jusqu'aux très grandes", view == ViewMode.Huge && sizes == 10, sizes + "");
        foreach (var (key, mode) in viewDigits.Select((m, i) => (Key.D1 + i, m)))
        {
            HandleKey(key, ModifierKeys.Control | ModifierKeys.Shift);
            list.UpdateLayout();
            var box = Tree<ListBoxItem>(list).FirstOrDefault();
            Check($"(6e) Ctrl+Maj+{key - Key.D0} : {ViewName(mode)}", view == mode && box is { ActualHeight: > 10 }
                && Tree<TextBlock>(box).Any(t => t.Text == Active.Items[0].DisplayName),
                $"{view} {box?.ActualWidth}x{box?.ActualHeight}");
            list.UnselectAll();
            var cell = ActivePane.Cell;
            ActivePane.RubberStart(new Point(2, 2), false);
            ActivePane.RubberMove(new Point(mode is ViewMode.Content or ViewMode.Details ? 60 : cell.W * 1.5, cell.H * 0.5));
            ActivePane.RubberEnd();
            Check($"(6e) rectangle : {ViewName(mode)}", list.SelectedItems.Count == (mode is ViewMode.Content or ViewMode.Details ? 1 : 2),
                list.SelectedItems.Count + "");
        }
        SetView(ViewMode.Content);
        ApplySort(new SortSpec(SortColumn.Name, true));
        ApplyViewToAll();
        await At(other);
        Check("(6e) appliquer à tous les dossiers", view == ViewMode.Content && Active.Sort == new SortSpec(SortColumn.Name, true)
            && !Prefs.Has(images));
        ResetSort();
        SetView(ViewMode.Details);
        ApplyViewToAll();
        Check("(6e) retour au réglage d'origine", FilesSettings.InitialSort() == SortSpec.Default
            && FilesSettings.InitialView() == "details");
    }
}
#endif
