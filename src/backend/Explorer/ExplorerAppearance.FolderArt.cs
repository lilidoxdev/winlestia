// ExplorerAppearance.FolderArt : LE dessin des dossiers et le choix « notre icône ou celle du shell ». Fichier lié dans
// Winlestia.Files : l'application et les folder-current.ico du moteur sont ainsi strictement identiques.
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PanneauxGlass;

internal enum FolderKind
{
    Normal, Desktop, Document, Download, Picture, Music, Video, Archive
}

internal static class FolderArt
{
    // À incrémenter quand le dessin change : le moteur redessine alors ses .ico.
    internal const int Version = 1;

    internal readonly record struct Colours(Color Top, Color Face, Color Bottom, Color Back, Color Paper, Color Glyph);

    // ---- couleurs ----------------------------------------------------------------------------------------------
    // Teinte de l'accent, saturation et contraste garantis. Les références sont des fonds types (et non le fond exact) pour que
    // l'application et le shell calculent la même chose.
    internal static Colours Palette(Color accent, bool dark)
    {
        ToHsl(accent, out double h, out double s, out double l);
        if (s < .05 || l > .97 || l < .03)
            h = 214;
        s = Math.Clamp(s, .56, .76);
        Color reference = dark ? Color.FromRgb(0x2e, 0x2e, 0x32) : Color.FromRgb(0xf6, 0xf6, 0xf8);
        double want = dark ? 3.6 : 2.3;
        double light = dark ? .66 : .58;
        Color face = FromHsl(h, s, light);
        for (int i = 0; i < 40 && Contrast(face, reference) < want; i++)
        {
            light += dark ? .01 : -.01;
            face = FromHsl(h, s, light);
        }
        Color deep = FromHsl(h, s, .12);
        Color pale = FromHsl(h, .6, .97);
        // Pictogramme discret : juste assez de la teinte opposée pour rester lisible.
        Color ink = Contrast(face, deep) >= Contrast(face, pale) ? deep : pale;
        double mix = .6;
        while (mix < 1 && Contrast(face, Blend(face, ink, mix)) < 2.4)
            mix = Math.Min(1, mix + .04);
        Color glyph = Blend(face, ink, mix);
        return new(FromHsl(h, s, Math.Min(light + .08, .86)), face, FromHsl(h, s, light - .06),
            FromHsl(h, s - .08, light - (dark ? .18 : .13)), FromHsl(h, .45, .95), glyph);
    }

    internal static double Contrast(Color a, Color b)
    {
        static double Lin(byte v)
        {
            double c = v / 255.0;
            return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
        }
        static double Lum(Color c) => .2126 * Lin(c.R) + .7152 * Lin(c.G) + .0722 * Lin(c.B);
        double x = Lum(a), y = Lum(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    static Color Blend(Color a, Color b, double t) => Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    internal static void ToHsl(Color c, out double h, out double s, out double l)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        l = (max + min) / 2;
        s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
        h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d + 6) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
    }

    static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h < 60 ? (c, x, 0.0) : h < 120 ? (x, c, 0.0) : h < 180 ? (0.0, c, x) : h < 240 ? (0.0, x, c)
            : h < 300 ? (x, 0.0, c) : (c, 0.0, x);
        static byte B(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return Color.FromRgb(B(r + m), B(g + m), B(b + m));
    }

