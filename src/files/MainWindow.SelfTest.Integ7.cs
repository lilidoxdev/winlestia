// Banc d'intégration : fil d'Ariane, historique, plein écran, options, barre d'état, bibliothèques, noms accessibles.
#if WINLESTIA_SELFTEST
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinlestiaFiles;

public partial class MainWindow
{
    async Task Integ7()
    {
        while (tabs.Count > 1)
            CloseTab(tabs[^1]);
        string root = await OpenFixture("lot7", "a.txt", "b.txt", "alpha\\", "beta & co\\", "gamma\\", "sys\\");
        string alpha = Path.Combine(root, "alpha"), deep = Path.Combine(alpha, "un", "deux", "trois");
        Directory.CreateDirectory(deep);
        async Task At(string folder)
        {
            Active.Go(folder);
            await WaitLoaded();
            crumbs.UpdateLayout();
        }

        // ---- fil d'Ariane ----
        await At(alpha);
        var chevrons = crumbs.Children.OfType<Button>().Where(b => b.Tag as string == "chevron").ToList();
        var segments = crumbs.Children.OfType<Button>().Where(b => b.Tag is string t && t != "chevron").ToList();
        Check("(7) un chevron nommé derrière chaque segment", chevrons.Count == segments.Count
            && chevrons.All(b => AutomationProperties.GetName(b).Length > 0),
            $"{chevrons.Count}/{segments.Count}");
        var menu = await WithMenu(() => chevrons[^2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), items =>
            items.First(i => i.Text.StartsWith("beta")).Id);
        Check("(7) chevron : sous-dossiers, esperluette doublée, dossier du chemin coché", menu.Count == 4
            && menu.Any(i => i.Text == "beta && co")
            && menu.Single(i => i.Checked).Text == "alpha", string.Join(",", menu.Select(i => i.Text)));
        Check("(7) chevron : ouvre le sous-dossier choisi", await Until(() => Path.GetFileName(Active.Location) == "beta & co"),
            Active.Location);
        await WaitLoaded();
        menu = await WithMenu(() => crumbs.Children.OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), _ => 0);
        Check("(7) chevron final sans sous-dossier : entrée inactive", menu.Count == 1 && menu[0].Disabled);
        Check("(7) le segment courant reste celui qui passe en saisie", currentCrumb?.Tag as string == Active.Location);
        await At(deep);
        double was = Width;
        Width = MinWidth;
        await Until(() => crumbMore != null && crumbs.Children.Contains(crumbMore));
        menu = crumbMore != null && crumbs.Children.Contains(crumbMore) ? await WithMenu(ShowFoldedCrumbs, items => items[0].Id) : new();
        Check("(7) segments repliés : menu", menu.Count > 0
            && await Until(() => Active.Location == Path.GetPathRoot(deep)), menu.Count + " " + Active.Location);
        Width = was;

        // ---- mosaïques et contenu : le type est écrit ----
        await At(root);
        foreach (var mode in new[] { ViewMode.Tiles, ViewMode.Content })
        {
            SetView(mode);
            var type = Active.Items.First(i => i.Name == "a.txt").TypeLabel;
            Check("(7) type visible : " + mode, await Until(() => Tree<TextBlock>(list).Any(t => t.Text == type)), type);
        }
        SetView(ViewMode.Details);

        // ---- historique ----
        await At(root);
        await At(alpha);
        Active.Back();
        await WaitLoaded();
        menu = await WithMenu(ShowHistory, items => items.First().Id);
        Check("(7) historique : actuel coché, plus récent en haut", menu.Count >= 3 && menu[0].Text == MenuText(alpha) && menu[1].Checked
            && menu[1].Text == MenuText(root)
            && await Until(() => Active.Location == alpha), string.Join(",", menu.Select(i => i.Text)));

