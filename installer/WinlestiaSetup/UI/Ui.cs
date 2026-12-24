using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WinlestiaSetup;

static class Ui
{
    public static TextBlock Tx(string s, double size = 14, string brush = "TextBrush", FontWeight? w = null, bool wrap = true)
    {
        var t = new TextBlock { Text = s, FontSize = size, FontWeight = w ?? FontWeights.Normal, TextWrapping = wrap ? TextWrapping.Wrap
            : TextWrapping.NoWrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    public static Border Card(UIElement child, double radius = 12, Thickness? pad = null, string bg = "CardBrush")
    {
        var b = new Border { Child = child, CornerRadius = new CornerRadius(radius), Padding = pad ?? new Thickness(16, 12, 16, 12) };
        b.SetResourceReference(Border.BackgroundProperty, bg);
        return b;
    }

    public static TextBlock Icon(string glyph, double size = 16, string brush = "AccentBrush")
    {
        var t = new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    public static Style Style(string key) => (Style)Application.Current.FindResource(key);

    public static Button Button(string text, string style, Action click)
    {
        var b = new Button { Style = Style(style), Content = text };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    // Titre de section dans une page.
    public static TextBlock Heading(string s, double top = 14)
    {
        var t = Tx(s, 13, "TextDimBrush", FontWeights.SemiBold);
        t.Margin = new Thickness(0, top, 0, 8);
        return t;
    }

    public static StackPanel Title(string title, string? sub = null)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        var h = Tx(title, 26, "TextBrush", FontWeights.SemiBold);
        AutomationProperties.SetHeadingLevel(h, AutomationHeadingLevel.Level1);
        p.Children.Add(h);
        if (sub != null) { var s = Tx(sub, 14, "TextDimBrush"); s.Margin = new Thickness(0, 6, 0, 0); p.Children.Add(s); }
        return p;
    }

    public static FrameworkElement Bullet(string glyph, string text, double size = 13.5)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var i = Icon(glyph, 14); i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(0, 3, 0, 0);
        var t = Tx(text, size); Grid.SetColumn(t, 1);
        g.Children.Add(i); g.Children.Add(t);
        return g;
    }

    // Ligne d'option : texte à gauche, interrupteur à droite.
    public static Border Toggle(string glyph, string title, string desc, bool on, Action<bool> changed)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var s = new StackPanel { Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(Tx(title, 14, "TextBrush", FontWeights.SemiBold));
        s.Children.Add(Tx(desc, 12, "TextDimBrush"));
        var sw = new CheckBox { Style = Style("SwitchStyle"), IsChecked = on, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(sw, title); AutomationProperties.SetHelpText(sw, desc);
        // Checked/Unchecked et non Click : un lecteur d'écran bascule sans cliquer.
        sw.Checked += (_, _) => changed(true); sw.Unchecked += (_, _) => changed(false);
        var icon = Icon(glyph, 16); Grid.SetColumn(s, 1); Grid.SetColumn(sw, 2);
        g.Children.Add(icon); g.Children.Add(s); g.Children.Add(sw);
        var card = Card(g, 8, new Thickness(14, 8, 14, 9)); card.Margin = new Thickness(0, 0, 0, 6);
        return card;
    }

    // Choix unique en pastilles, parcouru au clavier.
    public static WrapPanel Chips(string group, IEnumerable<(string Id, string Label)> items, string current, Action<string> chosen)
    {
        var p = new WrapPanel();
        foreach (var (id, label) in items)
        {
            var r = new RadioButton { Style = Style("OptionStyle"), GroupName = group, IsChecked = id == current,
                Content = Tx(label, 13.5, "TextBrush", null, false), Margin = new Thickness(0, 0, 8, 8), Tag = id };
            AutomationProperties.SetName(r, label);
            r.Checked += (_, _) => chosen(id);
            p.Children.Add(r);
        }
        return p;
    }

    public const string DiscordUrl = "https://discord.gg/5jXv7NRj3Q";

    public static void Open(string target)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write("Could not open " + target + ": " + e.Message); }
    }
}
