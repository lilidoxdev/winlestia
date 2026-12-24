// Arborescence de dossiers pour la colonne latérale : chargée à la demande hors du thread d'interface (un dossier lent ou
// inaccessible ne bloque rien ; un lien circulaire ne se déplie qu'un niveau à la fois), suivi du dossier courant, clavier complet.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed class FolderNode : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    readonly bool link;
    bool expanded, selected, drop;

    internal FolderNode(string path, string name, bool isLink = false, bool placeholder = false)
    {
        Path = path;
        Name = name;
        link = isLink;
        if (!placeholder)
            Children.Add(new FolderNode("", "…", placeholder: true));
    }
    public string Path
    {
        get;
    }
    public string Name
    {
        get;
    }
    public ObservableCollection<FolderNode> Children { get; } = new();
    internal bool Loaded;
    internal Task? Loading;

    public ImageSource? Icon => Path.Length == 0 || IsDrive ? null
        : FolderIcons.Get(32, FolderIcons.Known(Path) ?? PanneauxGlass.FolderKind.Normal, link);
    public bool IsDrive => Path.Length > 0 && System.IO.Path.GetPathRoot(Path) == Path;
    internal void Repaint() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));

    public bool IsExpanded
    {
        get => expanded;
        set
        {
            if (expanded == value)
                return;
            expanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }
    public bool IsSelected
    {
        get => selected;
        set
        {
            if (selected == value)
                return;
            selected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }
    // Dossier qui recevrait le dépôt en cours.
    public bool IsDrop
    {
        get => drop;
        set
        {
            if (drop == value)
                return;
            drop = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDrop)));
        }
    }
    public override string ToString() => Name;
}

internal sealed class FolderTreeView : Grid
{
    // Clic ou Entrée / Espace sur un dossier. Reveal ne le lève jamais.
    internal event Action<string>? FolderInvoked;
    // Clic droit, touche Menu ou Maj+F10 : toujours le dossier visé, jamais celui de la liste.
    internal event Action<string>? MenuRequested;
    internal string? Selected => (tree.SelectedItem as FolderNode)?.Path is { Length: > 0 } p ? p : null;
    internal bool ShowHidden;

    readonly ObservableCollection<FolderNode> roots = new();
    readonly TreeView tree;
    Task? rootsTask;
    int reveal;

    internal FolderTreeView()
    {
        var resources = (ResourceDictionary)XamlReader.Parse(Xaml);
        Resources.MergedDictionaries.Add(resources);
        tree = new TreeView { Style = (Style)resources["Tree"], ItemsSource = roots };
        AutomationProperties.SetName(tree, Words.Of("Folder tree", "Arborescence des dossiers", "Árbol de carpetas", "Дерево папок"));
        Children.Add(tree);
        tree.AddHandler(TreeViewItem.ExpandedEvent, new RoutedEventHandler((_, e) =>
        {
            if ((e.OriginalSource as TreeViewItem)?.DataContext is FolderNode node)
                _ = Load(node);
        }));
        tree.PreviewKeyDown += (_, e) =>
        {
            if (tree.SelectedItem is not FolderNode node || node.Path.Length == 0)
                return;
            if (e.Key is Key.Enter or Key.Space)
                FolderInvoked?.Invoke(node.Path);
            else if (e.Key == Key.F5)
                _ = Load(node, again: true);
            else
                return;
            e.Handled = true;
        };
        tree.MouseLeftButtonUp += (_, e) =>
        {
            // Pas sur le chevron : il ne fait que déplier.
            for (var v = e.OriginalSource as DependencyObject; v != null && v is not TreeView; v = VisualTreeHelper.GetParent(v))
            {
                if (v is System.Windows.Controls.Primitives.ToggleButton)
                    return;
                if (v is TreeViewItem { DataContext: FolderNode { Path.Length: > 0 } node })
                {
                    FolderInvoked?.Invoke(node.Path);
                    return;
                }
            }
        };
        tree.PreviewMouseRightButtonUp += (_, e) =>
        {
            for (var v = e.OriginalSource as DependencyObject; v != null && v is not TreeView; v = VisualTreeHelper.GetParent(v))
                if (NodeOf(v) is { } node)
                {
                    e.Handled = true;
                    MenuRequested?.Invoke(node.Path);
                    return;
                }
        };
        // Reveal fait défiler l'arbre, jamais la colonne qui l'entoure.
        AddHandler(RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler((_, e) => e.Handled = true));
        Loaded += (_, _) =>
        {
            FolderIcons.Watch();
            FolderIcons.PaletteChanged += Repaint;
            _ = LoadRoots();
        };
        Unloaded += (_, _) => FolderIcons.PaletteChanged -= Repaint;
    }

