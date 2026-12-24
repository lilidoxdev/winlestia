// Petite saisie modale (nom d'un lecteur) : même carte que ConfirmDialog. Entrée valide, Échap annule, l'erreur s'affiche sous le champ.
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using PanneauxGlass;

namespace WinlestiaFiles;

internal static class TextDialog
{
    internal static string? Ask(Window owner, string title, string text, Func<string, string?> error)
    {
        string? answer = null;
        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            ShowInTaskbar = false,
            AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent,
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = M3.Body,
            Title = title
        };
        var box = new TextBox
        {
            Text = text,
            FontSize = M3.FontSmall,
            Foreground = UI.White,
            CaretBrush = UI.White,
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(box, title);
        var field = new Border
        {
            Height = Metrics.CommandHeight,
            CornerRadius = new CornerRadius(M3.Small),
            Background = UI.Tint,
            Padding = new Thickness(M3.Pad3, 0, M3.Pad3, 0),
            Margin = new Thickness(0, M3.Sp4, 0, M3.Pad1),
            Child = box
        };
        var wrong = UI.Text("", 12, UI.T(M3Role.Error));
        wrong.TextWrapping = TextWrapping.Wrap;
        wrong.MinHeight = 18;
        AutomationProperties.SetLiveSetting(wrong, AutomationLiveSetting.Polite);
        var cancel = UI.Flat(L.T("cancel"), 36, new CornerRadius(M3.Small));
        cancel.Padding = new Thickness(M3.Sp4, 0, M3.Sp4, 0);
        cancel.IsCancel = true;
        var ok = UI.Flat("OK", 36, new CornerRadius(M3.Small), UI.T(M3Role.PrimaryContainer));
        ok.Padding = new Thickness(M3.Sp4, 0, M3.Sp4, 0);
        ok.Foreground = UI.T(M3Role.OnPrimaryContainer);
        ok.Margin = new Thickness(M3.Pad1, 0, 0, 0);
        ok.IsDefault = true;
        ok.Click += (_, _) => { answer = box.Text; win.Close(); };
        box.TextChanged += (_, _) =>
        {
            wrong.Text = error(box.Text) ?? "";
            ok.IsEnabled = wrong.Text.Length == 0;
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        var stack = new StackPanel();
        stack.Children.Add(UI.Text(title, M3.FontTitle, UI.White, true));
        stack.Children.Add(field);
        stack.Children.Add(wrong);
        stack.Children.Add(buttons);
        win.Content = new Border
        {
            Background = UI.T(M3Role.SurfaceHigh),
            CornerRadius = new CornerRadius(M3.Normal),
            BorderBrush = UI.Hairline,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(M3.Sp5),
            Width = 380,
            Margin = new Thickness(12),
            Child = stack
        };
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        win.ShowDialog();
        return answer;
    }
}
