using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinlestiaSetup;

// Verre de la V2 sans DWM ni shell : le fond d'écran est flouté et teinté une fois par réglage, sa luminance bornée pour que le texte
// reste lisible, puis peint à sa place réelle sous la fenêtre. Rien ne tourne au repos.
internal static class Glass
{
    const int Width_ = 480;
    static string? source;
    static byte[] raw = Array.Empty<byte>();
    static int w, h;
    static readonly Dictionary<(bool, string), BitmapSource> cache = new();

    public static BitmapSource? Wallpaper { get; private set; }

    public static void Load(string? path)
    {
        if (path == source && Wallpaper != null) return;
        source = path; Wallpaper = null; cache.Clear(); raw = Array.Empty<byte>(); w = h = 0;
        if (path == null || !File.Exists(path)) return;
        try
        {
            Wallpaper = Theme.Load(path, 1280);
            var fc = new FormatConvertedBitmap(Theme.Load(path, Width_), PixelFormats.Bgra32, null, 0);
            w = fc.PixelWidth; h = fc.PixelHeight; raw = new byte[w * h * 4]; fc.CopyPixels(raw, w * 4, 0);
        }
        catch (Exception) { Wallpaper = null; raw = Array.Empty<byte>(); }
    }

    // (flou en pixels de la texture, part de teinte, saturation, part du primaire dans la teinte)
    static (int Blur, double Alpha, double Saturation, double Deep) Recipe(bool dark, string style) => style switch
    {
        "clair" => (3, dark ? .22 : .30, 1.6, 0),
        "profond" => (8, dark ? .50 : .50, 1.8, dark ? .28 : .35),
        _ => (14, dark ? .55 : .80, 1.2, dark ? .10 : .06),
    };

    // null : pas de verre (style actuel, contraste élevé, fond illisible) ; la surface pleine prend le relais.
    public static BitmapSource? Backdrop(bool dark, string style)
    {
        if (style == "actuel" || Theme.HighContrast || raw.Length == 0) return null;
        if (cache.TryGetValue((dark, style), out var done)) return done;
        var r = Recipe(dark, style);
        var px = (byte[])raw.Clone();
        for (int i = 0; i < 3; i++) Box(px, r.Blur);
        var t = Theme.Make(dark);
        var deep = Theme.Hsl(Theme.Hue, Theme.Sat, dark ? .30 : .72);
        double tr = t.Veil.R + (deep.R - t.Veil.R) * r.Deep, tg = t.Veil.G + (deep.G - t.Veil.G) * r.Deep,
            tb = t.Veil.B + (deep.B - t.Veil.B) * r.Deep;
        double bound = Theme.GlassBound(dark);
        for (int i = 0; i < px.Length; i += 4)
        {
            double b = px[i], g = px[i + 1], rr = px[i + 2], y = .2126 * rr + .7152 * g + .0722 * b;
            rr = Math.Clamp(y + (rr - y) * r.Saturation, 0, 255); g = Math.Clamp(y + (g - y) * r.Saturation, 0, 255);
            b = Math.Clamp(y + (b - y) * r.Saturation, 0, 255);
            rr += (tr - rr) * r.Alpha; g += (tg - g) * r.Alpha; b += (tb - b) * r.Alpha;
            double lr = Lin(rr), lg = Lin(g), lb = Lin(b), lum = .2126 * lr + .7152 * lg + .0722 * lb;
            if (dark && lum > bound) { double k = bound / lum; lr *= k; lg *= k; lb *= k; }
            else if (!dark && lum < bound) { double k = (1 - bound) / Math.Max(1 - lum, 1e-5);
                lr = 1 - (1 - lr) * k; lg = 1 - (1 - lg) * k; lb = 1 - (1 - lb) * k; }
            // Arrondi vers le côté sûr de la borne.
            px[i] = Byte(lb, dark); px[i + 1] = Byte(lg, dark); px[i + 2] = Byte(lr, dark); px[i + 3] = 255;
        }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return cache[(dark, style)] = bmp;
    }

    static double Lin(double v) { var c = v / 255; return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
    static byte Byte(double lin, bool down)
    {
        double s = 255 * (lin <= .0031308 ? lin * 12.92 : 1.055 * Math.Pow(lin, 1 / 2.4) - .055);
        return (byte)Math.Clamp(down ? Math.Floor(s) : Math.Ceiling(s), 0, 255);
    }

    // Flou en boîte séparable (trois passes donnent presque une gaussienne).
    static void Box(byte[] px, int radius)
    {
        var tmp = new byte[px.Length];
        Pass(px, tmp, w, h, 4, w * 4, radius);
        Pass(tmp, px, h, w, w * 4, 4, radius);
    }

    static void Pass(byte[] from, byte[] to, int length, int lines, int step, int stride, int r)
    {
        for (int line = 0; line < lines; line++)
            for (int c = 0; c < 4; c++)
            {
                int o = line * stride + c, sum = 0, n = 2 * r + 1;
                for (int k = -r; k <= r; k++) sum += from[o + Math.Clamp(k, 0, length - 1) * step];
                for (int x = 0; x < length; x++)
                {
                    to[o + x * step] = (byte)(sum / n);
                    sum += from[o + Math.Min(x + r + 1, length - 1) * step] - from[o + Math.Max(x - r, 0) * step];
                }
            }
    }
}