    void Repaint()
    {
        void Walk(FolderNode n)
        {
            n.Repaint();
            foreach (var c in n.Children)
                Walk(c);
        }
        foreach (var r in roots)
            Walk(r);
    }

    internal static FolderNode? NodeOf(DependencyObject d) => d is TreeViewItem { DataContext: FolderNode { Path.Length: > 0 } n } ? n
        : null;

    internal void RequestMenu()
    {
        if (Selected is { } path)
            MenuRequested?.Invoke(path);
    }

    // Lecteur branché ou retiré, dossiers cachés affichés ou non : tout est relu, l'arbre se redéplie au prochain Reveal.
    internal Task Refresh()
    {
        reveal++;
        roots.Clear();
        return rootsTask = Roots();
    }

    internal Task LoadRoots() => rootsTask ??= Roots();

    async Task Roots()
    {
        // IsReady peut traîner (lecteur réseau absent) : hors thread d'interface, avec un délai par lecteur.
        var found = await Task.Run(() => DriveInfo.GetDrives().Select(d =>
        {
            var probe = Task.Run(() =>
            {
                try
                {
                    return d.IsReady ? (d.VolumeLabel is { Length: > 0 } label ? label + " (" + d.Name.TrimEnd('\\') + ")"
                        : d.Name.TrimEnd('\\')) : null;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
            });
            return (d.Name, Label: probe.Wait(1500) ? probe.Result : d.Name.TrimEnd('\\'));
        }).Where(d => d.Label != null).ToList());
        foreach (var (name, label) in found.Where(f => roots.All(r => r.Path != f.Name)))
            roots.Add(new FolderNode(name, label!));
    }

    internal static List<(string Path, string Name, bool Link)> List(string path, bool hidden)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = HiddenRule.Skip(hidden)
        };
        try
        {
            var list = new DirectoryInfo(path).EnumerateDirectories("*", options).Where(d => !HiddenRule.Off(d.Attributes, hidden))
                .Select(d => (d.FullName, d.Name, (d.Attributes & FileAttributes.ReparsePoint) != 0 && d.LinkTarget != null)).ToList();
            list.Sort((a, b) => string.Compare(a.Item2, b.Item2, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return new(); }
    }

    Task Load(FolderNode node, bool again = false)
    {
        if (node.Loading is { IsCompleted: false })
            return node.Loading;
        if (node.Loaded && !again)
            return Task.CompletedTask;
        return node.Loading = Fill(node);
    }

    async Task Fill(FolderNode node)
    {
        bool hidden = ShowHidden;
        var found = await Task.Run(() => List(node.Path, hidden));
        var old = node.Children.Where(c => c.Path.Length > 0).ToDictionary(c => c.Path, StringComparer.OrdinalIgnoreCase);
        node.Children.Clear();
        foreach (var (path, name, link) in found)
            node.Children.Add(old.TryGetValue(path, out var kept) ? kept : new FolderNode(path, name, link));
        node.Loaded = true;
    }

    // Déplie jusqu'au dossier, le sélectionne et le fait défiler à l'écran, sans prendre le focus. Un nouvel appel annule le précédent.
    internal async Task Reveal(string path)
    {
        int mine = ++reveal;
        await LoadRoots();
        if (mine != reveal || string.IsNullOrEmpty(path) || !System.IO.Path.IsPathFullyQualified(path))
            return;
        string full = System.IO.Path.TrimEndingDirectorySeparator(path);
        var node = roots.FirstOrDefault(r => (full + "\\").StartsWith(r.Path, StringComparison.OrdinalIgnoreCase));
        if (node == null)
            return;
        var chain = new List<FolderNode> { node };
        foreach (var part in full[Math.Min(full.Length, node.Path.Length)..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            await Load(node);
            if (mine != reveal)
                return;
            var next = node.Children.FirstOrDefault(c => string.Equals(c.Name, part, StringComparison.OrdinalIgnoreCase));
            if (next == null)
            {
                string child = System.IO.Path.Combine(node.Path, part);
                // Dossier masqué ou créé depuis le chargement : ajouté s'il existe.
                if (!await Task.Run(() => Directory.Exists(child)) || mine != reveal)
                    break;
                node.Children.Add(next = new FolderNode(child, part));
            }
            node.IsExpanded = true;
            chain.Add(node = next);
        }
        node.IsSelected = true;
        Scroll(chain);
    }

    // Génère les conteneurs virtualisés le long du chemin.
    void Scroll(List<FolderNode> chain)
    {
        ItemsControl parent = tree;
        foreach (var node in chain)
        {
            parent.ApplyTemplate();
            parent.UpdateLayout();
            if (parent.ItemContainerGenerator.ContainerFromItem(node) is not TreeViewItem item)
            {
                if (Panel(parent) is not { } panel)
                    return;
                panel.BringIndexIntoViewPublic(parent.Items.IndexOf(node));
                parent.UpdateLayout();
                if (parent.ItemContainerGenerator.ContainerFromItem(node) is not TreeViewItem made)
                    return;
                item = made;
            }
            parent = item;
        }
        // Largeur nulle : défile verticalement sans décaler l'arbre vers la droite.
        (parent as FrameworkElement)?.BringIntoView(new Rect(0, 0, 0, 30));
    }

    static VirtualizingPanel? Panel(DependencyObject from)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is VirtualizingPanel p)
                return p;
            if (child is not TreeViewItem && Panel(child) is { } found)
                return found;
        }
        return null;
    }

    const string Xaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
  xmlns:local="clr-namespace:WinlestiaFiles;assembly=Winlestia.Files">
  <Style x:Key="Chevron" TargetType="ToggleButton">
    <Setter Property="Focusable" Value="False"/>
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ToggleButton">
      <Grid Background="Transparent">
        <Path x:Name="P" Data="M0,0 L4,4 L0,8" Width="4" Height="8" StrokeThickness="1.4"
            HorizontalAlignment="Center" VerticalAlignment="Center"
          RenderTransformOrigin="0.5,0.5" Stroke="{Binding Label, Source={x:Static local:LiveBrushes.Instance}}"/>
      </Grid>
      <ControlTemplate.Triggers><Trigger Property="IsChecked" Value="True">
        <Setter TargetName="P" Property="RenderTransform"><Setter.Value><RotateTransform Angle="90"/></Setter.Value></Setter>
      </Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style x:Key="Node" TargetType="TreeViewItem">
    <Setter Property="Foreground" Value="{Binding OnSurface, Source={x:Static local:TreeBrushes.Instance}}"/>
    <Setter Property="IsExpanded" Value="{Binding IsExpanded, Mode=TwoWay}"/>
    <Setter Property="IsSelected" Value="{Binding IsSelected, Mode=TwoWay}"/>
    <Setter Property="AutomationProperties.Name" Value="{Binding Name}"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TreeViewItem">
      <StackPanel>
        <Grid Height="30" Background="Transparent">
          <Border x:Name="Bd" CornerRadius="10" Margin="0,1"/>
          <Border x:Name="Hv" CornerRadius="10" Margin="0,1" Opacity="0"
              Background="{Binding Hover, Source={x:Static local:LiveBrushes.Instance}}"/>
          <Border x:Name="Fr" CornerRadius="10" Margin="0,1" BorderThickness="2" BorderBrush="Transparent"/>
          <Grid x:Name="Row"
              Margin="{Binding RelativeSource={RelativeSource TemplatedParent}, Converter={x:Static local:TreeIndent.Instance}}">
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width="18"/><ColumnDefinition Width="24"/><ColumnDefinition Width="*"/>
                </Grid.ColumnDefinitions>
            <ToggleButton x:Name="Ex" Style="{StaticResource Chevron}"
                IsChecked="{Binding IsExpanded, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}"/>
            <Image Grid.Column="1" x:Name="Im" Source="{Binding Icon}" Width="16" Height="16"/>
            <Path Grid.Column="1" x:Name="Dr" Visibility="Collapsed" Width="16" Height="8" StrokeThickness="1.3"
                Data="M2,0.5 H14 Q15.5,0.5 15.5,2 V6 Q15.5,7.5 14,7.5 H2 Q0.5,7.5 0.5,6 V2 Q0.5,0.5 2,0.5 Z M11,4 H13"
              Stroke="{Binding Label, Source={x:Static local:LiveBrushes.Instance}}"/>
            <TextBlock x:Name="Tx" Grid.Column="2" Text="{Binding Name}" ToolTip="{Binding Name}"
                Margin="6,0,8,0" FontSize="13" VerticalAlignment="Center" TextTrimming="CharacterEllipsis"/>
          </Grid>
        </Grid>
        <ItemsPresenter x:Name="Items" Visibility="Collapsed"/>
      </StackPanel>
      <ControlTemplate.Triggers>
        <Trigger Property="IsExpanded" Value="True"><Setter TargetName="Items" Property="Visibility" Value="Visible"/></Trigger>
        <Trigger Property="HasItems" Value="False"><Setter TargetName="Ex" Property="Visibility" Value="Hidden"/></Trigger>
        <DataTrigger Binding="{Binding IsDrive}" Value="True"><Setter TargetName="Dr" Property="Visibility" Value="Visible"/></DataTrigger>
        <Trigger Property="IsMouseOver" SourceName="Row" Value="True"><Setter TargetName="Hv" Property="Opacity" Value="1"/></Trigger>
        <Trigger Property="IsSelected" Value="True">
          <Setter TargetName="Bd" Property="Background" Value="{Binding Selected, Source={x:Static local:LiveBrushes.Instance}}"/>
          <Setter TargetName="Tx" Property="Foreground" Value="{Binding OnSelected, Source={x:Static local:LiveBrushes.Instance}}"/>
        </Trigger>
        <DataTrigger Binding="{Binding IsDrop}" Value="True"><Setter TargetName="Fr" Property="BorderBrush"
          Value="{Binding Ring, Source={x:Static local:LiveBrushes.Instance}}"/></DataTrigger>
        <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Fr" Property="BorderBrush"
          Value="{Binding Ring, Source={x:Static local:LiveBrushes.Instance}}"/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <HierarchicalDataTemplate x:Key="NodeData" ItemsSource="{Binding Children}"/>

  <Style x:Key="Tree" TargetType="TreeView">
    <Setter Property="ItemTemplate" Value="{StaticResource NodeData}"/>
    <Setter Property="ItemContainerStyle" Value="{StaticResource Node}"/>
    <Setter Property="VirtualizingPanel.IsVirtualizing" Value="True"/>
    <Setter Property="VirtualizingPanel.VirtualizationMode" Value="Recycling"/>
    <Setter Property="VirtualizingPanel.ScrollUnit" Value="Pixel"/>
    <Setter Property="TextSearch.TextPath" Value="Name"/>
    <Setter Property="Foreground" Value="{Binding OnSurface, Source={x:Static local:TreeBrushes.Instance}}"/>
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TreeView">
      <ScrollViewer Focusable="False" CanContentScroll="True" HorizontalScrollBarVisibility="Disabled" VerticalScrollBarVisibility="Auto">
        <ItemsPresenter/>
      </ScrollViewer>
    </ControlTemplate></Setter.Value></Setter>
    <Setter Property="ItemsPanel"><Setter.Value>
        <ItemsPanelTemplate><VirtualizingStackPanel IsItemsHost="True"/></ItemsPanelTemplate>
        </Setter.Value></Setter>
  </Style>
</ResourceDictionary>
""";
}

public sealed class TreeBrushes
{
    public static readonly TreeBrushes Instance = new();
    public Brush OnSurface => UI.White;
}

// Retrait selon la profondeur, resserré au-delà de quatre niveaux pour garder la place du nom.
public sealed class TreeIndent : System.Windows.Data.IValueConverter
{
    public static readonly TreeIndent Instance = new();
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        int depth = 0;
        for (var p = value is TreeViewItem item ? ItemsControl.ItemsControlFromItemContainer(item) : null; p is TreeViewItem t;
            p = ItemsControl.ItemsControlFromItemContainer(t))
            depth++;
        return new Thickness(4 + Math.Min(depth, 4) * 12 + Math.Clamp(depth - 4, 0, 10) * 4, 0, 0, 0);
    }
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        System.Windows.Data.Binding.DoNothing;
}
