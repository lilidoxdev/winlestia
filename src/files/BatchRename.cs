// Fenêtre de renommage groupé. Elle ne renomme rien elle-même : elle remet la liste ordonnée des paires (ancien, nouveau) au
// rappel, pour que l'application passe par son IFileOperation et son annulation. L'aperçu est calculé hors du thread d'interface.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed class BatchRenameRow
{
    public string Old { get; init; } = "";
    public string New { get; init; } = "";
    public string Note { get; init; } = "";
    public Brush Color { get; init; } = Brushes.Transparent;
    public override string ToString() => Old + " → " + New + (Note.Length > 0 ? " (" + Note + ")" : "");
}

public sealed class BatchRenameWindow : Window
{
    const int DebounceMs = 150;

    readonly IReadOnlyList<string> paths;
    readonly Action<IReadOnlyList<RenamePair>> apply;
    readonly DispatcherTimer debounce;
    readonly ListBox list = new();
    readonly TextBlock summary;
    readonly Button confirm;
    List<RenameSource>? sources;
    IReadOnlyList<RenameItem> items = Array.Empty<RenameItem>();
    RenameOptions options = new();
    CancellationTokenSource? computing;

    /// <summary>Vrai tant que l'aperçu n'est pas à jour.</summary>
    public bool IsBusy { get; private set; } = true;
    public IReadOnlyList<RenameItem> Items => items;
    public RenameOptions Options
    {
        get => options;
        private set
        {
            options = value;
            Queue();
        }
    }

