// Modèles de la liste de détails (lignes, barre de défilement, coque de liste). Les pinceaux atteignent les modèles par LiveBrushes
// (un Binding), jamais par DynamicResource ni par une valeur de Setter : WPF les fige, et un pinceau figé ne peut pas être repeint sur
// place.
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

// Propriétés CLR simples renvoyant les pinceaux vivants partagés (PanneauxGlass.UI.T) : liées depuis le XAML, jamais figées.
public sealed class LiveBrushes
{
    public static readonly LiveBrushes Instance = new();
    public Brush Hover => UI.Tint;
    public Brush Selected => UI.Selected;
    public Brush Accent => UI.T(M3Role.Primary);
    public Brush DropTarget => UI.T(M3Role.PrimaryContainer);
    public Brush OnSelected => UI.T(M3Role.OnPrimaryContainer);
    public Brush Ring => UI.T(M3Role.Primary);
    public Brush Label => UI.Label;
    public Brush Thumb => UI.T(M3Role.OnSurface, 70);
    public Brush ThumbHot => UI.T(M3Role.OnSurface, 130);
}

internal static class Styles
{
    const string Xaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
  xmlns:sys="clr-namespace:System;assembly=System.Runtime" xmlns:local="clr-namespace:WinlestiaFiles;assembly=Winlestia.Files">
  <Style TargetType="ScrollBar">
    <Setter Property="Width" Value="@SCROLL@"/>
    <Setter Property="MinWidth" Value="@SCROLL@"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ScrollBar">
          <Grid Background="Transparent">
            <Track x:Name="PART_Track" IsDirectionReversed="True">
              <Track.Resources>
                  <sys:Double x:Key="{x:Static SystemParameters.VerticalScrollBarButtonHeightKey}">56</sys:Double></Track.Resources>
              <Track.DecreaseRepeatButton><RepeatButton Command="{x:Static ScrollBar.PageUpCommand}" Opacity="0" Focusable="False"/>
                </Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton><RepeatButton Command="{x:Static ScrollBar.PageDownCommand}" Opacity="0" Focusable="False"/>
                </Track.IncreaseRepeatButton>
              <Track.Thumb>
                <Thumb>
                  <Thumb.Template>
                    <ControlTemplate TargetType="Thumb">
                      <Border x:Name="T" Margin="3,0" CornerRadius="3"
                        Background="{Binding Thumb, Source={x:Static local:LiveBrushes.Instance}}"/>
                      <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="T" Property="Background"
                          Value="{Binding ThumbHot, Source={x:Static local:LiveBrushes.Instance}}"/></Trigger>
                        <Trigger Property="IsDragging" Value="True"><Setter TargetName="T" Property="Background"
                          Value="{Binding ThumbHot, Source={x:Static local:LiveBrushes.Instance}}"/></Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="PART_Track" Property="Visibility" Value="Hidden"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="ListStyle" TargetType="ListBox">
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ListBox">
          <ScrollViewer Focusable="False" Padding="{TemplateBinding Padding}"><ItemsPresenter/></ScrollViewer>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Anneau de focus clavier des boutons ronds. -->
  <Style x:Key="FocusRing">
    <Setter Property="Control.Template">
      <Setter.Value>
        <ControlTemplate>
          <Border CornerRadius="18" BorderThickness="2" BorderBrush="{Binding Ring, Source={x:Static local:LiveBrushes.Instance}}"/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Case à cocher de sélection (option) : la visibilité vient d'une ressource posée par vue ; clavier : Ctrl+Espace. -->
  <Style x:Key="SelectBox" TargetType="CheckBox">
    <Setter Property="Focusable" Value="False"/>
    <Setter Property="AutomationProperties.Name" Value="{Binding Name}"/>
    <Setter Property="IsChecked" Value="{Binding IsSelected, Mode=TwoWay, RelativeSource={RelativeSource AncestorType=ListBoxItem}}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="CheckBox">
          <Grid Width="24" Height="24" Background="Transparent">
            <Border x:Name="B" Width="16" Height="16" CornerRadius="4" BorderThickness="1.5"
              BorderBrush="{Binding Label, Source={x:Static local:LiveBrushes.Instance}}" Background="Transparent"/>
            <Path x:Name="M" Data="M 7,12 L 10.5,15.5 L 17,8.5" StrokeThickness="2" Visibility="Collapsed"
              Stroke="{Binding Accent, Source={x:Static local:LiveBrushes.Instance}}"/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="M" Property="Visibility" Value="Visible"/>
              <Setter TargetName="B" Property="BorderBrush" Value="{Binding Accent, Source={x:Static local:LiveBrushes.Instance}}"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="RowStyle" TargetType="ListBoxItem">
    <Setter Property="Height" Value="{DynamicResource RowH}"/>
    <Setter Property="Padding" Value="0"/>
    <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
    <Setter Property="VerticalContentAlignment" Value="Center"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ListBoxItem">
          <Grid Background="Transparent" SnapsToDevicePixels="True">
            <Border x:Name="Bd" CornerRadius="10" Margin="0,1" Background="Transparent"/>
            <Border x:Name="Hv" CornerRadius="10" Margin="0,1" Opacity="0"
                Background="{Binding Hover, Source={x:Static local:LiveBrushes.Instance}}"/>
            <Border x:Name="Fr" CornerRadius="10" Margin="0,1" BorderThickness="2" BorderBrush="Transparent"/>
            <DockPanel>
              <CheckBox DockPanel.Dock="Left" Style="{StaticResource SelectBox}" Visibility="{DynamicResource CheckRow}"
                VerticalAlignment="Center"/>
              <ContentPresenter x:Name="Cp" VerticalAlignment="{TemplateBinding VerticalContentAlignment}"/>
            </DockPanel>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Trigger.EnterActions><BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName="Hv" Storyboard.TargetProperty="Opacity"
              To="1" Duration="@ANIM@"/></Storyboard></BeginStoryboard></Trigger.EnterActions>
              <Trigger.ExitActions><BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName="Hv" Storyboard.TargetProperty="Opacity"
              To="0" Duration="@ANIM@"/></Storyboard></BeginStoryboard></Trigger.ExitActions>
            </Trigger>
            <Trigger Property="IsSelected" Value="True"><Setter TargetName="Bd" Property="Opacity" Value="{DynamicResource SelectedFill}"/>
              <Setter TargetName="Bd" Property="Background"
              Value="{Binding Selected, Source={x:Static local:LiveBrushes.Instance}}"/><Setter TargetName="Cp"
              Property="TextElement.Foreground" Value="{Binding OnSelected, Source={x:Static local:LiveBrushes.Instance}}"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Fr" Property="BorderBrush"
              Value="{Binding Ring, Source={x:Static local:LiveBrushes.Instance}}"/></Trigger>
            <DataTrigger Binding="{Binding DropHot}" Value="True"><Setter TargetName="Bd" Property="Opacity" Value="1"/>
              <Setter TargetName="Bd" Property="Background"
              Value="{Binding DropTarget, Source={x:Static local:LiveBrushes.Instance}}"/></DataTrigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <DataTemplate x:Key="RowTemplate">
    <Grid Opacity="{Binding CutOpacity}">
      <Grid.ColumnDefinitions>
        <ColumnDefinition Width="@ICON@"/>
        <ColumnDefinition Width="*"/>
        <ColumnDefinition Width="{DynamicResource ColLocW}"/>
        <ColumnDefinition Width="Auto"/>
      </Grid.ColumnDefinitions>
      <TextBlock x:Name="Ic" Text="{Binding Icon, Mode=OneTime}" FontFamily="{DynamicResource IconFont}" FontSize="22"
        Foreground="{Binding Label, Source={x:Static local:LiveBrushes.Instance}}" HorizontalAlignment="Center" VerticalAlignment="Center"/>
      <local:ShellImage Cell="24" Width="24" Height="24" HorizontalAlignment="Center" VerticalAlignment="Center"/>
      <TextBlock Grid.Column="1" Text="{Binding DisplayName, Mode=OneTime}" TextTrimming="CharacterEllipsis" VerticalAlignment="Center"
        Margin="4,0,12,0"/>
      <TextBlock x:Name="Wh" Grid.Column="2" Text="{Binding Where, Mode=OneTime}" TextTrimming="CharacterEllipsis" ClipToBounds="True"
          ToolTip="{Binding Where, Mode=OneTime}"
        Foreground="{Binding Label, Source={x:Static local:LiveBrushes.Instance}}" VerticalAlignment="Center" Margin="12,0"/>
      <local:RowColumns x:Name="Cx" Grid.Column="3" TextElement.Foreground="{Binding Label, Source={x:Static local:LiveBrushes.Instance}}"/>
    </Grid>
    <DataTemplate.Triggers>
      <DataTrigger Binding="{Binding IsDir, Mode=OneTime}" Value="True"><Setter TargetName="Ic" Property="Foreground"
        Value="{Binding Accent, Source={x:Static local:LiveBrushes.Instance}}"/></DataTrigger>
      <DataTrigger Binding="{Binding IsSelected, RelativeSource={RelativeSource AncestorType=ListBoxItem}}" Value="True">
        <Setter TargetName="Wh" Property="Foreground" Value="{Binding OnSelected, Source={x:Static local:LiveBrushes.Instance}}"/>
        <Setter TargetName="Cx" Property="TextElement.Foreground"
            Value="{Binding OnSelected, Source={x:Static local:LiveBrushes.Instance}}"/>
      </DataTrigger>
    </DataTemplate.Triggers>
  </DataTemplate>
  <ItemsPanelTemplate x:Key="TilePanel"><local:TilePanel/></ItemsPanelTemplate>

