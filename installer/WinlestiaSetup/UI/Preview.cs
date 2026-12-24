using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WinlestiaSetup;

// Bureau miniature sur le vrai fond d'écran : mêmes verre, couleurs et choix que ceux qui seront appliqués. Immobile.
internal static class Preview
{
    public static FrameworkElement Desktop(double w, double h, InstallOptions o)
    {
        var c = new Canvas { Width = w, Height = h, Clip = new RectangleGeometry(new Rect(0, 0, w, h), 12, 12) };
        if (Glass.Wallpaper != null)
            c.Children.Add(new Image { Source = Glass.Wallpaper, Width = w, Height = h, Stretch = Stretch.UniformToFill });
        else c.Children.Add(Plain(w, h, "SurfaceBrush", 0));

        var back = Glass.Backdrop(Theme.Dark, Session.GlassApplies ? o.GlassStyle : "actuel");
        double u = w / 720;

        void Pane(double x, double y, double pw, double ph, double radius, UIElement? content = null)
        {
            var b = new Border { Width = pw, Height = ph, CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(1),
                Child = content };
            b.SetResourceReference(Border.BorderBrushProperty, "EdgeBrush");
            if (back != null)
                b.Background = new ImageBrush(back) { Viewbox = new Rect(x / w, y / h, pw / w, ph / h),
                    ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill };
            else b.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            Canvas.SetLeft(b, x); Canvas.SetTop(b, y); c.Children.Add(b);
        }

        // Panneau type du shell : c'est lui qui montre le style de verre.
        bool small = h < 220;
        var panel = new StackPanel { Margin = new Thickness(14, small ? 6 : 10, 14, small ? 6 : 10) };
        panel.Children.Add(Ui.Tx("Winlestia", 13, "TextBrush", FontWeights.SemiBold, false));
        panel.Children.Add(Ui.Tx("12:34", Math.Max(20, 30 * u), "TextBrush", FontWeights.SemiBold, false));
        // Qui ouvre les dossiers : Fichiers ou l'Explorateur.
        var folders = new StackPanel { Orientation = Orientation.Horizontal };
        var folder = Ui.Icon("\uE8B7", 12, o.FilesReplacesExplorer ? "AccentBrush" : "TextDimBrush");
        folder.Margin = new Thickness(0, 0, 6, 0); folders.Children.Add(folder);
        folders.Children.Add(Ui.Tx(Loc.T(o.FilesReplacesExplorer ? "preview.files" : "preview.explorer"), 11.5, "TextDimBrush",
            null, false));
        panel.Children.Add(folders);
        var bar = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 8, 0, 0), Width = 90,
            HorizontalAlignment = HorizontalAlignment.Left,
            Visibility = small ? Visibility.Collapsed : Visibility.Visible };
        bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush"); panel.Children.Add(bar);
        double pw = Math.Max(170, 240 * u), ph = small ? 82 : 116;
        Pane((w - pw) / 2, Math.Max(38, h * .3 - 24), pw, ph, 12, panel);

        double bottom = h - 8;
        if (!o.ReplaceTaskbar)
        {
            var strip = Plain(w, 24, "SurfaceBrush", 0); Canvas.SetTop(strip, h - 24); c.Children.Add(strip);
            for (int i = 0; i < 5; i++) c.Children.Add(Dot(w / 2 - 48 + i * 20, h - 18, 12, "TextDimBrush", 3));
            bottom = h - 30;
        }
        if (o.Dock)
        {
            string[] apps = { "\uE8B7", "\uE774", "\uE715", "\uE8D6", "\uEB9F", "\uE713" };
            double dw = apps.Length * 26 + 10, dx = (w - dw) / 2, dy = bottom - 34;
            Pane(dx, dy, dw, 34, 10);
            for (int i = 0; i < apps.Length; i++)
            {
                var app = Ui.Icon(apps[i], 17, i == 0 ? "AccentBrush" : "TextBrush");
                Canvas.SetLeft(app, dx + 10 + i * 26); Canvas.SetTop(app, dy + 8); c.Children.Add(app);
            }
        }
        void Rail(double x)
        {
            double ry = h / 2 - 48;
            Pane(x, ry, 26, 96, 10);
            for (int i = 0; i < 3; i++) c.Children.Add(Dot(x + 6, ry + 12 + i * 29, 14, i == 0 ? "AccentBrush" : "TextDimBrush", 7));
        }
        if (o.BookmarksRail) Rail(6);
        if (o.SocialRail) Rail(w - 32);
        if (o.Pill)
        {
            double x = (w - 84) / 2;
            Pane(x, 8, 84, 24, 12);
            c.Children.Add(Dot(x + 8, 13, 14, "AccentBrush", 7));
            c.Children.Add(Dot(x + 28, 18, 44, "TextDimBrush", 2, 4));
        }
        AutomationProperties.SetName(c, Loc.T("preview.name"));
        return c;
    }

    static Border Plain(double w, double h, string brush, double radius)
    {
        var b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(radius) };
        b.SetResourceReference(Border.BackgroundProperty, brush);
        return b;
    }

    static Border Dot(double x, double y, double w, string brush, double radius, double? h = null)
    {
        var b = Plain(w, h ?? w, brush, radius);
        Canvas.SetLeft(b, x); Canvas.SetTop(b, y);
        return b;
    }
}