    public static void Show(Window owner, IReadOnlyList<string> paths, Action<IReadOnlyList<RenamePair>> apply)
    {
        var window = new BatchRenameWindow(paths, apply) { Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window.ShowDialog();
    }

    public BatchRenameWindow(IReadOnlyList<string> paths, Action<IReadOnlyList<RenamePair>> apply)
    {
        this.paths = paths.ToArray();
        this.apply = apply;
        Title = PreviewText.T("r.title", paths.Count);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        FontFamily = M3.Body;
        Foreground = UI.White;
        Width = Math.Min(980, SystemParameters.WorkArea.Width);
        Height = Math.Min(724, SystemParameters.WorkArea.Height);
        Resources.MergedDictionaries.Add(Styles.Load());
        debounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(DebounceMs) };
        debounce.Tick += (_, _) => { debounce.Stop(); _ = Compute(); };

        var grid = new Grid { Margin = new Thickness(Metrics.WindowPad) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Metrics.Gap) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Metrics.TabRowHeight) });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Metrics.NavRowHeight) });

        var title = PreviewKit.Line(Title, M3.FontTitle, UI.White, true);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(M3.Pad2, 0, 0, 0);
        var header = new Grid { Background = Brushes.Transparent };
        header.Children.Add(title);
        var glyph = UI.Glyph("\uE8BB", 11);
        var close = PreviewKit.Dress(new Button { IsCancel = true }, glyph, L.T("cancel"));
        close.Width = 40;
        close.Padding = new Thickness(0);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Click += (_, _) => Close();
        header.Children.Add(close);
        header.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Grid.SetColumnSpan(header, 3);
        grid.Children.Add(header);

        var form = new ScrollViewer
        {
            Content = Form(),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
            Margin = new Thickness(0, M3.Pad1, 0, 0)
        };
        Grid.SetRow(form, 1);
        grid.Children.Add(form);

        var panel = Preview();
        Grid.SetRow(panel, 1);
        Grid.SetColumn(panel, 2);
        panel.Margin = new Thickness(0, M3.Pad1, 0, 0);
        grid.Children.Add(panel);

        summary = PreviewKit.Line("", 0, UI.Label);
        summary.VerticalAlignment = VerticalAlignment.Center;
        summary.Margin = new Thickness(M3.Pad2, 0, 0, 0);
        AutomationProperties.SetLiveSetting(summary, AutomationLiveSetting.Polite);
        confirm = PreviewKit.Button(PreviewText.T("r.apply"), Apply, UI.T(M3Role.PrimaryContainer));
        confirm.Foreground = UI.T(M3Role.OnPrimaryContainer);
        confirm.IsDefault = true;
        confirm.IsEnabled = false;
        confirm.MinWidth = 130;
        var cancel = PreviewKit.Button(L.T("cancel"), Close, Brushes.Transparent);
        cancel.Margin = new Thickness(0, 0, M3.Sp2, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        var footer = new DockPanel { Margin = new Thickness(0, M3.Sp3, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(summary);
        Grid.SetRow(footer, 2);
        Grid.SetColumnSpan(footer, 3);
        grid.Children.Add(footer);

        Content = new Border
        {
            Background = UI.T(M3Role.Surface),
            CornerRadius = new CornerRadius(Metrics.PanelRadius),
            Child = grid,
            BorderBrush = UI.Hairline,
            BorderThickness = new Thickness(1)
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) => { debounce.Stop(); computing?.Cancel(); };
        Loaded += (_, _) => { Keyboard.Focus(first); _ = Read(); };
    }

    TextBox first = null!;

    FrameworkElement Form()
    {
        var form = new StackPanel { Margin = new Thickness(0, 0, M3.Pad1, 0) };
        TextBlock Caption(string id)
        {
            var label = PreviewKit.Line(PreviewText.T(id), 0, UI.Label);
            label.Margin = new Thickness(M3.Pad1, M3.Pad2 + 5, 0, 5);
            return label;
        }
        TextBox Field(StackPanel into, string id, string value, Func<RenameOptions, string, RenameOptions> set)
        {
            var box = PreviewKit.Field(PreviewText.T(id), value);
            box.MaxLength = 260;
            box.TextChanged += (_, _) => Options = set(options, box.Text);
            into.Children.Add(Caption(id));
            into.Children.Add(box);
            return box;
        }
        Grid Columns(params UIElement[] children)
        {
            var row = new Grid();
            for (int i = 0; i < children.Length; i++)
            {
                if (i > 0)
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(M3.Sp2) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(children[i], 2 * i);
                row.Children.Add(children[i]);
            }
            return row;
        }
        StackPanel Cell(string id, string value, Func<RenameOptions, string, RenameOptions> set)
        {
            var cell = new StackPanel();
            Field(cell, id, value, set);
            return cell;
        }

        first = Field(form, "r.find", "", (o, v) => o with { Find = v });
        Field(form, "r.replace", "", (o, v) => o with { Replace = v });
        var regex = PreviewKit.Check(PreviewText.T("r.regex"), v => Options = options with { UseRegex = v });
        regex.Margin = new Thickness(0, M3.Pad1, 0, 0);
        form.Children.Add(regex);
        form.Children.Add(PreviewKit.Check(PreviewText.T("r.matchcase"), v => Options = options with { MatchCase = v }));
        form.Children.Add(Columns(Cell("r.prefix", "", (o, v) => o with { Prefix = v }),
            Cell("r.suffix", "", (o, v) => o with { Suffix = v })));

        var numbers = Columns(Cell("r.start", "1", (o, v) => o with { Start = Int(v, 1) }),
            Cell("r.step", "1", (o, v) => o with { Step = Int(v, 1) }),
            Cell("r.digits", "1", (o, v) => o with { Digits = Int(v, 1) }));
        numbers.Visibility = Visibility.Collapsed;

        void Choice<T>(string id, T initial, Action<T> set, params (T, string)[] values) where T : struct, Enum
        {
            form.Children.Add(Caption(id));
            form.Children.Add(PreviewKit.Segments(PreviewText.T(id), initial, set, values.Select(v => (v.Item1,
                PreviewText.T(v.Item2), PreviewText.T(v.Item2.EndsWith("case") || v.Item2 is "r.lower" or "r.upper" or "r.sentence"
                    ? v.Item2 + ".a" : v.Item2))).ToArray()));
        }
        Choice("r.number", RenamePlace.None, v =>
        {
            numbers.Visibility = v == RenamePlace.None ? Visibility.Collapsed : Visibility.Visible;
            Options = options with
            {
                Number = v
            };
        }, (RenamePlace.None, "r.none"), (RenamePlace.Before, "r.before"), (RenamePlace.After, "r.after"));
        form.Children.Add(numbers);
        Choice("r.date", RenamePlace.None, v => Options = options with { Date = v },
            (RenamePlace.None, "r.none"), (RenamePlace.Before, "r.before"), (RenamePlace.After, "r.after"));
        Choice("r.case", RenameCase.Keep, v => Options = options with { Case = v }, (RenameCase.Keep, "r.keep"),
            (RenameCase.Lower, "r.lower"), (RenameCase.Upper, "r.upper"), (RenameCase.Title, "r.titlecase"),
            (RenameCase.Sentence, "r.sentence"));
        var ext = PreviewKit.Check(PreviewText.T("r.ext"), v => Options = options with { IncludeExtension = v });
        ext.Margin = new Thickness(0, M3.Pad2, 0, 0);
        form.Children.Add(ext);
        return form;
    }

    static int Int(string text, int fallback) => int.TryParse(text.Trim(), out var v) ? Math.Clamp(v, -1_000_000_000, 1_000_000_000)
        : fallback;

    Border Preview()
    {
        list.ItemTemplate = (DataTemplate)XamlReader.Parse($$"""
<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
  <Grid Height="{{Metrics.RowComfortable}}">
    <Grid.ColumnDefinitions>
      <ColumnDefinition/><ColumnDefinition Width="28"/><ColumnDefinition/><ColumnDefinition Width="124"/>
    </Grid.ColumnDefinitions>
    <TextBlock Text="{Binding Old}" ToolTip="{Binding Old}" TextTrimming="CharacterEllipsis"
        VerticalAlignment="Center" Margin="12,0,0,0" Opacity="0.72"/>
    <TextBlock Grid.Column="1" Text="&#xE72A;" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="11" Opacity="0.5"
      HorizontalAlignment="Center" VerticalAlignment="Center"/>
    <TextBlock Grid.Column="2" Text="{Binding New}" ToolTip="{Binding New}" Foreground="{Binding Color}"
        TextTrimming="CharacterEllipsis" VerticalAlignment="Center"/>
    <TextBlock Grid.Column="3" Text="{Binding Note}" Foreground="{Binding Color}" TextTrimming="CharacterEllipsis" TextAlignment="Right"
      VerticalAlignment="Center" Margin="8,0,12,0"/>
  </Grid>
</DataTemplate>
""");
        list.Style = (Style)Resources["ListStyle"];
        // Modèle propre : les lignes de la liste principale portent des éléments (case de sélection, glisser) sans objet ici.
        list.ItemContainerStyle = (Style)XamlReader.Parse("""
<Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
  xmlns:local="clr-namespace:WinlestiaFiles;assembly=Winlestia.Files" TargetType="ListBoxItem">
  <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
  <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
  <Setter Property="Template">
    <Setter.Value>
      <ControlTemplate TargetType="ListBoxItem">
        <Grid Background="Transparent">
          <Border x:Name="Bd" CornerRadius="10" Margin="0,1"/>
          <Border x:Name="Fr" CornerRadius="10" Margin="0,1" BorderThickness="2" BorderBrush="Transparent"/>
          <ContentPresenter/>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Bd" Property="Background"
            Value="{Binding Hover, Source={x:Static local:LiveBrushes.Instance}}"/></Trigger>
          <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Fr" Property="BorderBrush"
            Value="{Binding Ring, Source={x:Static local:LiveBrushes.Instance}}"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>
""");
        list.Background = Brushes.Transparent;
        list.BorderThickness = new Thickness(0);
        list.Foreground = UI.White;
        list.FontSize = M3.FontSmall;
        list.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VirtualizingPanel.SetIsVirtualizing(list, true);
        ScrollViewer.SetCanContentScroll(list, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(list, PreviewText.T("preview"));
        list.Margin = new Thickness(M3.Pad2, 0, 2, M3.Pad2);

        var head = new Grid { Height = Metrics.HeaderHeight, Margin = new Thickness(M3.Pad2, 0, Metrics.ScrollWidth + 2, 0) };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(124) });
        void Head(string id, int column, double left)
        {
            var label = PreviewKit.Line(PreviewText.T(id), 0, UI.Label);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(left, 0, 0, 0);
            Grid.SetColumn(label, column);
            head.Children.Add(label);
        }
        Head("r.old", 0, 12);
        Head("r.new", 2, 0);
        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(list);
        return new Border
        {
            Background = UI.Panel,
            CornerRadius = new CornerRadius(Metrics.PanelRadius),
            Child = dock,
            BorderBrush = UI.T(M3Role.OutlineVariant, 120),
            BorderThickness = new Thickness(1)
        };
    }

    async Task Read()
    {
        sources = await Task.Run(() => paths.Select(p =>
        {
            try
            {
                bool dir = Directory.Exists(p);
                return new RenameSource(p, dir, dir ? Directory.GetLastWriteTime(p) : File.GetLastWriteTime(p));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new RenameSource(p, false, DateTime.Now);
            }
        }).ToList());
        await Compute();
    }

    void Queue()
    {
        IsBusy = true;
        computing?.Cancel();
        if (confirm != null)
            confirm.IsEnabled = false;                       // jamais d'application d'un aperçu périmé
        debounce?.Stop();
        debounce?.Start();
    }

    static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    async Task Compute()
    {
        if (sources == null)
            return;
        computing?.Cancel();
        var cts = computing = new CancellationTokenSource();
        var current = options;
        IReadOnlyList<RenameItem> result;
        try
        {
            result = await Task.Run(() => BatchRenameEngine.Preview(sources, current, Exists, cts.Token), cts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { App.CrashLog(ex); return; }
        if (cts != computing || current != options)
            return;
        items = result;
        Brush plain = UI.White, dim = UI.Label, changed = UI.T(M3Role.Primary), error = UI.T(M3Role.Error);
        list.ItemsSource = items.Select(i => new BatchRenameRow
        {
            Old = i.OldName,
            New = i.NewName,
            Note = i.IsError ? PreviewText.T("r." + i.Status) : "",
            Color = i.IsError ? error : i.Status == RenameStatus.Ok ? changed : dim
        }).ToArray();
        int errors = items.Count(i => i.IsError), ok = items.Count(i => i.Status == RenameStatus.Ok);
        summary.Text = errors > 0 ? PreviewText.T("r.problems", errors) : PreviewText.T("r.summary", ok, items.Count - ok);
        summary.Foreground = errors > 0 ? error : dim;
        confirm.IsEnabled = BatchRenameEngine.CanApply(items);
        IsBusy = false;
    }

    async void Apply()
    {
        if (IsBusy || !BatchRenameEngine.CanApply(items))
            return;
        confirm.IsEnabled = false;
        var snapshot = items;
        var steps = await Task.Run(() => BatchRenameEngine.Plan(snapshot, Exists));
        Close();
        apply(steps);
    }
}
