// Volet d'aperçu / détails, à placer à droite du contenu. L'hôte appelle Show à chaque changement de sélection et Clear à la
// fermeture. Le chargement part après un court délai, hors du thread d'interface, et s'annule à la sélection suivante. Au repos :
// aucun minuteur, aucun thread, aucune animation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

public enum PreviewMode
{
    Preview, Details
}

public sealed class PreviewPane : UserControl
{
    public const double PreferredWidth = 320, MinimumWidth = 260;
    const int DelayMs = 140, MaxPx = 1024;

    readonly ContentControl body = new() { Focusable = false, IsTabStop = false };
    readonly Border modes;
    readonly DispatcherTimer delay;
    CancellationTokenSource? loading, measuring;
    IReadOnlyList<string> selection = Array.Empty<string>();
    PreviewData? data;                                       // élément unique chargé
    List<PreviewData>? many;                                 // sélection multiple : métadonnées seules
    MediaElement? player;
    PreviewMode mode;
    string? measured;

    public event EventHandler? ModeChanged;
    /// <summary>Vrai tant qu'un chargement est attendu ou en cours.</summary>
    public bool IsLoading
    {
        get; private set;
    }

    public PreviewMode Mode
    {
        get => mode;
        set
        {
            if (mode == value)
                return;
            mode = value;
            foreach (var radio in ((System.Windows.Controls.Panel)modes.Child).Children.OfType<RadioButton>())
                radio.IsChecked = Equals(radio.Tag, value);
            Render();
            ModeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public PreviewPane()
    {
        Focusable = false;
        IsTabStop = false;
        MinWidth = MinimumWidth;
        FontFamily = M3.Body;
        Foreground = UI.White;
        AutomationProperties.SetName(this, PreviewText.T("pane"));
        delay = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(DelayMs) };
        delay.Tick += (_, _) => { delay.Stop(); _ = Load(); };

        modes = PreviewKit.Segments(PreviewText.T("mode"), PreviewMode.Preview, v => Mode = v,
            (PreviewMode.Preview, PreviewText.T("preview"), PreviewText.T("preview")),
            (PreviewMode.Details, PreviewText.T("details"), PreviewText.T("details")));
        modes.Margin = new Thickness(M3.Sp3, M3.Sp2, M3.Sp3, M3.Sp2);
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.Children.Add(modes);
        body.Margin = new Thickness(M3.Sp3, 0, M3.Sp3, M3.Sp3);
        Grid.SetRow(body, 1);
        grid.Children.Add(body);
        Content = new Border
        {
            Background = UI.Panel,
            CornerRadius = new CornerRadius(Metrics.PanelRadius),
            Child = grid,
            BorderBrush = UI.T(M3Role.OutlineVariant, 120),
            BorderThickness = new Thickness(1)
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) StopPlayback(); };
        Unloaded += (_, _) => StopPlayback();
        Render();
    }

    public void Show(IReadOnlyList<string> paths)
    {
        if (paths.SequenceEqual(selection, StringComparer.OrdinalIgnoreCase) && (data != null || many != null || IsLoading))
            return;
        Reset();
        selection = paths.ToArray();
        IsLoading = selection.Count > 0;
        Render();
        if (IsLoading)
            delay.Start();
    }

    /// <summary>Relit la sélection courante (fichier modifié sur le disque).</summary>
    public void Refresh()
    {
        var current = selection;
        Clear();
        Show(current);
    }

    public void Clear()
    {
        Reset();
        selection = Array.Empty<string>();
        Render();
    }

    void Reset()
    {
        delay.Stop();
        loading?.Cancel();
        loading = null;
        measuring?.Cancel();
        measuring = null;
        measured = null;
        data = null;
        many = null;
        IsLoading = false;
        StopPlayback();
    }