        // ---- plein écran ----
        WindowRect(Hwnd, out var before);
        HandleKey(Key.F11, ModifierKeys.None);
        var info = new ScreenInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<ScreenInfo>() };
        ScreenData(ScreenOf(Hwnd, 2), ref info);
        WindowRect(Hwnd, out var full);
        Check("(7) F11 couvre l'écran entier", FullScreen && full.Equals(info.Monitor)
            && frame.Margin == new Thickness(), $"{full.Right}x{full.Bottom}");
        HandleKey(Key.F11, ModifierKeys.None);
        WindowRect(Hwnd, out var after);
        Check("(7) F11 rend la place d'avant", !FullScreen && after.Equals(before));

        // ---- fichiers protégés ----
        string secret = Path.Combine(root, "protege.txt"), hid = Path.Combine(root, "cache.txt"), folder = Path.Combine(root, "sys");
        File.WriteAllText(secret, "x");
        File.WriteAllText(hid, "x");
        File.SetAttributes(secret, FileAttributes.Hidden | FileAttributes.System);
        File.SetAttributes(hid, FileAttributes.Hidden);
        File.SetAttributes(folder, FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System);
        await At(root);
        SetShowHidden(true);
        await Until(() => Active.Find(hid) != null);
        await WaitLoaded();
        Check("(7) fichiers cachés visibles, protégés non", Active.Find(hid) != null && Active.Find(secret) == null
            && Active.Find(folder) == null
            && FolderTreeView.List(root, true).All(d => d.Name != "sys"));
        File.AppendAllText(secret, "y");
        await Task.Delay(700);
        Check("(7) un protégé modifié n'apparaît pas par la surveillance", Active.Find(secret) == null);
        SetShowSystem(true);
        Check("(7) option : protégés visibles", await Until(() => Active.Find(secret) != null && Active.Find(folder) != null)
            && FolderTreeView.List(root, true).Any(d => d.Name == "sys"));
        SetShowSystem(false);
        SetShowHidden(false);
        await Until(() => Active.Find(hid) == null);
        await WaitLoaded();
        Check("(7) tout redevient caché", Active.Find(hid) == null && Active.Find(secret) == null);
        File.SetAttributes(folder, FileAttributes.Directory);

        // ---- simple clic ----
        async Task Release(string name, bool pressed)
        {
            var item = Active.Items.First(i => i.Name == name);
            list.SelectedItem = item;
            ActivePane.DragItem = pressed ? item : null;
            list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0,
                MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
            await Task.Delay(120);
        }
        await Release("alpha", true);
        Check("(7) simple clic désactivé : sélectionne seulement", Active.Location == root);
        FilesSettings.Update(s => s.SingleClick = true);
        await Release("alpha", false);
        Check("(7) simple clic : un glisser n'ouvre rien", Active.Location == root);
        await Release("alpha", true);
        Check("(7) simple clic : ouvre", await Until(() => Active.Location == alpha), Active.Location);
        FilesSettings.Update(s => s.SingleClick = false);
        await WaitLoaded();

        // ---- onglets rouverts ----
        SaveTabs();
        Check("(7) onglets non mémorisés sans le réglage", FilesSettings.Data.Tabs == null && SavedTabs() == null);
        FilesSettings.Update(s => s.ReopenTabs = true);
        await At(root);
        var second = AddTab(alpha);
        AddTab(deep);
        Activate(second);
        SaveTabs();
        var saved = SavedTabs();
        Check("(7) onglets mémorisés, l'actif marqué", saved is { Count: 3 } && saved[0] == root && saved[1] == "|" + alpha
            && saved[2] == deep,
            string.Join(" ; ", saved ?? new()));
        foreach (var t in tabs.Skip(1).ToList())
            CloseTab(t);
        RestoreTabs(saved);
        Check("(7) onglets rouverts dans l'ordre, le même devant",
            tabs.Select(t => t.Active.Location).SequenceEqual(new[] { root, alpha, deep }) && activeView == tabs[1],
            string.Join(" ; ", tabs.Select(t => t.Active.Location)));
        foreach (var t in tabs.Skip(1).ToList())
            CloseTab(t);
        FilesSettings.Update(s => s.ReopenTabs = false);
        SaveTabs();
        await WaitLoaded();

        // ---- barre d'état ----
        SetStatusBar(false);
        UpdateLayout();
        bool off = !ActivePane.Status.IsVisible;
        SetStatusBar(true);
        UpdateLayout();
        Check("(7) barre d'état masquable", off && ActivePane.Status.IsVisible);

        // ---- bibliothèques ----
        string kept = Libraries.Root, libs = Path.Combine(root, "libs");
        Directory.CreateDirectory(libs);
        string Lib(
            params string[] urls) => "<?xml version=\"1.0\"?><libraryDescription "
            + "xmlns=\"http://schemas.microsoft.com/windows/2009/library\"><searchConnectorDescriptionList>"
            + string.Concat(
            urls.Select(
            u => $"<searchConnectorDescription><simpleLocation><url>"
                + $"{System.Security.SecurityElement.Escape(u)}</url></simpleLocation></searchConnectorDescription>"))
            + "</searchConnectorDescriptionList></libraryDescription>";
        File.WriteAllText(Path.Combine(libs, "Projets.library-ms"), Lib(alpha, Path.Combine(root, "beta & co"), "mapi://x"));
        File.WriteAllText(Path.Combine(libs, "Seul.library-ms"), Lib(alpha));
        File.WriteAllText(Path.Combine(libs, "Casse.library-ms"), "<pas du xml");
        try
        {
            Libraries.Root = libs;
            Navigate("shell:Libraries");
            Active.Go(VirtualFolders.ResolveShell("shell:Libraries")!);
            await Until(() => ActivePane.PageItems.Count == 3);
            Check("(7) bibliothèques : vrais dossiers, fichier cassé ignoré", ActivePane.PageItems.Count == 3
                && Places.IsLibraries(Active.Location), ActivePane.PageItems.Count + "");
            await At(libs);
            Open(Active.Items.First(i => i.Name == "Seul.library-ms"));
            Check("(7) bibliothèque d'un seul dossier : ouvre ce dossier", await Until(() => Active.Location == alpha), Active.Location);
            await At(libs);
            Open(Active.Items.First(i => i.Name == "Projets.library-ms"));
            Check("(7) bibliothèque de plusieurs dossiers : ouvre la page", await Until(() => Places.IsLibraries(Active.Location)),
                Active.Location);
        }
        finally { Libraries.Root = kept; }

        // ---- accessibilité ----
        foreach (var place in new[] { root, Places.Home, ThisPc.Path })
        {
            Active.Go(place);
            await WaitLoaded();
            await Task.Delay(200);
            UpdateLayout();
            var mute = Tree<Button>(this).Where(b => b.IsVisible && AutomationProperties.GetName(b).Length == 0 && b.Content is not string
                && !Tree<TextBlock>(b).Any(t => t.Text.Length > 1 || (t.Text.Length == 1 && t.Text[0] < '\uE000'))).ToList();
            Check("(8) chaque bouton a un nom : " + Places.Label(place).Replace(root, "dossier"), mute.Count == 0,
                string.Join(" ; ", mute.Select(b => $"{b.ToolTip}|{b.Content.GetType().Name}|{(VisualTreeHelperParent(b))}")));
            var blind = Tree<Button>(this).Where(b => b.IsVisible && b.Focusable && b.IsTabStop && b.FocusVisualStyle == null).ToList();
            Check("(8) focus visible sur chaque bouton : " + Places.Label(place).Replace(root, "dossier"), blind.Count == 0,
                string.Join(" ; ", blind.Select(b => $"{AutomationProperties.GetName(b)}|{b.ToolTip}|{b.Content}")));
        }
    }

    static string VisualTreeHelperParent(DependencyObject d) => System.Windows.Media.VisualTreeHelper.GetParent(d)?.GetType().Name ?? "";
}
#endif
