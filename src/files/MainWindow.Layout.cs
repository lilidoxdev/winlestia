// MainWindow : construction de la mise en page (onglets, navigation, carte principale, chrome DWM).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    // ---- layout ----------------------------------------------------------------------------------------------

    FrameworkElement TabRow()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        plus = UI.Flat(UI.Glyph("", 14), Metrics.TabHeight, new CornerRadius(17));
        plus.Width = Metrics.TabHeight;
        Accessible(plus, L.T("tab.new"));
        plus.ToolTip = L.Tip("tab.new", "Ctrl+T");
        plus.Click += (_, _) => AddTab(Active.Location);
        tabStrip.Children.Add(plus);
        var scroll =
            new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalAlignment = HorizontalAlignment.Left,
                Content = tabStrip,
                VerticalAlignment = VerticalAlignment.Center
            };
        WindowChrome.SetIsHitTestVisibleInChrome(scroll, true);
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        controls.Children.Add(Caption("", () => WindowState = WindowState.Minimized));
        controls.Children.Add(Caption("", ToggleMaximized));
        controls.Children.Add(Caption("", Close));
        string[] names = { L.T("win.minimize"), L.T("win.maximize"), L.T("tab.close.window") };
        for (int i = 0; i < names.Length; i++)
            Accessible((Button)controls.Children[i], names[i]);
        Grid.SetColumn(controls, 1);
        grid.Children.Add(scroll);
        grid.Children.Add(controls);
        return grid;
    }

    FrameworkElement NavRow()
    {
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sortButton = null!;                         // la commande de tri vit dans la barre de commandes (MainWindow.Cmd.cs)
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(BuildFilter());
        Grid.SetColumn(right, 2);
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, M3.Pad2, 0) };
        back = NavButton("", L.Tip("nav.back", "Alt+Left"), () => Active.Back());
        forward = NavButton("", L.Tip("nav.forward", "Alt+Right"), () => Active.Forward());
        up = NavButton("", L.Tip("nav.up", "Alt+Up"), () => Active.Up());
        nav.Children.Add(back);
        nav.Children.Add(forward);
        recent = NavButton("", Words.Of("Recent locations", "Emplacements récents", "Ubicaciones recientes", "Недавние расположения"),
            ShowHistory);
        recent.Content = UI.Glyph("\uE70D", 9);
        recent.Width = 22;
        nav.Children.Add(recent);
        nav.Children.Add(up);

        crumbs = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(M3.Pad2, 0, M3.Pad2, 0)
        };
        crumbScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = crumbs,
            VerticalAlignment = VerticalAlignment.Center
        };
        crumbs.SizeChanged += (_, _) => { FitCrumbs(); crumbScroll.ScrollToRightEnd(); };
        crumbScroll.SizeChanged += (_, _) => { FitCrumbs(); crumbScroll.ScrollToRightEnd(); };
        addressBox = new TextBox
        {
            Height = Metrics.FieldHeight - 2,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(M3.Sp3, 0, M3.Sp3, 0),
            Background = Brushes.Transparent,
            Foreground = UI.White,
            BorderThickness = new Thickness(0),
            FontSize = M3.FontSmall,
            FontFamily = M3.Body,
            CaretBrush = UI.White,
            Visibility = Visibility.Collapsed,
            Template = AddressTemplate()
        };
        addressBox.LostKeyboardFocus += (_, _) => EndEdit();
        addressBox.GotKeyboardFocus += (_, _) => addressPill.BorderBrush = UI.T(M3Role.Primary);
        addressBox.LostKeyboardFocus += (_, _) => addressPill.BorderBrush = Brushes.Transparent;
        addressBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                SubmitAddress(addressBox.Text);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                EndEdit();
                list.Focus();
                e.Handled = true;
            }
        };
        var pill =
            addressPill = new Border
            {
                Height = Metrics.FieldHeight,
                CornerRadius = new CornerRadius(20),
                Background = GlassSurface.Field,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, Metrics.Gap, 0),
                Cursor = Cursors.IBeam,
                ClipToBounds = true,
                SnapsToDevicePixels = true
            };
        var inner = new Grid();
        inner.Children.Add(crumbScroll);
        inner.Children.Add(addressBox);
        pill.Child = inner;
        crumbScroll.Focusable = false;
        // Un simple clic hors des segments (ou sur le segment du dossier courant) passe la barre en saisie : on peut coller un chemin.
        pill.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (addressBox.IsVisible)
                return;
            var button = FindAncestor<Button>(e.OriginalSource as DependencyObject, pill);
            if (button == null || button == currentCrumb)
            {
                BeginEdit();
                e.Handled = true;
            }
        };
        Grid.SetColumn(pill, 1);
        grid.Children.Add(nav);
        grid.Children.Add(pill);
        grid.Children.Add(right);
        return grid;
    }

    static T? FindAncestor<T>(DependencyObject? node, DependencyObject stop) where T : DependencyObject
    {
        while (node != null && node != stop)
        {
            if (node is T hit)
                return hit;
            node = node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }
        return null;
    }

    Button NavButton(string glyph, string tip, Action action)
    {
        var b = UI.Flat(UI.Glyph(glyph, 15), 38, new CornerRadius(19));
        b.Margin = new Thickness(0, 0, 2, 0);
        b.ToolTip = tip;
        b.IsEnabled = false;
        b.Opacity = .38;
        Accessible(b, tip);
        b.Click += (_, _) => action();
        return b;
    }

    // Nom lu par les lecteurs d'écran et anneau de focus clavier des boutons à icône.
    static void Accessible(Button b, string name)
    {
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "FocusRing");
    }

    // Commandes partagées au-dessus, volet(s) au-dessous. Un seul volet : une carte unique. Deux volets : MainWindow.Dual.cs.
    FrameworkElement MainCard()
    {
        var card = new Grid();
        card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        card.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        commandCard = new Border { Child = CommandBar(), CornerRadius = new CornerRadius(Metrics.PanelRadius) };
        PaneGrid();
        Grid.SetRow(panesHost, 1);
        card.Children.Add(commandCard);
        card.Children.Add(panesHost);
        BuildPane(panes[0]);
        toastText = UI.Text("", M3.FontSmall, UI.T(M3Role.OnSecondaryContainer));
        toast = new Border
        {
            Child = toastText,
            Background = UI.T(M3Role.SecondaryContainer),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(M3.Sp3, 6, M3.Sp3, 6),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = ToastMargin,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        Grid.SetRowSpan(toast, 2);
        card.Children.Add(toast);
        mainCard = new Border { Child = card, CornerRadius = new CornerRadius(Metrics.PanelRadius), ClipToBounds = true };
        PaintPanes();
        return mainCard;
    }

    static ControlTemplate AddressTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(20));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        var host = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
        host.SetValue(Control.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        host.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(host);
        return new ControlTemplate(typeof(TextBox)) { VisualTree = border };
    }

    static Button Caption(string glyph, Action action)
    {
        var b = UI.Flat(UI.Glyph(glyph, 11), 34, new CornerRadius(17));
        b.Width = 42;
        b.Click += (_, _) => action();
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        return b;
    }

    // DWM : mode sombre immersif selon la palette (20), coins arrondis (33=2), fond Mica (38=2) sauf effets réduits.
    internal void RepaintChrome() => ApplyDwm();     // après un changement de palette à chaud (attribut de barre de titre sombre/clair)

    void ApplyDwm()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
            return;
        var source = HwndSource.FromHwnd(hwnd);
        int dark = Theme.Current.IsDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
        int corner = 2;
        DwmSetWindowAttribute(hwnd, 33, ref corner, 4);
        if (GlassBackdrop.IsActive)
            return;                     // le verre gère lui-même le fond de la fenêtre
        if (source?.CompositionTarget != null)
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
        int backdrop = reduced ? 1 : 2;
        DwmSetWindowAttribute(hwnd, 38, ref backdrop, 4);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Thumbs.Dpi = newDpi.DpiScaleX;
    }
}