  <Style x:Key="TileStyle" TargetType="ListBoxItem">
    <Setter Property="Width" Value="@LARGEW@"/>
    <Setter Property="Height" Value="@LARGEH@"/>
    <Setter Property="Margin" Value="@TILEM@"/>
    <Setter Property="Padding" Value="0"/>
    <Setter Property="VerticalContentAlignment" Value="Stretch"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ListBoxItem">
          <Grid Background="Transparent" SnapsToDevicePixels="True">
            <Border x:Name="Bd" CornerRadius="14" Margin="0" Background="Transparent"/>
            <Border x:Name="Hv" CornerRadius="14" Margin="0" Opacity="0"
                Background="{Binding Hover, Source={x:Static local:LiveBrushes.Instance}}"/>
            <Border x:Name="Fr" CornerRadius="14" Margin="0" BorderThickness="2" BorderBrush="Transparent"/>
            <ContentPresenter x:Name="Cp" VerticalAlignment="{TemplateBinding VerticalContentAlignment}"/>
            <CheckBox Style="{StaticResource SelectBox}" Visibility="{DynamicResource CheckTile}" HorizontalAlignment="Left"
              VerticalAlignment="Top" Margin="2"/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Trigger.EnterActions><BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName="Hv" Storyboard.TargetProperty="Opacity"
              To="1" Duration="@ANIM@"/></Storyboard></BeginStoryboard></Trigger.EnterActions>
              <Trigger.ExitActions><BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName="Hv" Storyboard.TargetProperty="Opacity"
              To="0" Duration="@ANIM@"/></Storyboard></BeginStoryboard></Trigger.ExitActions>
            </Trigger>
            <Trigger Property="IsSelected" Value="True"><Setter TargetName="Bd" Property="Opacity" Value="{DynamicResource SelectedFill}"/>
              <Setter TargetName="Bd" Property="Background"
              Value="{Binding Selected, Source={x:Static local:LiveBrushes.Instance}}"/><Setter TargetName="Cp"
              Property="TextElement.Foreground" Value="{Binding OnSelected, Source={x:Static local:LiveBrushes.Instance}}"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Fr" Property="BorderBrush"
              Value="{Binding Ring, Source={x:Static local:LiveBrushes.Instance}}"/></Trigger>
            <DataTrigger Binding="{Binding DropHot}" Value="True"><Setter TargetName="Bd" Property="Opacity" Value="1"/>
              <Setter TargetName="Bd" Property="Background"
              Value="{Binding DropTarget, Source={x:Static local:LiveBrushes.Instance}}"/></DataTrigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <DataTemplate x:Key="TileTemplate">
    <Grid Opacity="{Binding CutOpacity}">
      <Grid.RowDefinitions><RowDefinition Height="124"/><RowDefinition Height="*"/></Grid.RowDefinitions>
      <TextBlock x:Name="Ic" Text="{Binding Icon, Mode=OneTime}" FontFamily="{DynamicResource IconFont}" FontSize="56"
        Foreground="{Binding Label, Source={x:Static local:LiveBrushes.Instance}}" HorizontalAlignment="Center" VerticalAlignment="Center"/>
      <local:ShellImage Thumb="True" Cell="104" Width="104" Height="104" HorizontalAlignment="Center"
        VerticalAlignment="Center" Margin="0,4,0,0"/>
      <TextBlock Grid.Row="1" Text="{Binding DisplayName, Mode=OneTime}" ToolTip="{Binding Name, Mode=OneTime}" TextWrapping="Wrap"
        TextTrimming="CharacterEllipsis" TextAlignment="Center" LineHeight="19" LineStackingStrategy="BlockLineHeight"
        MaxHeight="38" Margin="8,4,8,0" VerticalAlignment="Top"/>
    </Grid>
    <DataTemplate.Triggers>
      <DataTrigger Binding="{Binding IsDir, Mode=OneTime}" Value="True"><Setter TargetName="Ic" Property="Foreground"
        Value="{Binding Accent, Source={x:Static local:LiveBrushes.Instance}}"/></DataTrigger>
    </DataTemplate.Triggers>
  </DataTemplate>

