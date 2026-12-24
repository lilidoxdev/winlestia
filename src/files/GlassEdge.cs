// Épaisseur du verre : le bord de glass.frag (réfraction, lueur, liseré venu du haut-gauche, creux sombre), à fleur de la fenêtre.
// Quatre bandes et quatre coins de taille fixe, recalculés depuis la texture floutée quand la fenêtre bouge ou change de taille ; WPF les
// étire le long des côtés, où l'image ne varie presque pas. Rien ne tourne au repos.
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinlestiaFiles;

internal sealed class GlassEdge : FrameworkElement
{
    internal const double Radius = 8;     // coin arrondi de DWM (DIP)
    const int Along = 96;                 // échantillons le long d'un côté
    const double Quiet = .4;              // reflet restant quand la fenêtre est inactive

    // Fenêtre et écran en pixels physiques.
    internal readonly record struct Place(double X, double Y, int W, int H, double Scale, GlassBackdrop.Screen Screen, bool Focused);

    readonly WriteableBitmap?[] parts = new WriteableBitmap?[8];   // haut, bas, gauche, droite, puis coins HG, HD, BG, BD
    byte[][] buffers = Array.Empty<byte[]>();
    int depth, corner;
    (Place, GlassBackdrop.Texture, GlassBackdrop.Recipe, double, double, double) last;

    internal GlassEdge()
    {
        IsHitTestVisible = false;
        Focusable = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
    }

    internal void Bake(Place at, GlassBackdrop.Texture texture, GlassBackdrop.Recipe recipe, double bound, double bezel, double shift)
    {
        var asked = (at, texture, recipe, bound, bezel, shift);
        int d = (int)Math.Ceiling(bezel * at.Scale), k = d + (int)Math.Ceiling(Radius * at.Scale);
        if (at.W < 2 * k + 2 || at.H < 2 * k + 2 || asked == last)
            return;
        last = asked;
        if (d != depth || k != corner)
        {
            (depth, corner) = (d, k);
            buffers = new byte[8][];
            for (int i = 0; i < 8; i++)
            {
                var (w, h) = Size(i);
                buffers[i] = new byte[w * h * 4];
                parts[i] = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
            }
            InvalidateVisual();
        }
        Parallel.For(0, 8, i => Fill(i, at, texture, recipe, bound, bezel, shift));
        for (int i = 0; i < 8; i++)
        {
            var (w, h) = Size(i);
            parts[i]!.WritePixels(new Int32Rect(0, 0, w, h), buffers[i], w * 4, 0);
        }
    }

    (int, int) Size(int part) => part < 2 ? (Along, depth) : part < 4 ? (depth, Along) : (corner, corner);

    // Rectangle de la pièce dans la fenêtre, en pixels physiques.
    Rect Area(int part, double w, double h) => part switch
    {
        0 => new(corner, 0, w - 2 * corner, depth),
        1 => new(corner, h - depth, w - 2 * corner, depth),
        2 => new(0, corner, depth, h - 2 * corner),
        3 => new(w - depth, corner, depth, h - 2 * corner),
        4 => new(0, 0, corner, corner),
        5 => new(w - corner, 0, corner, corner),
        6 => new(0, h - corner, corner, corner),
        _ => new(w - corner, h - corner, corner, corner)
    };

    void Fill(int part, Place at, GlassBackdrop.Texture texture, GlassBackdrop.Recipe recipe, double bound, double bezel, double shift)
    {
        var (cols, rows) = Size(part);
        var area = Area(part, at.W, at.H);
        var target = buffers[part];
        int o = 0;
        for (int row = 0; row < rows; row++)
            for (int col = 0; col < cols; col++, o += 4)
            {
                double x = (area.X + (col + .5) / cols * area.Width) / at.Scale, y = (area.Y + (row + .5) / rows * area.Height) / at.Scale;
                var (r, g, b, a) = Pixel(x, y, at, texture, recipe, bound, bezel, shift);
                target[o] = (byte)(b * a * 255 + .5);
                target[o + 1] = (byte)(g * a * 255 + .5);
                target[o + 2] = (byte)(r * a * 255 + .5);
                target[o + 3] = (byte)(a * 255 + .5);
            }
    }

