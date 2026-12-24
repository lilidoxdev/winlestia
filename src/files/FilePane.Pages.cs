// Pages d'un volet : Accueil (épinglés, fréquents, récents) et Réseau (ordinateurs, partages). Même grille de cartes que Ce PC.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

internal sealed partial class FilePane
{
    const int RecentShown = 20;
    ScrollViewer? page;
    StackPanel? pageBody;
    CancellationTokenSource? pageLoad;
    readonly List<WrapPanel> pageGrids = new();
    // Ce que la page montre (banc) : chemin de chaque carte ou ligne, dans l'ordre.
    internal readonly List<string> PageItems = new();

    FrameworkElement PlacePage(string path)
    {
        if (page == null)
        {
            pageBody = new StackPanel { Margin = new Thickness(Metrics.WindowPad + 4, Metrics.WindowPad + 4, 4, Metrics.WindowPad) };
            page = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = pageBody,
                Background = Brushes.Transparent,
                Focusable = false
            };
            page.SizeChanged += (_, _) => pageGrids.ForEach(g => Fit(page, g));
            WirePageMenu(page);
        }
        FillPage(path);
        return page;
    }

    void WirePageMenu(ScrollViewer view) => view.MouseRightButtonUp += (_, e) => { shell.ShowPageMenu(); e.Handled = true; };

    // Une seule lecture à la fois ; quitter la page l'annule.
    internal void StopPage()
    {
        pageLoad?.Cancel();
        pageLoad = null;
    }

    internal async void FillPage(string path)
    {
        StopPage();
        var mine = pageLoad = new CancellationTokenSource();
        try
        {
            pageBody!.Children.Clear();
            pageGrids.Clear();
            PageItems.Clear();
            page!.ScrollToTop();
            if (Places.IsHome(path))
                await FillHome(mine.Token);
            else if (Places.IsLibraries(path))
                await FillLibraries(mine.Token);
            else
                await FillNetwork(path, mine.Token);
            if (!mine.IsCancellationRequested && !shell.IsGone)
                UpdateStatus();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    async Task FillHome(CancellationToken cancel)
    {
        var folders = HomeItems.FoldersAsync(cancel);
        var recent = HomeItems.RecentAsync(RecentShown, cancel);
        var known = await folders;
        if (cancel.IsCancellationRequested || shell.IsGone)
            return;
        static string Key(string p) => p.TrimEnd('\\');
        var pinned = QuickAccess.Entries.Select(q => new HomeFolder(q.Path, string.IsNullOrEmpty(q.Label) ? shell.PlaceName(q.Path)
            : q.Label, true))
            .Concat(known.Where(f => f.Pinned)).DistinctBy(f => Key(f.Path), StringComparer.OrdinalIgnoreCase).ToList();
        var seen = pinned.Select(f => Key(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        FolderSection(Words.Of("Pinned", "Épinglés", "Anclados", "Закреплённые"), pinned);
        FolderSection(Words.Of("Frequent folders", "Dossiers fréquents", "Carpetas frecuentes", "Частые папки"),
            known.Where(f => !f.Pinned && !seen.Contains(Key(f.Path))).ToList());
        var files = await recent;
        if (cancel.IsCancellationRequested || shell.IsGone)
            return;
        Section(Words.Of("Recent files", "Fichiers récents", "Archivos recientes", "Недавние файлы"));
        if (files.Count == 0)
            pageBody!.Children.Add(Hint(Words.Of("Files you open will appear here.", "Les fichiers que vous ouvrez apparaîtront ici.",
                "Los archivos que abra aparecerán aquí.", "Здесь появятся открытые вами файлы.")));
        foreach (var file in files)
            pageBody!.Children.Add(RecentRow(file));
        pageBody!.Children.Add(PageLink(Places.LibrariesLabel, () => shell.Navigate(Places.Libraries)));
    }

    // Une section par bibliothèque, une carte par dossier réuni : on ouvre le vrai dossier, jamais une copie ni une vue fusionnée.
    async Task FillLibraries(CancellationToken cancel)
    {
        var found = await Task.Run(Libraries.Read, cancel);
        if (cancel.IsCancellationRequested || shell.IsGone)
            return;
        foreach (var library in found)
            FolderSection(library.Name, library.Folders.Select(f => new HomeFolder(f, shell.PlaceName(f), false)).ToList());
        if (found.Count == 0)
            pageBody!.Children.Add(
                Hint(Words.Of("No library on this account.", "Aucune bibliothèque sur ce compte.", "No hay bibliotecas en esta cuenta.",
                "В этой учётной записи нет библиотек.")));
    }

    Button PageLink(string text, Action action)
    {
        var b = UI.Flat(UI.Text(text, M3.FontSmall, UI.White), Metrics.CommandHeight, new CornerRadius(Metrics.CommandHeight / 2),
            UI.T(M3Role.OnSurface, 10));
        b.HorizontalAlignment = HorizontalAlignment.Left;
        b.Padding = new Thickness(M3.Sp4, 0, M3.Sp4, 0);
        b.Margin = new Thickness(0, M3.Pad4, 0, 0);
        b.SetResourceReference(FocusVisualStyleProperty, "FocusRing");
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => action();
        return b;
    }

    void FolderSection(string title, IReadOnlyList<HomeFolder> folders)
    {
        if (folders.Count == 0)
            return;
        Section(title);
        var grid = CardGrid();
        foreach (var f in folders)
            grid.Children.Add(Card(f.Path, f.Name, System.IO.Path.GetDirectoryName(f.Path.TrimEnd('\\')) ?? f.Path, "\ue2c7", "\ue8b7"));
        Fit(page, grid);
    }

    async Task FillNetwork(string path, CancellationToken cancel)
    {
        bool server = Places.IsServer(path);
        Section(server ? Words.Of("Shared folders", "Dossiers partagés", "Carpetas compartidas", "Общие папки")
            : Words.Of("Computers", "Ordinateurs", "Equipos", "Компьютеры"));
        var wait = Hint(Words.Of("Searching the network…", "Recherche sur le réseau…", "Buscando en la red…", "Поиск в сети…"));
        pageBody!.Children.Add(wait);
        var found = await (server ? NetworkPlaces.SharesAsync(path, cancel) : NetworkPlaces.ServersAsync(cancel));
        if (cancel.IsCancellationRequested || shell.IsGone)
            return;
        pageBody.Children.Remove(wait);
        if (found.Items.Count > 0)
        {
            var grid = CardGrid();
            foreach (var place in found.Items)
                grid.Children.Add(Card(place.Path, place.Name, place.Comment, server ? "\ue2c7" : "\ue30a", server ? "\ue8b7" : "\ue7f4"));
            Fit(page, grid);
        }
        if (found.Error is { Length: > 0 } error)
            pageBody.Children.Add(Hint(error));
        else if (found.Items.Count == 0)
            pageBody.Children.Add(Hint(server ? Words.Of("This computer shares no folder.", "Cet ordinateur ne partage aucun dossier.",
                    "Este equipo no comparte ninguna carpeta.", "На этом компьютере нет общих папок.")
                : Words.Of("No computer found. You can type an address such as \\\\COMPUTER in the address bar.",
                    "Aucun ordinateur trouvé. Vous pouvez saisir une adresse comme \\\\ORDINATEUR dans la barre d'adresse.",
                    "No se encontró ningún equipo. Puede escribir una dirección como \\\\EQUIPO en la barra de direcciones.",
                    "Компьютеры не найдены. Можно ввести адрес вида \\\\КОМПЬЮТЕР в адресной строке.")));
        if (!server)
        {
            pageBody.Children.Add(PageLink(MainWindow.ConnectText, shell.ConnectDrive));
        }
    }

    void Section(string title)
    {
        var text = UI.Text(title, M3.FontSmall, UI.Label, true);
        text.Margin = new Thickness(0, pageBody!.Children.Count == 0 ? 0 : M3.Sp5, 0, M3.Pad4);
        AutomationProperties.SetHeadingLevel(text, AutomationHeadingLevel.Level2);
        pageBody.Children.Add(text);
    }

    static TextBlock Hint(string text)
    {
        var hint = UI.Text(text, M3.FontSmall, UI.Label);
        hint.TextWrapping = TextWrapping.Wrap;
        return hint;
    }

    WrapPanel CardGrid()
    {
        var grid = new WrapPanel();
        pageGrids.Add(grid);
        pageBody!.Children.Add(grid);
        return grid;
    }

    PageButton Card(string path, string name, string sub, string material, string fluent)
    {
        PageItems.Add(path);
        var icon = UI.Symbol(material, fluent, 24);
        icon.Margin = new Thickness(0, 0, M3.Pad4, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Foreground = UI.Accent;
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Trimmed(name, UI.White));
        if (sub.Length > 0)
        {
            var second = Trimmed(sub, UI.Label);
            second.FontSize = 12;
            second.Margin = new Thickness(0, 2, 0, 0);
            texts.Children.Add(second);
        }
        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(texts);
        var card = new PageButton(row, name, path)
        {
            MinHeight = 64,
            Padding = new Thickness(16, M3.Pad3, 16, M3.Pad3),
            Margin = new Thickness(0, 0, Metrics.CardGap, Metrics.CardGap)
        };
        card.Open += tab => { if (tab) shell.OpenInNewTab(path); else Current.Go(path); };
        card.Menu += () => shell.ShowPlaceMenu(path, false);
        return card;
    }

    PageButton RecentRow(RecentFile file)
    {
        PageItems.Add(file.Path);
        var item = new FileItem(file.Name, file.Path, false, 0, file.UsedUtc.ToLocalTime(), "");
        var icon = UI.Symbol("\ue873", "\ue8a5", 20);
        icon.Foreground = UI.Label;
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid();
        foreach (var width in new[] { new GridLength(32), new GridLength(3, GridUnitType.Star), new GridLength(3, GridUnitType.Star),
            GridLength.Auto })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        void Put(UIElement e, int column)
        {
            Grid.SetColumn(e, column);
            grid.Children.Add(e);
        }
        Put(icon, 0);
        Put(Trimmed(item.DisplayName, UI.White), 1);
        var folder = Trimmed(System.IO.Path.GetDirectoryName(file.Path) ?? "", UI.Label);
        folder.Margin = new Thickness(M3.Sp4, 0, M3.Sp4, 0);
        Put(folder, 2);
        Put(Trimmed(L.DateTime(item.Modified), UI.Label), 3);
        var row = new PageButton(grid, file.Name, file.Path, false)
        {
            Height = 40,
            Padding = new Thickness(M3.Pad4, 0, M3.Pad4, 0),
            Margin = new Thickness(-M3.Pad4, 0, Metrics.CardGap - M3.Pad4, 0)
        };
        row.Open += _ => shell.Open(item);
        row.Menu += () => shell.ShowPlaceMenu(file.Path, true);
        return row;
    }

    static TextBlock Trimmed(string text, Brush brush)
    {
        var block = UI.Text(text, M3.FontSmall, brush);
        block.TextTrimming = TextTrimming.CharacterEllipsis;
        block.VerticalAlignment = VerticalAlignment.Center;
        return block;
    }

    internal bool PageShown => page != null && ReferenceEquals(Host.Child, page);
}

// Carte ou ligne d'une page : un vrai bouton (Tab, flèches, Entrée, Espace, touche Menu), Ctrl+clic ou clic du milieu = nouvel onglet.
internal sealed class PageButton : Button
{
    internal event Action<bool>? Open;
    internal event Action? Menu;

    internal PageButton(UIElement content, string name, string tip, bool filled = true)
    {
        var rest = filled ? UI.T(M3Role.OnSurface, 10) : Brushes.Transparent;
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(filled ? M3.Normal : M3.Small));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        Template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        Content = content;
        Background = rest;
        Cursor = Cursors.Hand;
        ToolTip = tip;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        SetResourceReference(FocusVisualStyleProperty, "FocusRing");
        AutomationProperties.SetName(this, name);
        MouseEnter += (_, _) => Background = UI.Tint;
        MouseLeave += (_, _) => Background = rest;
        Click += (_, _) => Open?.Invoke(Keyboard.Modifiers == ModifierKeys.Control);
        MouseUp += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
                Open?.Invoke(true);
            else if (e.ChangedButton == MouseButton.Right)
                Menu?.Invoke();
            else
                return;
            e.Handled = true;
        };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Apps && !(e.SystemKey == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
                return;
            Menu?.Invoke();
            e.Handled = true;
        };
    }
}