    // ---- dessin (grille 256) -----------------------------------------------------------------------------------
    // Image figée de px × px. Utilisable depuis n'importe quel thread STA.
    internal static BitmapSource Render(int px, FolderKind kind, Color accent, bool dark)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            Draw(dc, px, kind, Palette(accent, dark));
        var bitmap = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    static void Draw(DrawingContext dc, int px, FolderKind kind, Colours c)
    {
        double u = px / 256.0;
        bool small = px <= 24, rich = px >= 40;
        // Bords alignés sur la grille de pixels aux petites tailles : sinon le 16 px est flou.
        double S(double v) => px <= 48 ? Math.Round(v * u) : v * u;
        Point P(double x, double y) => new(S(x), S(y));
        double left = S(16), right = S(240), bottom = S(small ? 224 : 222), top = S(small ? 32 : 34);
        double shoulder = S(small ? 64 : 62), front = S(small ? 96 : 92), r = Math.Max(1.5, 20 * u);
        Brush Solid(Color colour, byte alpha = 255) => new SolidColorBrush(Color.FromArgb(alpha, colour.R, colour.G, colour.B));
        Brush Vertical(Color from, Color to) => new LinearGradientBrush(from, to, 90);

        if (rich)
        {
            dc.DrawRoundedRectangle(Solid(Colors.Black, 16), null, new Rect(left + 2 * u, front + 14 * u, right - left - 4 * u,
                bottom - front - 6 * u), r, r);
            dc.DrawRoundedRectangle(Solid(Colors.Black, 30), null, new Rect(left + u, front + 6 * u, right - left - 2 * u,
                bottom - front - 3 * u), r, r);
        }

        var back = new StreamGeometry();
        using (var g = back.Open())
        {
            g.BeginFigure(new Point(left, top + r), true, true);
            g.QuadraticBezierTo(new Point(left, top), new Point(left + r, top), true, true);
            g.LineTo(P(98, small ? 32 : 34), true, true);
            g.BezierTo(P(114, small ? 32 : 34), P(118, small ? 64 : 62), P(136, small ? 64 : 62), true, true);
            g.LineTo(new Point(right - r, shoulder), true, true);
            g.QuadraticBezierTo(new Point(right, shoulder), new Point(right, shoulder + r), true, true);
            g.LineTo(new Point(right, bottom - r), true, true);
            g.QuadraticBezierTo(new Point(right, bottom), new Point(right - r, bottom), true, true);
            g.LineTo(new Point(left + r, bottom), true, true);
            g.QuadraticBezierTo(new Point(left, bottom), new Point(left, bottom - r), true, true);
        }
        back.Freeze();
        dc.DrawGeometry(Vertical(c.Back, Blend(c.Back, c.Bottom, .25)), null, back);

        // Une feuille qui dépasse : de la profondeur dès que la place le permet.
        if (rich)
        {
            dc.DrawRoundedRectangle(Solid(c.Paper), null, new Rect(S(32), S(76), S(224) - S(32), S(120) - S(76)), 10 * u, 10 * u);
            dc.DrawRectangle(Solid(Colors.Black, 24), null, new Rect(left, front - 4 * u, right - left, 6 * u));
        }

        var face = new Rect(left, front, right - left, bottom - front);
        var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(.25, 1) };
        fill.GradientStops.Add(new GradientStop(c.Top, 0));
        fill.GradientStops.Add(new GradientStop(c.Face, .45));
        fill.GradientStops.Add(new GradientStop(c.Bottom, 1));
        dc.DrawRoundedRectangle(fill, null, face, r, r);

        // Liseré clair : plus vif en haut, presque éteint en bas.
        if (px >= 24)
        {
            double w = Math.Max(1, 2.2 * u);
            var edge = new LinearGradientBrush(Color.FromArgb(165, 255, 255, 255), Color.FromArgb(28, 255, 255, 255), 90);
            dc.DrawRoundedRectangle(null, new Pen(edge, w),
                new Rect(face.X + w / 2, face.Y + w / 2, face.Width - w, face.Height - w), r - w / 2, r - w / 2);
        }
        else
            dc.DrawRectangle(Solid(Colors.White, 90), null, new Rect(face.X + 1, face.Y, face.Width - 2, 1));