  <Style x:Key="MediumStyle" TargetType="ListBoxItem" BasedOn="{StaticResource TileStyle}">
    <Setter Property="Width" Value="@MEDW@"/>
    <Setter Property="Height" Value="@MEDH@"/>
  </Style>
  <DataTemplate x:Key="MediumTemplate">
    <Grid Opacity="{Binding CutOpacity}">
      <Grid.RowDefinitions><RowDefinition Height="92"/><RowDefinition Height="*"/></Grid.RowDefinitions>
      <TextBlock x:Name="Ic" Text="{Binding Icon, Mode=OneTime}" FontFamily="{DynamicResource IconFont}" FontSize="40"
        Foreground="{Binding Label, Source={x:Static local:LiveBrushes.Instance}}" HorizontalAlignment="Center" VerticalAlignment="Center"/>
      <local:ShellImage Thumb="True" Cell="68" Width="68" Height="68" HorizontalAlignment="Center"
        VerticalAlignment="Center" Margin="0,4,0,0"/>
      <TextBlock Grid.Row="1" Text="{Binding DisplayName, Mode=OneTime}" ToolTip="{Binding Name, Mode=OneTime}" TextWrapping="Wrap"
        TextTrimming="CharacterEllipsis" TextAlignment="Center" LineHeight="19" LineStackingStrategy="BlockLineHeight"
        MaxHeight="38" Margin="6,4,6,0" VerticalAlignment="Top"/>
    </Grid>
    <DataTemplate.Triggers>
      <DataTrigger Binding="{Binding IsDir, Mode=OneTime}" Value="True"><Setter TargetName="Ic" Property="Foreground"
        Value="{Binding Accent, Source={x:Static local:LiveBrushes.Instance}}"/></DataTrigger>
    </DataTemplate.Triggers>
  </DataTemplate>

