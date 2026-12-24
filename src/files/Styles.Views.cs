// Modèles et styles des vues en cellules : une icône de n'importe quelle taille, Petites icônes, Mosaïques, Contenu.
// Fabriqués à la première demande et gardés par taille ; les couleurs suivent le thème par LiveBrushes.
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;

namespace WinlestiaFiles;

internal static class ViewStyles
{
    internal sealed record Look(Style Style, DataTemplate Template);
    static readonly Dictionary<(ViewMode, int), Look> made = new();

    // Taille de cellule, marges comprises. Largeur infinie : une seule colonne.
    internal static (double W, double H) Cell(ViewMode mode, int icon) => mode switch
    {
        ViewMode.List => (Metrics.ListW, Metrics.ListRowHeight + 2 * Metrics.TileMargin),
        ViewMode.Small => (Metrics.SmallW, Metrics.SmallH),
        ViewMode.Tiles => (Metrics.TilesW, Metrics.TilesH),
        ViewMode.Content => (1e6, Metrics.ContentH),
        ViewMode.Details => (1, Metrics.RowHeight),
        _ when icon == ViewZoom.Medium => (Metrics.MediumW, Metrics.MediumH),
        _ => (icon + Metrics.LargeW - ViewZoom.Large, icon + Metrics.LargeH - ViewZoom.Large)
    };

    internal static Look Of(ViewMode mode, int icon, ResourceDictionary shared)
    {
        if (!made.TryGetValue((mode, icon), out var look))
        {
            var (w, h) = Cell(mode, icon);
            double m = 2 * Metrics.TileMargin;
            var style = new Style(typeof(System.Windows.Controls.ListBoxItem), (Style)shared["TileStyle"]);
            style.Setters.Add(new Setter(FrameworkElement.WidthProperty, w > 1e5 ? double.NaN : w - m));
            style.Setters.Add(new Setter(FrameworkElement.HeightProperty, h - m));
            if (!ViewZoom.IsIcon(mode))
                style.Setters.Add(new Setter(System.Windows.Controls.Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            made[(mode, icon)] = look = new(style, (DataTemplate)XamlReader.Parse(Xaml(mode, icon), Context()));
        }
        return look;
    }

    static ParserContext Context()
    {
        var context = new ParserContext();
        context.XmlnsDictionary.Add("", "http://schemas.microsoft.com/winfx/2006/xaml/presentation");
        context.XmlnsDictionary.Add("x", "http://schemas.microsoft.com/winfx/2006/xaml");
        context.XmlnsDictionary.Add("local", "clr-namespace:WinlestiaFiles;assembly=Winlestia.Files");
        return context;
    }

    const string LiveLabel = "{Binding Label, Source={x:Static local:LiveBrushes.Instance}}";

    const string LiveAccent = "{Binding Accent, Source={x:Static local:LiveBrushes.Instance}}";

    static string Icon(int size, bool thumb, int glyph) => $$"""
      <TextBlock x:Name="Ic" Text="{Binding Icon, Mode=OneTime}" FontFamily="{DynamicResource IconFont}" FontSize="{{glyph}}"
        Foreground="{{LiveLabel}}" HorizontalAlignment="Center" VerticalAlignment="Center"/>
      <local:ShellImage Thumb="{{thumb}}" Cell="{{size}}" Width="{{size}}" Height="{{size}}"
          HorizontalAlignment="Center" VerticalAlignment="Center"/>
""";

    static string Line(string binding, string extra = "") =>
        $"<TextBlock Text=\"{{Binding {binding}, Mode=OneTime}}\" TextTrimming=\"CharacterEllipsis\" {extra}/>";
    static string Quiet(string binding, string extra = "") => Line(binding, $"FontSize=\"12\" Foreground=\"{LiveLabel}\" {extra}");

    static string Xaml(ViewMode mode, int icon)
    {
        string body = mode switch
        {
            ViewMode.Small => $$"""
      <Grid.ColumnDefinitions><ColumnDefinition Width="28"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
{{Icon(16, false, 15)}}
      {{Line("DisplayName", "Grid.Column=\"1\" VerticalAlignment=\"Center\" Margin=\"2,0,8,0\"")}}
""",
            ViewMode.Tiles => $$"""
      <Grid.ColumnDefinitions><ColumnDefinition Width="68"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
{{Icon(48, true, 32)}}
      <StackPanel Grid.Column="1" VerticalAlignment="Center" Margin="2,0,10,0">
        {{Line("DisplayName")}}{{Quiet("TypeLabel", "Margin=\"0,2,0,0\"")}}{{Quiet("SizeText", "Margin=\"0,1,0,0\"")}}
      </StackPanel>
""",
            ViewMode.Content => $$"""
      <Grid.ColumnDefinitions>
          <ColumnDefinition Width="60"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/>
          </Grid.ColumnDefinitions>
{{Icon(40, true, 28)}}
      <StackPanel Grid.Column="1" VerticalAlignment="Center" Margin="2,0,16,0">
        {{Line("DisplayName")}}{{Quiet("TypeLabel", "Margin=\"0,3,0,0\"")}}
      </StackPanel>
      <StackPanel Grid.Column="2" VerticalAlignment="Center" Margin="0,0,16,0">
        {{Quiet("ModifiedText", "TextAlignment=\"Right\"")}}{{Quiet("SizeText", "TextAlignment=\"Right\" Margin=\"0,3,0,0\"")}}
      </StackPanel>
""",
            _ => $$"""
      <Grid.RowDefinitions><RowDefinition Height="{{icon + 20}}"/><RowDefinition Height="*"/></Grid.RowDefinitions>
{{Icon(icon, true, icon * 54 / 100)}}
      <TextBlock Grid.Row="1" Text="{Binding DisplayName, Mode=OneTime}" ToolTip="{Binding Name, Mode=OneTime}" TextWrapping="Wrap"
        TextTrimming="CharacterEllipsis" TextAlignment="Center" LineHeight="19" LineStackingStrategy="BlockLineHeight"
        MaxHeight="38" Margin="8,4,8,0" VerticalAlignment="Top"/>
"""
        };
        return $$"""
<DataTemplate>
    <Grid Opacity="{Binding CutOpacity}">
{{body}}
    </Grid>
    <DataTemplate.Triggers>
      <DataTrigger Binding="{Binding IsDir, Mode=OneTime}" Value="True"><Setter TargetName="Ic" Property="Foreground"
        Value="{{LiveAccent}}"/></DataTrigger>
    </DataTemplate.Triggers>
</DataTemplate>
""";
    }
}
