// En-tête de groupe repliable (chevron, titre, compteur), posé par TilePanel entre les rangées.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

namespace WinlestiaFiles;

public sealed class GroupHeader : ToggleButton
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(GroupHeader));
    public static readonly DependencyProperty TotalProperty =
        DependencyProperty.Register(nameof(Total), typeof(string), typeof(GroupHeader));
    public string Title
    {
        get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value);
    }
    public string Total
    {
        get => (string)GetValue(TotalProperty); set => SetValue(TotalProperty, value);
    }
    internal GroupSection Section { get; private set; } = null!;

    internal GroupHeader()
    {
        Style = look ??= (Style)XamlReader.Parse(Xaml);
        Height = GroupMap.HeaderHeight;
    }

    internal void Show(GroupSection section)
    {
        Section = section;
        Title = section.Key.Label;
        Total = section.Count.ToString(L.Culture);
        IsChecked = !section.Collapsed;
        AutomationProperties.SetName(this, Title + ", " + L.N("status.items.one", "status.items.many", section.Count));
    }

    static Style? look;
    const string Xaml = """
<Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
  xmlns:local="clr-namespace:WinlestiaFiles;assembly=Winlestia.Files" TargetType="local:GroupHeader">
  <Setter Property="Cursor" Value="Hand"/>
  <Setter Property="FocusVisualStyle"><Setter.Value>
    <Style><Setter Property="Control.Template"><Setter.Value><ControlTemplate>
      <Border CornerRadius="10" BorderThickness="2" BorderBrush="{Binding Ring, Source={x:Static local:LiveBrushes.Instance}}"/>
    </ControlTemplate></Setter.Value></Setter></Style>
  </Setter.Value></Setter>
  <Setter Property="Template"><Setter.Value>
<ControlTemplate TargetType="local:GroupHeader">
  <Grid Background="Transparent">
    <Border x:Name="Hv" CornerRadius="10" Margin="0,2" Opacity="0"
        Background="{Binding Hover, Source={x:Static local:LiveBrushes.Instance}}"/>
    <StackPanel Orientation="Horizontal" Margin="9,0" VerticalAlignment="Center">
      <Path x:Name="Chevron" Data="M0,0 L4,4 L8,0" Width="8" Height="4" StrokeThickness="1.4" Margin="3,1,13,0"
        Stroke="{Binding Label, Source={x:Static local:LiveBrushes.Instance}}" VerticalAlignment="Center" RenderTransformOrigin="0.5,0.5"/>
      <TextBlock Text="{TemplateBinding Title}" FontSize="13" FontWeight="SemiBold"
        Foreground="{Binding Accent, Source={x:Static local:LiveBrushes.Instance}}"/>
      <TextBlock Text="{TemplateBinding Total}" FontSize="12" Margin="10,1,0,0"
        Foreground="{Binding Label, Source={x:Static local:LiveBrushes.Instance}}"/>
    </StackPanel>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Hv" Property="Opacity" Value="1"/></Trigger>
    <Trigger Property="IsChecked" Value="False">
      <Setter TargetName="Chevron" Property="RenderTransform"><Setter.Value><RotateTransform Angle="-90"/></Setter.Value></Setter>
    </Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>
  </Setter.Value></Setter>
</Style>
""";
}