  <Style x:Key="ListItemStyle" TargetType="ListBoxItem" BasedOn="{StaticResource TileStyle}">
    <Setter Property="Width" Value="@LISTW@"/>
    <Setter Property="Height" Value="{DynamicResource ListH}"/>
    <Setter Property="VerticalContentAlignment" Value="Center"/>
  </Style>
  <DataTemplate x:Key="ListTemplate">
    <Grid Opacity="{Binding CutOpacity}">
      <Grid.ColumnDefinitions><ColumnDefinition Width="40"/><ColumnDefinition Width="*"/>
          <ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
      <CheckBox Grid.Column="2" Style="{StaticResource SelectBox}" Visibility="{DynamicResource CheckList}" VerticalAlignment="Center"/>
      <TextBlock x:Name="Ic" Text="{Binding Icon, Mode=OneTime}" FontFamily="{DynamicResource IconFont}" FontSize="20"
        Foreground="{Binding Label, Source={x:Static local:LiveBrushes.Instance}}" HorizontalAlignment="Center" VerticalAlignment="Center"/>
      <local:ShellImage Cell="22" Width="22" Height="22" HorizontalAlignment="Center" VerticalAlignment="Center"/>
      <TextBlock Grid.Column="1" Text="{Binding DisplayName, Mode=OneTime}" TextTrimming="CharacterEllipsis" VerticalAlignment="Center"
        Margin="4,0,8,0"/>
    </Grid>
    <DataTemplate.Triggers>
      <DataTrigger Binding="{Binding IsDir, Mode=OneTime}" Value="True"><Setter TargetName="Ic" Property="Foreground"
        Value="{Binding Accent, Source={x:Static local:LiveBrushes.Instance}}"/></DataTrigger>
    </DataTemplate.Triggers>
  </DataTemplate>
</ResourceDictionary>
""";

    internal static ResourceDictionary Load()
    {
        var context = new ParserContext();
        context.XmlnsDictionary.Add("", "http://schemas.microsoft.com/winfx/2006/xaml/presentation");
        context.XmlnsDictionary.Add("x", "http://schemas.microsoft.com/winfx/2006/xaml");
        context.XmlnsDictionary.Add("local", "clr-namespace:WinlestiaFiles;assembly=Winlestia.Files");
        static string N(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        double m = 2 * Metrics.TileMargin;
        return (ResourceDictionary)XamlReader.Parse(Xaml
            .Replace("@SCROLL@", N(Metrics.ScrollWidth)).Replace("@ICON@", N(Metrics.IconColumn))
            .Replace("@ANIM@", M3.ReducedEffects ? "0:0:0" : "0:0:0.12").Replace("@TILEM@", N(Metrics.TileMargin))
            .Replace("@LARGEW@", N(Metrics.LargeW - m)).Replace("@LARGEH@", N(Metrics.LargeH - m))
            .Replace("@MEDW@", N(Metrics.MediumW - m)).Replace("@MEDH@", N(Metrics.MediumH - m))
            .Replace("@LISTW@", N(Metrics.ListW - m)), context);
    }
}
