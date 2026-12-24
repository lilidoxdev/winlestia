// Banc d'intégration, lot 2 : groupes et colonnes.
#if WINLESTIA_SELFTEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinlestiaFiles;

public partial class MainWindow
{
    async Task Integ2()
    {
        string dir = await OpenFixture("lot2", "a1.txt", "a2.txt", "a3.txt", "b1.txt", "b2.txt", "c1.txt", "c2.txt", "c3.txt");
        var pane = ActivePane;
        ApplySort(new SortSpec(SortColumn.Name, true));
        await Until(() => string.Join(",", Active.Items.Select(i => i.Name)).StartsWith("a1.txt,a2.txt,a3.txt,b1.txt"));
        string Names() => string.Join(",", Selection().Select(i => i.Name).OrderBy(n => n));
        GroupSection Section(string label) => pane.Map.Sections.First(s => s.Key.Label == label);
        foreach (var mode in new[] { ViewMode.Details, ViewMode.List, ViewMode.Large })
        {
            string at = "(2) " + mode + " : ";
            SetView(mode, false);
            SetGroup(GroupSpec.For(GroupBy.Name));
            pane.CollapseAll(false);
            UpdateLayout();
            var headers = Tree<GroupHeader>(list).ToList();
            Check(at + "trois en-têtes, huit lignes", headers.Count == 3 && Tree<ListBoxItem>(list).Count() == 8,
                headers.Count + " / " + Tree<ListBoxItem>(list).Count());
            Check(at + "l'en-tête est au-dessus de sa première ligne", headers.Count == 3
                && list.ItemContainerGenerator.ContainerFromItem(Active.Items[0]) is ListBoxItem r0
                && Math.Abs(r0.TranslatePoint(new Point(), list).Y - headers[0].TranslatePoint(new Point(), list)
                .Y - GroupMap.HeaderHeight) < 6);
            Mark(pane, "a1.txt", "b1.txt", "b2.txt");
            pane.SetCollapsed(new[] { Section("B") }, true);
            UpdateLayout();
            Check(at + "replier désélectionne", Names() == "a1.txt", Names());
            Check(at + "lignes repliées absentes", Tree<ListBoxItem>(list).Count() == 6);
            HandleKey(Key.A, ModifierKeys.Control);
            Check(at + "Ctrl+A saute le groupe replié", Names() == "a1.txt,a2.txt,a3.txt,c1.txt,c2.txt,c3.txt", Names());
            list.SelectAll();
            Check(at + "sélection native filtrée aussi", list.SelectedItems.Count == 6 && SelCount == 6);
            Mark(pane, "a1.txt");
            InvertSelection();
            Check(at + "inverser saute le groupe replié", Names() == "a2.txt,a3.txt,c1.txt,c2.txt,c3.txt", Names());
            var hit = pane.RubberHit(0, 0, 5000, 100000).Select(i => i.Name).ToList();
            Check(at + "le rectangle saute le groupe replié", hit.Count == 6 && !hit.Contains("b1.txt"), string.Join(",", hit));
            Mark(pane, "a3.txt");
            string seen = Names() + " " + list.SelectedIndex + " " + Keyboard.FocusedElement + " ";
            pane.GroupStep(GroupMove.End, true);
            Check(at + "Maj+Fin saute le groupe replié", Names() == "a3.txt,c1.txt,c2.txt,c3.txt",
                seen + Names() + " " + string.Join(",", Active.Items.Select(i => i.Name)));
        }
        SetView(ViewMode.Details, false);
        Mark(pane, "a3.txt");
        pane.FocusList();
        pane.GroupStep(GroupMove.Down, false);
        Check("(2) flèche bas : en-tête suivant", Keyboard.FocusedElement is GroupHeader { Section.Key.Label: "B" },
            Keyboard.FocusedElement?.ToString() ?? "rien");
        pane.SetCollapsed(new[] { Section("B") }, false);
        pane.GroupStep(GroupMove.Down, false);

        // Suppression : un groupe replié n'est jamais touché, même après « tout sélectionner ».
        pane.SetCollapsed(new[] { Section("B") }, true);
        list.SelectAll();
        await DeleteSelectedAsync(false);
        await Until(() => Active.Items.Count == 2);
        Check("(2) supprimer épargne le groupe replié", File.Exists(Path.Combine(dir, "b1.txt")) && File.Exists(Path.Combine(dir, "b2.txt"))
            && !File.Exists(Path.Combine(dir, "a1.txt")) && !File.Exists(Path.Combine(dir, "c3.txt")));

        // Insertion rangée dans son groupe ; un élément créé par une opération ouvre le sien.
        File.WriteAllText(Path.Combine(dir, "a9.txt"), "");
        File.WriteAllText(Path.Combine(dir, "b9.txt"), "");
        Active.Sync(new[] { Path.Combine(dir, "a9.txt"), Path.Combine(dir, "b9.txt") }, false);
        Check("(2) insertion dans le bon groupe", await Until(() =>
            string.Join(",", Active.Items.Select(i => i.Name)) == "a9.txt,b1.txt,b2.txt,b9.txt"
            && pane.Map.Sections.Count == 2), string.Join(",", Active.Items.Select(i => i.Name)));
        Check("(2) le groupe reste replié après l'insertion", Section("B").Collapsed);
        pane.Unfold(new[] { Active.Find(Path.Combine(dir, "b9.txt"))! });
        Check("(2) montrer un élément replié ouvre son groupe", !Section("B").Collapsed);
        SetGroup(Active.Group with { Ascending = false });
        Check("(2) ordre décroissant", Active.Items[0].Name.StartsWith('b'));

        // Virtualisation.
        string big = Path.Combine(integRoot, "lot2gros");
        Directory.CreateDirectory(big);
        for (int i = 0; i < 1500; i++)
            File.WriteAllText(Path.Combine(big, (char)('a' + i % 26) + i.ToString("0000") + ".txt"), "");
        Active.Go(big);
        await WaitLoaded();
        await Until(() => Active.Items.Count == 1500);
        UpdateLayout();
        int made = Tree<ListBoxItem>(list).Count();
        Check("(2) groupes virtualisés", made is > 5 and < 80, made.ToString());
        list.ScrollIntoView(Active.Items[1400]);
        UpdateLayout();
        await Task.Delay(150);
        Check("(2) aucune ligne vide après un grand saut", Tree<ListBoxItem>(list).Count() >= 12,
            Tree<ListBoxItem>(list).Count().ToString());
        Check("(2) mise en vue dans un groupe lointain", list.ItemContainerGenerator.ContainerFromIndex(1400) is ListBoxItem far
            && far.TranslatePoint(new Point(), list).Y is var y && y >= 0
            && y < list.ActualHeight, pane.ListScroller()?.VerticalOffset + " y " + (list.ItemContainerGenerator.ContainerFromIndex(
            1400) as ListBoxItem)?.TranslatePoint(new Point(), list) + "/" + list.ActualHeight);
        double kept = pane.ListScroller()!.VerticalOffset;
        Active.Sync(Array.Empty<string>(), true);
        await Task.Delay(400);
        Check("(2) le défilement survit au rafraîchissement", Math.Abs(pane.ListScroller()!.VerticalOffset - kept) < 80);
        SetGroup(GroupSpec.None);
        UpdateLayout();
        Check("(2) retour sans groupe", !pane.Map.On && !Tree<GroupHeader>(list).Any() && Tree<ListBoxItem>(list).Any());

        // Colonnes : choix, ordre, largeur, tri, mémoire par dossier.
        Active.Go(dir);
        await WaitLoaded();
        Width = 1500;
        Check("(2) groupe retrouvé au retour dans le dossier", Active.Group is { By: GroupBy.Name, Ascending: false },
            Active.Group.ToString());
        SetGroup(GroupSpec.None);
        var start = pane.Columns;
        pane.SetColumns(start.Toggle(ColumnId.Created));
        UpdateLayout();
        Check("(2) colonne ajoutée", pane.Columns.Has(ColumnId.Created));
        pane.SetColumns(pane.Columns.Move(ColumnId.Created, 1).Resize(ColumnId.Created, 222));
        Check("(2) colonne déplacée et redimensionnée", pane.Columns.Columns[1] is { Id: ColumnId.Created, Width: 222 });
        pane.SortBy(ColumnId.Created);
        Check("(2) tri par une colonne lue sur disque", await Until(() => Active.Sort.Column == SortColumn.Created
            && Active.Items.Count == 4
            && Active.Items.Select(i => File.GetCreationTimeUtc(i.FullPath))
            .SequenceEqual(Active.Items.Select(i => File.GetCreationTimeUtc(i.FullPath)).OrderBy(d => d))),
            Active.Sort + " " + Active.State + " " + string.Join(", ",
            Active.Items.Select(i => i.Name + "=" + File.GetCreationTimeUtc(i.FullPath).ToString("ss.fffffff"))));
        Active.Go(integRoot);
        await WaitLoaded();
        Check("(2) les colonnes sont propres au dossier", !pane.Columns.Has(ColumnId.Created));
        Active.Back();
        await WaitLoaded();
        Check("(2) et retrouvées au retour", pane.Columns.Columns[1] is { Id: ColumnId.Created, Width: 222 });
        pane.SetColumns(start);
        ApplySort(SortSpec.Default);
    }
}
#endif