    // Position (x, y) en DIP depuis le coin de la fenêtre.
    static (double, double, double, double) Pixel(double x, double y, Place at, GlassBackdrop.Texture texture,
        GlassBackdrop.Recipe recipe, double bound, double bezel, double shift)
    {
        double w = at.W / at.Scale, h = at.H / at.Scale;
        double left = Near(x, bezel), right = Near(w - x, bezel), top = Near(y, bezel), bottom = Near(h - y, bezel);
        double t = Math.Min(1, Math.Pow(Fourth(left) + Fourth(right) + Fourth(top) + Fourth(bottom), .25));
        if (t <= 0)
            return default;
        // Normale adoucie : la biseautée d'un petit rayon dessinerait une diagonale dans le coin.
        double nx = Cube(right) - Cube(left), ny = Cube(bottom) - Cube(top), length = Math.Max(Math.Sqrt(nx * nx + ny * ny), 1e-6);
        nx /= length;
        ny /= length;
        double pull = shift * t * t, glow = at.Focused ? recipe.Glow : recipe.Glow * Quiet;
        var (b0, b1, b2) = texture.Sample((at.X + (x - nx * pull) * at.Scale - at.Screen.X) / at.Screen.W,
            (at.Y + (y - ny * pull) * at.Scale - at.Screen.Y) / at.Screen.H);
        var (r, g, b) = GlassBackdrop.Shade(b0, b1, b2, recipe, bound, t, glow);

        double inner = Inner(x, y, w, h);
        double line = Math.Clamp(recipe.Rim * (at.Focused ? 1 : Quiet) * RimAlpha(nx, ny, inner), 0, 1);
        r += (recipe.RimColor.R / 255.0 - r) * line;
        g += (recipe.RimColor.G / 255.0 - g) * line;
        b += (recipe.RimColor.B / 255.0 - b) * line;
        double dark = 1 - recipe.Rim * (recipe.Light ? .14 * Math.Clamp(1.2 - inner, 0, 1)
            : .16 * GlassBackdrop.Smooth(2, 4, inner) * (1 - GlassBackdrop.Smooth(5, 9, inner)));
        // Raccord avec le fond de la fenêtre, déjà identique à cet endroit.
        return (r * dark, g * dark, b * dark, GlassBackdrop.Smooth(0, .15, t));
    }

    static double Near(double distance, double bezel) => Math.Clamp(1 - distance / bezel, 0, 1);
    static double Cube(double v) => v * v * v;
    static double Fourth(double v) => v * v * v * v;

    // Distance au contour arrondi, vers l'intérieur.
    internal static double Inner(double x, double y, double w, double h)
    {
        double dx = Math.Min(x, w - x), dy = Math.Min(y, h - y);
        return Math.Max(0, dx < Radius && dy < Radius
            ? Radius - Math.Sqrt((Radius - dx) * (Radius - dx) + (Radius - dy) * (Radius - dy)) : Math.Min(dx, dy));
    }

    // Opacité du liseré à `inner` px du bord, normale sortante (nx, ny).
    internal static double RimAlpha(double nx, double ny, double inner)
    {
        double k = -.41036 * nx - .91192 * ny;   // normalize(-0.45, -1)
        double facing = .16 + .84 * Math.Pow(Math.Max(k, 0), 1.5) + .45 * Math.Pow(Math.Max(-k, 0), 2);
        return Math.Clamp(facing * (Math.Clamp(2.2 - inner, 0, 1) + .32 * Math.Exp(-inner / 5)), 0, 1);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX, w = Math.Round(ActualWidth * scale), h = Math.Round(ActualHeight * scale);
        if (parts[0] == null || w < 2 * corner + 2 || h < 2 * corner + 2)
            return;
        for (int i = 0; i < 8; i++)
        {
            var area = Area(i, w, h);
            dc.DrawImage(parts[i], new Rect(area.X / scale, area.Y / scale, area.Width / scale, area.Height / scale));
        }
    }
}
