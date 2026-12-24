// Contrôles communs au volet d'aperçu et au renommage : modèles sans couleur (les pinceaux vivants sont posés par le code), anneau
// de focus clavier, noms UI Automation.
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

internal static class PreviewKit
{
    const string Ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' "
        + "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' "
        + "xmlns:local='clr-namespace:WinlestiaFiles;assembly=Winlestia.Files'";
    const string Live = "Source={x:Static local:LiveBrushes.Instance}";

    static ControlTemplate? button, field;

    static ControlTemplate ButtonTemplate => button ??= (ControlTemplate)XamlReader.Parse($$"""
<ControlTemplate {{Ns}} TargetType="ButtonBase">
  <Grid Background="Transparent" SnapsToDevicePixels="True">
    <Border CornerRadius="12" Background="{TemplateBinding Background}"/>
    <Border x:Name="H" CornerRadius="12" Opacity="0" Background="{Binding Hover, {{Live}}}"/>
    <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"
      VerticalAlignment="Center" RecognizesAccessKey="True"/>
    <Border x:Name="F" CornerRadius="12" BorderThickness="2" BorderBrush="Transparent"/>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="H" Property="Opacity" Value="1"/></Trigger>
    <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="F" Property="BorderBrush"
        Value="{Binding Ring, {{Live}}}"/></Trigger>
    <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.38"/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>
""");

    static ControlTemplate FieldTemplate => field ??= (ControlTemplate)XamlReader.Parse($$"""
<ControlTemplate {{Ns}} TargetType="TextBox">
  <Grid>
    <Border CornerRadius="12" Background="{TemplateBinding Background}"/>
    <ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}"
        VerticalAlignment="{TemplateBinding VerticalContentAlignment}"
        Focusable="False"/>
    <Border x:Name="F" CornerRadius="12" BorderThickness="1.5" BorderBrush="Transparent" IsHitTestVisible="False"/>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="F" Property="BorderBrush"
        Value="{Binding Ring, {{Live}}}"/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>
""");

    internal static T Dress<T>(T b, object content, string name, Brush? rest = null) where T : ButtonBase
    {
        b.Content = content;
        b.Template = ButtonTemplate;
        b.OverridesDefaultStyle = true;
        b.FocusVisualStyle = null;
        b.Background = rest ?? Brushes.Transparent;
        b.Foreground = UI.White;
        b.FontFamily = M3.Body;
        b.FontSize = M3.FontSmall;
        b.MinHeight = Metrics.CommandHeight;
        b.Padding = new Thickness(M3.Sp4, 0, M3.Sp4, 0);
        b.HorizontalContentAlignment = HorizontalAlignment.Center;
        b.Cursor = Cursors.Hand;
        AutomationProperties.SetName(b, name);
        return b;
    }

    internal static Button Button(string label, Action action, Brush? rest = null)
    {
        var b = Dress(new Button(), label, label, rest ?? UI.T(M3Role.SecondaryContainer));
        b.Click += (_, _) => action();
        return b;
    }

    // Choix exclusif en segments ; les flèches passent d'un segment à l'autre.
    internal static Border Segments<T>(string name, T initial, Action<T> changed, params (T Value, string Label, string Name)[] options)
        where T : struct, Enum
    {
        var row = new UniformGrid { Rows = 1 };
        string group = name + Guid.NewGuid().ToString("N");
        foreach (var option in options)
        {
            var radio = Dress(new RadioButton { GroupName = group, Tag = option.Value }, option.Label, name + " : " + option.Name);
            radio.MinHeight = 30;
            radio.Padding = new Thickness(M3.Pad1, 0, M3.Pad1, 0);
            void Paint()
            {
                bool on = radio.IsChecked == true;
                radio.Background = on ? UI.T(M3Role.PrimaryContainer) : Brushes.Transparent;
                radio.Foreground = on ? UI.T(M3Role.OnPrimaryContainer) : UI.Label;
            }
            radio.Checked += (_, _) => { Paint(); changed(option.Value); };
            radio.Unchecked += (_, _) => Paint();
            radio.IsChecked = option.Value.Equals(initial);
            Paint();
            row.Children.Add(radio);
        }
        KeyboardNavigation.SetDirectionalNavigation(row, KeyboardNavigationMode.Cycle);
        return new Border
        {
            Background = UI.T(M3Role.SurfaceContainer),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(3),
            Child = row
        };
    }

    internal static CheckBox Check(string label, Action<bool> changed)
    {
        var mark = new TextBlock
        {
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 16,
            VerticalAlignment = VerticalAlignment.Center,
            Text = "\uE739",
            Margin = new Thickness(0, 0, M3.Sp2, 0)
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(mark);
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var box = Dress(new CheckBox(), row, label);
        box.HorizontalContentAlignment = HorizontalAlignment.Left;
        box.MinHeight = 32;
        box.Padding = new Thickness(M3.Pad2, 0, M3.Pad2, 0);
        box.Checked += (_, _) => { mark.Text = "\uE73A"; changed(true); };
        box.Unchecked += (_, _) => { mark.Text = "\uE739"; changed(false); };
        return box;
    }

    internal static TextBox Field(string name, string value = "") => Plain(new TextBox
    {
        Text = value,
        Template = FieldTemplate,
        Height = Metrics.CommandHeight,
        Padding = new Thickness(M3.Pad3, 0, M3.Pad3, 0),
        VerticalContentAlignment = VerticalAlignment.Center,
        Background = UI.T(M3Role.SurfaceContainer)
    }, name);

    internal static TextBox Plain(TextBox box, string name)
    {
        box.Foreground = UI.White;
        box.CaretBrush = UI.White;
        box.SelectionBrush = UI.T(M3Role.Primary);
        box.BorderThickness = new Thickness(0);
        box.FontFamily = M3.Body;
        box.FontSize = M3.FontSmall;
        AutomationProperties.SetName(box, name);
        return box;
    }

    internal static TextBlock Line(string text, double size = 0, Brush? color = null, bool bold = false, bool wrap = false)
    {
        var block = UI.Text(text, size > 0 ? size : M3.FontSmall, color, bold);
        if (wrap)
            block.TextWrapping = TextWrapping.Wrap;
        else
            block.TextTrimming = TextTrimming.CharacterEllipsis;
        return block;
    }
}