        if (kind == FolderKind.Normal || px <= 20)
            return;
        if (kind == FolderKind.Archive)
        {
            Zipper(dc, u, front, bottom, Solid(c.Glyph), Solid(c.Face));
            return;
        }
        double scale = px <= 32 ? 1.45 : px <= 48 ? 1.3 : 1.12;
        double cx = 128 * u, cy = (front + bottom) / 2;
        dc.PushTransform(new MatrixTransform(u * scale, 0, 0, u * scale, cx, cy));
        Pictogram(dc, kind, Solid(c.Glyph), Solid(c.Face));
        dc.Pop();
    }

    // Fermeture éclair : dents alternées depuis le haut de la face, puis la tirette.
    static void Zipper(DrawingContext dc, double u, double front, double bottom, Brush ink, Brush hole)
    {
        double step = (bottom - front) / 13, centre = 128 * u;
        for (int i = 0; i < 7; i++)
            dc.DrawRectangle(ink, null, new Rect(centre - (i % 2 == 0 ? 16 * u : 0), front + i * step, 16 * u, step));
        var pull = new Rect(centre - 18 * u, front + 7 * step, 36 * u, 4.5 * step);
        dc.DrawRoundedRectangle(ink, null, pull, 10 * u, 10 * u);
        dc.DrawRoundedRectangle(hole, null, new Rect(centre - 7 * u, pull.Y + 2.2 * step, 14 * u, 1.5 * step), 4 * u, 4 * u);
    }

    // Formes pleines, centrées sur (0,0), dans un carré d'environ 64 unités.
    static void Pictogram(DrawingContext dc, FolderKind kind, Brush ink, Brush hole)
    {
        void Box(double x, double y, double w, double h, double radius) =>
            dc.DrawRoundedRectangle(ink, null, new Rect(x, y, w, h), radius, radius);
        void Shape(params Point[] points)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(points[0], true, true);
                g.PolyLineTo(new List<Point>(points[1..]), true, true);
            }
            dc.DrawGeometry(ink, new Pen(ink, 4) { LineJoin = PenLineJoin.Round }, geometry);
        }
        switch (kind)
        {
            case FolderKind.Desktop:
                Box(-31, -27, 62, 42, 7);
                Box(-6, 14, 12, 12, 0);
                Box(-18, 22, 36, 8, 4);
                break;
            case FolderKind.Download:
                Box(-7, -31, 14, 32, 6);
                Shape(new(-21, -5), new(21, -5), new(0, 16));
                Box(-27, 23, 54, 9, 4.5);
                break;
            case FolderKind.Document:
                Shape(new(-21, -30), new(7, -30), new(22, -15), new(22, 30), new(-21, 30));
                foreach (double y in new[] { -6.0, 6, 18 })
                    dc.DrawRoundedRectangle(hole, null, new Rect(-13, y, y > 10 ? 18 : 26, 6), 2, 2);
                break;
            case FolderKind.Picture:
                Shape(new(-31, 25), new(-9, -10), new(4, 9), new(13, -1), new(31, 25));
                dc.DrawEllipse(ink, null, new Point(16, -20), 9, 9);
                break;
            case FolderKind.Music:
                dc.DrawEllipse(ink, null, new Point(-15, 20), 12, 10);
                dc.DrawEllipse(ink, null, new Point(20, 12), 12, 10);
                Box(-10, -22, 7, 42, 0);
                Box(25, -30, 7, 42, 0);
                Shape(new(-8, -23), new(30, -31), new(30, -20), new(-8, -12));
                break;
            case FolderKind.Video:
                var play = new StreamGeometry();
                using (var g = play.Open())
                {
                    g.BeginFigure(new Point(-15, -25), true, true);
                    g.LineTo(new Point(25, 0), true, true);
                    g.LineTo(new Point(-15, 25), true, true);
                }
                dc.DrawGeometry(ink, new Pen(ink, 10) { LineJoin = PenLineJoin.Round }, play);
                break;
        }
    }

    // ---- choix de l'icône --------------------------------------------------------------------------------------
    internal static FolderKind KindOf(string name) => name.ToLowerInvariant() switch
    {
        "desktop" => FolderKind.Desktop,
        "document" => FolderKind.Document,
        "download" => FolderKind.Download,
        "picture" => FolderKind.Picture,
        "music" => FolderKind.Music,
        "video" => FolderKind.Video,
        _ => FolderKind.Normal
    };

    // Icônes que Windows pose lui-même sur les dossiers personnels : ce ne sont pas des personnalisations.
    static readonly string[] WindowsDefaults =
    {
        "imageres.dll,-183", "imageres.dll,-112", "imageres.dll,-184", "imageres.dll,-113", "imageres.dll,-108",
        "imageres.dll,-189", "shell32.dll,-235", "shell32.dll,-236", "shell32.dll,-237", "shell32.dll,-238"
    };

    // ini = contenu du desktop.ini (null s'il n'y en a pas) ; known = variante d'un dossier personnel.
    // Renvoie le dossier à dessiner, ou null quand l'icône appartient à l'utilisateur ou à un logiciel (celle du shell).
    internal static FolderKind? Choose(string? ini, FolderKind? known = null, string? iconsDir = null)
    {
        FolderKind fallback = known ?? FolderKind.Normal;
        if (ini == null)
            return fallback;
        string? resource = null, file = null, index = null;
        bool special = false, section = false;
        foreach (string raw in ini.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                section = line.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            int eq = line.IndexOf('=');
            if (!section || eq <= 0)
                continue;
            string key = line[..eq].Trim().ToLowerInvariant(), value = line[(eq + 1)..].Trim();
            if (value.Length == 0)
                continue;
            if (key == "iconresource")
                resource = value;
            else if (key == "iconfile")
                file = value;
            else if (key == "iconindex")
                index = value;
            else if (key is "clsid" or "clsid2")
                special = true;
        }
        string? icon = resource ?? (file == null ? null : file + "," + (index ?? "0"));
        if (icon == null)
            return special ? null : fallback;
        icon = Environment.ExpandEnvironmentVariables(icon).Replace('/', '\\').Replace("\"", "");
        int comma = icon.LastIndexOf(',');
        string path = comma > 0 ? icon[..comma].Trim() : icon;
        bool ours = path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
            && (path.Contains(@"\Winlestia\Explorer\icons\", StringComparison.OrdinalIgnoreCase)
                || path.Contains(@"\Panneaux\Explorer\icons\", StringComparison.OrdinalIgnoreCase)
                || iconsDir != null && path.StartsWith(iconsDir + @"\", StringComparison.OrdinalIgnoreCase));
        if (ours)
        {
            // <type>-current.ico, ou l'ancien <hex>-<type>-v2.ico.
            string[] parts = Path.GetFileNameWithoutExtension(path).Split('-');
            var kind = KindOf(parts.Length == 3 ? parts[1] : parts[0]);
            return kind == FolderKind.Normal ? fallback : kind;
        }
        if (known != null && Array.Exists(WindowsDefaults, d => icon.EndsWith(d, StringComparison.OrdinalIgnoreCase)))
            return known;
        return null;
    }

    // Contenu d'un desktop.ini ; null s'il est absent, "" s'il est trop gros pour en être un.
    internal static string? ReadIni(string folder)
    {
        var info = new FileInfo(Path.Combine(folder, "desktop.ini"));
        return !info.Exists ? null : info.Length > 65536 ? "" : File.ReadAllText(info.FullName);
    }
}