    async Task Load()
    {
        var cts = loading = new CancellationTokenSource();
        var paths = selection;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int px = (int)Math.Min(MaxPx, Math.Max(256, (ActualWidth > 0 ? ActualWidth : PreferredWidth) * scale * 1.25));
        try
        {
            if (paths.Count == 1)
            {
                var result = await Task.Run(() => PreviewContent.LoadAsync(paths[0], px, cts.Token), cts.Token);
                if (cts != loading)
                    return;
                data = result;
            }
            else
            {
                var result = await Task.Run(() => Metadata(paths, cts.Token), cts.Token);
                if (cts != loading)
                    return;
                many = result;
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            App.CrashLog(ex);
            if (cts != loading)
                return;
            data = new PreviewData { Name = Path.GetFileName(paths[0]), Note = PreviewText.T("unreadable"), Kind = PreviewKind.Missing };
        }
        IsLoading = false;
        Render();
    }

    // Sélection multiple : attributs et tailles seulement, aucune lecture de contenu.
    static List<PreviewData> Metadata(IReadOnlyList<string> paths, CancellationToken ct)
    {
        var list = new List<PreviewData>(paths.Count);
        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            var item = new PreviewData { Path = path, Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) };
            try
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.Directory) != 0)
                    item.Kind = PreviewKind.Folder;
                else
                    item.Summary = new FileInfo(path).Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                item.Kind = PreviewKind.Missing;
            }
            list.Add(item);
        }
        return list;
    }

    // ---- rendu -----------------------------------------------------------------------------------------------

    void Render()
    {
        StopPlayback();
        if (selection.Count == 0)
            body.Content = Message("\uE7B3", PreviewText.T("none"));
        else if (many != null)
            body.Content = Multiple(many);
        else if (data == null)
            body.Content = Message("\uE712", PreviewText.T("loading"));
        else
            body.Content = mode == PreviewMode.Preview ? Single(data) : DetailsView(data);
    }

    static FrameworkElement Message(string glyph, string text)
    {
        var icon = UI.Glyph(glyph, 28);
        icon.Foreground = UI.Label;
        var label = PreviewKit.Line(text, 0, UI.Label, wrap: true);
        label.TextAlignment = TextAlignment.Center;
        label.Margin = new Thickness(M3.Sp4, M3.Sp3, M3.Sp4, 0);
        AutomationProperties.SetLiveSetting(label, AutomationLiveSetting.Polite);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(icon);
        stack.Children.Add(label);
        return stack;
    }

    static Grid Rows(params (UIElement Child, GridLength Height)[] rows)
    {
        var grid = new Grid();
        for (int i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = rows[i].Height });
            Grid.SetRow(rows[i].Child, i);
            grid.Children.Add(rows[i].Child);
        }
        return grid;
    }

    static readonly GridLength Star = new(1, GridUnitType.Star);

    FrameworkElement Single(PreviewData item)
    {
        var surface = new Border { CornerRadius = new CornerRadius(14), Background = UI.Card, ClipToBounds = true };
        if (item.Text != null && item.Text.Length > 0)
        {
            bool code = item.Kind == PreviewKind.Text;
            var box = PreviewKit.Plain(new TextBox
            {
                Text = item.Text,
                IsReadOnly = true,
                IsReadOnlyCaretVisible = true,
                Background = Brushes.Transparent,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(M3.Pad3)
            }, item.Name);
            if (code)
            {
                box.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                box.FontSize = 12;
            }
            surface.Child = box;
        }
        else if (item.Image != null)
        {
            var image = new Image
            {
                Source = item.Image,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                Margin = new Thickness(M3.Pad3)
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(image, item.Name);
            surface.Child = image;
        }
        else
            surface.Child = Message("\uE7BA", item.Note ?? PreviewText.T("unreadable"));

        var info = new StackPanel { Margin = new Thickness(M3.Pad1, M3.Sp3, M3.Pad1, 0) };
        var title = PreviewKit.Line(item.Name, M3.FontBody, UI.White, true, true);
        title.MaxHeight = 44;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.ToolTip = item.Name;
        info.Children.Add(title);
        if (item.Summary.Length > 0)
        {
            var summary = PreviewKit.Line(item.Summary, 0, UI.Label, wrap: true);
            summary.Margin = new Thickness(0, 2, 0, 0);
            info.Children.Add(summary);
        }
        if (item.Note != null && (item.Image != null || item.Text is { Length: > 0 }))
        {
            var note = PreviewKit.Line(item.Note, 0, UI.T(M3Role.Primary), wrap: true);
            note.Margin = new Thickness(0, M3.Pad1, 0, 0);
            AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
            info.Children.Add(note);
        }
        if (item.Kind is PreviewKind.Audio or PreviewKind.Video && item.Availability == PreviewAvailability.Local)
        {
            var play = PreviewKit.Button(PreviewText.T("play"), () => { });
            play.Click += (_, _) => TogglePlayback(item, surface, play);
            play.Margin = new Thickness(0, M3.Sp3, 0, 0);
            info.Children.Add(play);
        }
        if (item.CanMeasure)
            info.Children.Add(Measurer(new[] { item.Path }));
        return Rows((surface, Star), (info, GridLength.Auto));
    }

    FrameworkElement DetailsView(PreviewData item)
    {
        var stack = new StackPanel();
        if (item.Image != null)
        {
            var image = new Image
            {
                Source = item.Image,
                Height = 96,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, M3.Pad1, 0, M3.Sp3)
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            stack.Children.Add(image);
        }
        foreach (var (label, value) in item.Details.OrderBy(d => d.Label == PreviewText.T("d.location")))   // emplacement en dernier
            stack.Children.Add(Row(label, value));
        if (item.Note != null)
        {
            var note = PreviewKit.Line(item.Note, 0, UI.T(M3Role.Primary), wrap: true);
            note.Margin = new Thickness(M3.Pad1, M3.Sp2, M3.Pad1, 0);
            stack.Children.Add(note);
        }
        if (item.CanMeasure)
            stack.Children.Add(Measurer(new[] { item.Path }));
        return Scroller(stack);
    }

    FrameworkElement Multiple(List<PreviewData> items)
    {
        long bytes = 0;
        int files = 0, folders = 0;
        foreach (var item in items)
        {
            if (item.Kind == PreviewKind.Folder)
                folders++;
            else if (item.Kind != PreviewKind.Missing)
            {
                files++;
                if (long.TryParse(item.Summary, out var size))
                    bytes += size;
            }
        }
        var stack = new StackPanel();
        var icon = UI.Glyph("\uE8B3", 48);
        icon.Foreground = UI.T(M3Role.Primary);
        icon.Margin = new Thickness(0, M3.Sp5, 0, M3.Sp4);
        stack.Children.Add(icon);
        var title = PreviewKit.Line(PreviewText.T("selected", items.Count), M3.FontTitle, UI.White, true, true);
        title.TextAlignment = TextAlignment.Center;
        title.Margin = new Thickness(0, 0, 0, M3.Sp4);
        stack.Children.Add(title);
        stack.Children.Add(Row(PreviewText.T("d.files"), files.ToString(L.Culture)));
        stack.Children.Add(Row(PreviewText.T("d.folders"), folders.ToString(L.Culture)));
        stack.Children.Add(Row(PreviewText.T("d.total"), L.Bytes(bytes)));
        if (folders > 0)
            stack.Children.Add(Measurer(items.Select(i => i.Path).ToArray()));
        if (mode == PreviewMode.Details)
        {
            var names = PreviewKit.Line(string.Join("\n", items.Take(PreviewContent.ListMax).Select(i => i.Name))
                + (items.Count > PreviewContent.ListMax ? "\n" + PreviewText.T("more", items.Count - PreviewContent.ListMax) : ""),
                0, UI.Label);
            names.Margin = new Thickness(M3.Pad1, M3.Sp4, M3.Pad1, 0);
            names.LineHeight = 22;
            stack.Children.Add(names);
        }
        return Scroller(stack);
    }

    static ScrollViewer Scroller(UIElement content) => new()
    {
        Content = content,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Focusable = true
    };

    static FrameworkElement Row(string label, string value)
    {
        var grid = new Grid { MinHeight = 34, Margin = new Thickness(M3.Pad1, 0, M3.Pad1, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var name = PreviewKit.Line(label, 0, UI.Label, wrap: true);
        name.Margin = new Thickness(0, 7, M3.Pad2, 7);
        // Valeur sélectionnable et copiable.
        var text = PreviewKit.Plain(new TextBox
        {
            Text = value,
            IsReadOnly = true,
            IsTabStop = true,
            TextWrapping = TextWrapping.Wrap,
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            Margin = new Thickness(-2, 6, 0, 6),
            VerticalAlignment = VerticalAlignment.Top
        }, label);
        Grid.SetColumn(text, 1);
        grid.Children.Add(name);
        grid.Children.Add(text);
        return grid;
    }

    // Taille d'un dossier : à la demande, annulable ; le résultat survit au passage Aperçu / Détails.
    FrameworkElement Measurer(IReadOnlyList<string> paths)
    {
        var result = PreviewKit.Line(measured ?? "", 0, UI.White, wrap: true);
        result.Margin = new Thickness(M3.Pad1, M3.Sp2, M3.Pad1, 0);
        result.Visibility = measured == null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetLiveSetting(result, AutomationLiveSetting.Polite);
        var button = PreviewKit.Button(PreviewText.T("measure"), () => { });
        button.Click += async (_, _) =>
        {
            if (measuring != null)
            {
                measuring.Cancel();
                return;
            }
            var cts = measuring = new CancellationTokenSource();
            Label(button, "cancel");
            result.Visibility = Visibility.Visible;
            result.Text = PreviewText.T("loading");
            var progress = new Progress<FolderTotals>(t =>
            {
                if (cts == measuring && !cts.IsCancellationRequested)
                    result.Text = PreviewText.T("measuring", t.Files, L.Bytes(t.Bytes));
            });
            try
            {
                var totals = await Task.Run(() => PreviewContent.Measure(paths, progress, cts.Token), cts.Token);
                if (cts != measuring)
                    return;
                measured = PreviewText.T("measured", totals.Files, totals.Folders, L.Bytes(totals.Bytes))
                    + (totals.Denied > 0 ? " · " + PreviewText.T("denied", totals.Denied) : "");
                result.Text = measured;
            }
            catch (OperationCanceledException) { result.Visibility = Visibility.Collapsed; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { result.Text = PreviewText.T("unreadable"); }
            if (cts == measuring)
                measuring = null;
            Label(button, "measure");
        };
        button.Margin = new Thickness(0, M3.Sp3, 0, 0);
        var stack = new StackPanel();
        stack.Children.Add(button);
        stack.Children.Add(result);
        return stack;
    }

    static void Label(Button button, string id)
    {
        button.Content = PreviewText.T(id);
        AutomationProperties.SetName(button, PreviewText.T(id));
    }

    // ---- lecture audio / vidéo : uniquement sur clic ----------------------------------------------------------

    UIElement? still;
    Border? stage;
    Button? playButton;

    void TogglePlayback(PreviewData item, Border surface, Button button)
    {
        if (player != null)
        {
            StopPlayback();
            return;
        }
        stage = surface;
        playButton = button;
        still = surface.Child;
        player = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Close,
            Stretch = Stretch.Uniform,
            Source = new Uri(Path.GetFullPath(item.Path))
        };
        player.MediaEnded += (_, _) => StopPlayback();
        player.MediaFailed += (_, _) =>
        {
            StopPlayback();
            surface.Child = Message("\uE7BA", PreviewText.T("badmedia"));
        };
        var host = new Grid();
        surface.Child = host;
        if (item.Kind == PreviewKind.Audio && still != null)
            host.Children.Add(still);                        // la pochette reste affichée pendant la lecture
        host.Children.Add(player);
        player.Play();
        Label(button, "stop");
    }

    /// <summary>Arrête la lecture et libère le fichier (à appeler avant de le déplacer ou de le supprimer).</summary>
    public void StopPlayback()
    {
        if (player == null)
            return;
        var old = player;
        player = null;
        old.Stop();
        old.Close();
        old.Source = null;
        if (stage != null && still != null)
        {
            (stage.Child as Grid)?.Children.Clear();
            stage.Child = still;
        }
        if (playButton != null)
            Label(playButton, "play");
        stage = null;
        still = null;
        playButton = null;
    }
}
