using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinlestiaSetup;

// Couleurs de l'installateur : une seule teinte, tirée du fond d'écran, déclinée en clair et en sombre. Toutes les encres sont vérifiées
// à 4,5:1 contre la pire surface posée sous elles. Contraste élevé : couleurs système, sans verre.
internal sealed record Tokens(bool Dark, Color Text, Color TextDim, Color Accent, Color OnAccent, Color Surface, Color Card,
    Color CardHover, Color Outline, Color AccentSoft, Color Shine, Color Veil);

internal static class Theme
{
    public static bool Dark = true;
    public static string Style = "givre";
    public static double Hue = 212, Sat = 0.55;
    public static bool HighContrast => SystemParameters.HighContrast;
    public static event Action? Changed;
    public static Tokens Current { get; private set; } = Make(true);

    public static void UseWallpaper(string? path)
    {
        Hue = 212; Sat = 0.55;
        if (path == null || !File.Exists(path)) return;
        try
        {
            var bi = Load(path, 48);
            var fc = new FormatConvertedBitmap(bi, PixelFormats.Bgra32, null, 0);
            int w = fc.PixelWidth, h = fc.PixelHeight; var px = new byte[w * h * 4]; fc.CopyPixels(px, w * 4, 0);
            double sx = 0, sy = 0, sw = 0, ss = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0, mx = Math.Max(r, Math.Max(g, b)),
                    d = mx - Math.Min(r, Math.Min(g, b));
                if (d < 0.02) continue;
                double hue = mx == r ? 60 * (((g - b) / d + 6) % 6) : mx == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
                double s = d / mx, wt = s * mx;
                sx += Math.Cos(hue * Math.PI / 180) * wt; sy += Math.Sin(hue * Math.PI / 180) * wt; sw += wt; ss += s * wt;
            }
            if (sw < 1e-3) return;
            Hue = (Math.Atan2(sy, sx) * 180 / Math.PI + 360) % 360; Sat = Math.Clamp(ss / sw, 0.4, 0.75);
        }
        catch (Exception) { }
    }

    public static BitmapImage Load(string path, int width)
    {
        var bi = new BitmapImage();
        bi.BeginInit(); bi.UriSource = new Uri(path); bi.DecodePixelWidth = width; bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.EndInit(); bi.Freeze();
        return bi;
    }

    // Lecture seule du réglage de couleur des applications de Windows.
    public static bool SystemPrefersDark()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception) { return false; }
    }

    public static Color Hsl(double h, double s, double l, byte a = 255)
    {
        h = ((h % 360) + 360) % 360; double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h < 60 ? (c, x, 0.0) : h < 120 ? (x, c, 0.0) : h < 180 ? (0.0, c, x) : h < 240 ? (0.0, x, c)
            : h < 300 ? (x, 0.0, c) : (c, 0.0, x);
        return Color.FromArgb(a, (byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    static double Lin(byte v) { var c = v / 255.0; return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
    public static double Luminance(Color c) => .2126 * Lin(c.R) + .7152 * Lin(c.G) + .0722 * Lin(c.B);
    public static double Contrast(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    public static Color Over(Color top, Color under)
    {
        double a = top.A / 255.0;
        byte M(byte t, byte u) => (byte)Math.Round(t * a + u * (1 - a));
        return Color.FromRgb(M(top.R, under.R), M(top.G, under.G), M(top.B, under.B));
    }

    // Borne de luminance du verre : en sombre le fond ne la dépasse pas, en clair il ne descend pas dessous.
    public static double GlassBound(bool dark) => dark ? .030 : .66;

    public static Tokens Make(bool dark)
    {
        double s = Sat, h = Hue;
        var surface = dark ? Hsl(h, s * .40, .10) : Hsl(h, s * .50, .95);
        var card = dark ? Hsl(h, .25, .80, 0x14) : Hsl(h, .30, .99, 0x8C);
        var hover = dark ? Hsl(h, .30, .80, 0x24) : Hsl(h, .45, .99, 0xD0);
        // Pire fond sous du texte : le verre à sa borne, plus le voile de carte (le plus défavorable des deux).
        double bound = GlassBound(dark);
        byte g = (byte)Math.Round(255 * (bound <= .0031308 ? bound * 12.92 : 1.055 * Math.Pow(bound, 1 / 2.4) - .055));
        var glass = Color.FromRgb(g, g, g);
        var worst = dark ? Over(hover, Over(card, glass)) : glass;

        Color Readable(double hue, double sat, double l)
        {
            var c = Hsl(hue, sat, l);
            for (int i = 0; i < 60 && (Contrast(c, worst) < 4.6 || Contrast(c, surface) < 4.6); i++)
            {
                l = Math.Clamp(l + (dark ? .01 : -.01), 0, 1);
                c = Hsl(hue, sat, l);
            }
            return c;
        }

        var accent = Readable(h, Math.Min(.85, s + .2), dark ? .76 : .32);
        var onAccent = dark ? Hsl(h, s, .10) : Colors.White;
        return new Tokens(dark,
            Text: Readable(h, .22, dark ? .95 : .10),
            TextDim: Readable(h, .14, dark ? .78 : .30),
            Accent: accent, OnAccent: onAccent, Surface: surface, Card: card, CardHover: hover,
            Outline: dark ? Hsl(h, .22, .70, 0x66) : Hsl(h, .25, .35, 0x66),
            AccentSoft: Color.FromArgb(dark ? (byte)0x2E : (byte)0x22, accent.R, accent.G, accent.B),
            Shine: dark ? Hsl(h, .50, .88) : Colors.White,
            Veil: dark ? Hsl(h, s * .45, .09) : Hsl(h, s * .60, .94));
    }

    static Tokens System_()
    {
        Color C(Color c) => Color.FromRgb(c.R, c.G, c.B);
        Color bg = C(SystemColors.WindowColor), fg = C(SystemColors.WindowTextColor), hi = C(SystemColors.HighlightColor);
        return new Tokens(Luminance(bg) < .5, fg, fg, hi, C(SystemColors.HighlightTextColor), bg, bg, bg, fg, bg, fg, bg);
    }

    public static void Apply(ResourceDictionary r, bool dark, string style)
    {
        Dark = dark; Style = style;
        var t = HighContrast ? System_() : Make(dark);
        Current = t;
        void S(string k, Color c) { var b = new SolidColorBrush(c); b.Freeze(); r[k] = b; }
        S("AccentBrush", t.Accent); S("OnAccentBrush", t.OnAccent); S("SurfaceBrush", t.Surface); S("CardBrush", t.Card);
        S("CardHoverBrush", t.CardHover); S("TextBrush", t.Text); S("TextDimBrush", t.TextDim); S("OutlineBrush", t.Outline);
        S("AccentSoftBrush", t.AccentSoft);
        var edge = new LinearGradientBrush { StartPoint = new Point(.15, 0), EndPoint = new Point(.55, 1) };
        var shine = t.Shine;
        edge.GradientStops.Add(new GradientStop(Color.FromArgb(HighContrast ? (byte)255 : dark ? (byte)0x80 : (byte)0xF0,
            shine.R, shine.G, shine.B), 0));
        edge.GradientStops.Add(new GradientStop(Color.FromArgb(HighContrast ? (byte)255 : (byte)0x20, shine.R, shine.G, shine.B), .55));
        edge.GradientStops.Add(new GradientStop(Color.FromArgb(HighContrast ? (byte)255 : (byte)0x50, shine.R, shine.G, shine.B), 1));
        edge.Freeze(); r["EdgeBrush"] = edge;
        Changed?.Invoke();
    }
}
