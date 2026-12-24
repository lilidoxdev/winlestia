// Verre de la V2 sous Winlestia Fichiers. Le frontend publie glass-shell.json (fond d'écran flouté par écran + recette résolue,
// bridge_glass.py) ; la recette de glass.frag est appliquée ici une fois, hors du thread UI, et l'image figée est peinte au fond de
// la fenêtre. Déplacer la fenêtre ne fait que décaler le pinceau. Fichier absent ou invalide, style « actuel », contraste élevé :
// apparence d'origine.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PanneauxGlass;

namespace WinlestiaFiles;

internal static class GlassBackdrop
{
    internal sealed record Recipe(bool Light, Color Tint, double Alpha, double Gain, double Saturation, double Lift, int Curve,
        double Bound, double Rim, Color RimColor, double Glow = 0, double HueA = 0, double HueB = 0);
    internal sealed record Screen(string Png, int X, int Y, int W, int H);
    internal sealed record Shell(string Style, Recipe Recipe, IReadOnlyList<Screen> Screens);

    // ------------------------------------------------------------------ logique pure

    // null : pas de verre (absent, invalide, à moitié écrit, style « actuel », aucun écran).
    internal static Shell? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var style = root.GetProperty("style").GetString();
            if (root.GetProperty("version").GetInt32() != 1 || style is not ("clair" or "givre" or "profond"))
                return null;
            var r = root.GetProperty("recipe");
            double N(string key) => r.GetProperty(key).GetDouble();
            Color C(string key) => (Color)ColorConverter.ConvertFromString(r.GetProperty(key).GetString()!);
            var recipe = new Recipe(r.GetProperty("light").GetBoolean(), C("tint"), N("alpha"), N("gain"), N("saturation"), N("lift"),
                (int)Math.Round(N("curve")), N("bound"), N("rim"), C("rimColor"),
                r.TryGetProperty("glow", out var glow) ? glow.GetDouble() : .12);
            // Teinte de la palette (OKLab) vers laquelle le verre calme le fond.
            var (_, hueA, hueB) = Lab(Linear(recipe.Tint.R / 255.0), Linear(recipe.Tint.G / 255.0), Linear(recipe.Tint.B / 255.0));
            double soft = Math.Min(1, (recipe.Light ? .008 : .018) / Math.Max(Math.Sqrt(hueA * hueA + hueB * hueB), 1e-6));
            recipe = recipe with
            {
                HueA = hueA * soft,
                HueB = hueB * soft
            };
            if (recipe.Light)
                recipe = recipe with
                {
                    RimColor = Bright(recipe.RimColor)
                };
            var screens = new List<Screen>();
            foreach (var s in root.GetProperty("screens").EnumerateArray())
            {
                var screen = new Screen(s.GetProperty("png").GetString()!, s.GetProperty("x").GetInt32(), s.GetProperty("y").GetInt32(),
                    s.GetProperty("w").GetInt32(), s.GetProperty("h").GetInt32());
                if (screen.W > 0 && screen.H > 0 && !string.IsNullOrEmpty(screen.Png))
                    screens.Add(screen);
            }
            return screens.Count == 0 ? null : new Shell(style, recipe, screens);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException
            or NotSupportedException or ArgumentNullException)
        {
            return null;
        }
    }

    // Écran qui recouvre le plus la fenêtre (pixels physiques) ; -1 : aucun (fenêtre réduite, écran sans texture).
    internal static int PickScreen(IReadOnlyList<Screen> screens, Rect window)
    {
        int best = -1;
        double area = 0;
        for (int i = 0; i < screens.Count; i++)
        {
            var s = screens[i];
            var hit = Rect.Intersect(window, new Rect(s.X, s.Y, s.W, s.H));
            if (!hit.IsEmpty && hit.Width * hit.Height > area)
                (best, area) = (i, hit.Width * hit.Height);
        }
        return best;
    }

    // Emplacement de l'écran entier dans le repère de la fenêtre (DIP) : c'est le Viewport du pinceau. Au-delà de l'écran, le pinceau
    // se répète en miroir, invisible sur une image floutée.
    internal static Rect ViewportFor(Screen s, Point client, double scale) =>
        new((s.X - client.X) / scale, (s.Y - client.Y) / scale, s.W / scale, s.H / scale);

    internal static double Luminance(Color c) => .2126 * Linear(c.R / 255.0) + .7152 * Linear(c.G / 255.0) + .0722 * Linear(c.B / 255.0);

    // Borne de luminance de la recette, resserrée sur l'encre réellement utilisée ici (4,5:1). null : cette encre ne peut pas être
    // lisible sur ce verre (palette claire et verre sombre, ou l'inverse).
    internal static double? BoundFor(Recipe r, Color ink)
    {
        const double ratio = 4.55;
        double l = Luminance(ink);
        if (r.Light)
        {
            double floor = Math.Max(r.Bound, ratio * (l + .05) - .05);
            return floor > .96 ? null : floor;
        }
        double cap = Math.Min(r.Bound, (l + .05) / ratio - .05);
        return cap < .008 ? null : cap;
    }

    // Borne resserrée pour que l'encre tienne aussi sur les voiles posés au-dessus du verre (GlassSurface.WorstVeil).
    internal static double UnderVeil(Recipe r, double bound, Color ink, Color veil, double alpha)
    {
        double l = Luminance(ink) + .05, over = Srgb(Luminance(veil));
        double limit = Srgb(Math.Clamp(r.Light ? 4.6 * l - .05 : l / 4.6 - .05, 0, 1));
        double glass = Linear(Math.Clamp((limit - alpha * over) / (1 - alpha), 0, 1));
        // La courbe de « profond » plafonne à cap / 1,16.
        return r.Light ? Math.Clamp(glass, bound, .96) : Math.Clamp(r.Curve < 0 ? glass * 1.16 : glass, .008, bound);
    }

    // « Profond » clair publie un liseré plus sombre que son verre (couleur principale) : sur un verre blanchi, un reflet reste clair.
    static Color Bright(Color c)
    {
        double k = Luminance(c) < .8 ? .88 : 0;
        byte Up(byte v) => (byte)Math.Round(v + (255 - v) * k);
        return Color.FromRgb(Up(c.R), Up(c.G), Up(c.B));
    }

    // Largeur du biseau et déviation du style (glassRecipe de Colours.qml ; le frontend ne les publie pas).
    internal static (double Bezel, double Shift) LensFor(string style) => style switch
    {
        "clair" => (28, 36),
        "givre" => (16, 12),
        _ => (18, 14)
    };

    static double Linear(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
    static double Srgb(double c) => c <= .0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - .055;

    // Luminance y plus chroma d, comprimée avant les bords du gamut (soft() de glass.frag).
    static (double, double, double) Soft(double y, double dr, double dg, double db)
    {
        static double Room(double y, double d) => Math.Abs(d) / Math.Max(d >= 0 ? 1 - y : y, 1e-4);
        double r = Math.Max(Room(y, dr), Math.Max(Room(y, dg), Room(y, db)));
        if (r > .6)
        {
            double k = (.6 + .34 * (1 - Math.Exp(-(r - .6) / .34))) / r;
            dr *= k;
            dg *= k;
            db *= k;
        }
        return (y + dr, y + dg, y + db);
    }

    const double LightChroma = .026, DarkChroma = .03, LightCalm = .35, DarkCalm = .5;   // OKLab ; part de la teinte de palette

    // Intérieur du verre de glass.frag (sans biseau ni déviation), pixel par pixel, sur place en BGRA.
    internal static void Process(byte[] bgra, int width, Recipe r, double bound)
    {
        Parallel.For(0, bgra.Length / 4 / width, row =>
        {
            for (int i = row * width * 4, end = i + width * 4; i < end; i += 4)
            {
                var (cr, cg, cb) = Shade(bgra[i + 2] / 255.0, bgra[i + 1] / 255.0, bgra[i] / 255.0, r, bound, 0, 0);
                // Arrondi vers le côté sûr de la borne.
                bgra[i + 2] = Byte(cr, r.Light);
                bgra[i + 1] = Byte(cg, r.Light);
                bgra[i] = Byte(cb, r.Light);
                bgra[i + 3] = 255;
            }
        });
        static byte Byte(double v, bool up) => (byte)(up ? Math.Ceiling(v * 255 - .25) : Math.Floor(v * 255 + .25));
    }

    // Matière du verre en un point (sRGB) ; `t` : 0 à l'intérieur, 1 au ras du bord, où la matière capte un peu de lumière.
    internal static (double, double, double) Shade(double b0, double b1, double b2, Recipe r, double bound, double t, double glow)
    {
        // Comme à l'écran sous la V2 : ShaderEffect passe la couleur « tint » à glass.frag déjà multipliée par son alpha.
        double tr = r.Tint.R / 255.0 * r.Alpha, tg = r.Tint.G / 255.0 * r.Alpha, tb = r.Tint.B / 255.0 * r.Alpha;
        double y = .2126 * b0 + .7152 * b1 + .0722 * b2, k = r.Gain * r.Saturation;
        var (cr, cg, cb) = Soft(Math.Clamp(r.Gain * y + r.Lift, 0, 1), k * (b0 - y), k * (b1 - y), k * (b2 - y));
        if (r.Curve > 0)
            (cr, cg, cb) = (cr + (1 - cr) * r.Alpha * tr, cg + (1 - cg) * r.Alpha * tg, cb + (1 - cb) * r.Alpha * tb);
        else
            (cr, cg, cb) = (cr + (tr - cr) * r.Alpha, cg + (tg - cg) * r.Alpha, cb + (tb - cb) * r.Alpha);
        if (t > 0)
        {
            double halo = 1.2 * glow * t * t, rim = glow * t * t * t;
            cr += (1 - cr) * halo;
            cg += (1 - cg) * halo;
            cb += (1 - cb) * halo;
            cr += (r.RimColor.R / 255.0 - cr) * rim;
            cg += (r.RimColor.G / 255.0 - cg) * rim;
            cb += (r.RimColor.B / 255.0 - cb) * rim;
        }
        (cr, cg, cb) = Readable(Linear(Math.Clamp(cr, 0, 1)), Linear(Math.Clamp(cg, 0, 1)), Linear(Math.Clamp(cb, 0, 1)), r, bound);
        return (Channel(cr), Channel(cg), Channel(cb));
        static double Channel(double v) => Math.Clamp(Srgb(Math.Clamp(v, 0, 1)), 0, 1);
    }

    // La luminance reste du bon côté de la borne, avec un genou doux qui garde la structure de l'image.
    static (double, double, double) Readable(double r, double g, double b, Recipe recipe, double cap)
    {
        double lum = .2126 * r + .7152 * g + .0722 * b, to, dimmed = 0;
        if (!recipe.Light)
        {
            double knee = cap * .72;
            to = recipe.Curve < 0 ? cap * lum / (lum + .16)
                : lum > knee ? knee + (cap - knee) * (1 - Math.Exp(-(lum - knee) / (cap - knee))) : lum;
            dimmed = Math.Clamp(4 * (lum - to) / Math.Max(lum, 1e-5), 0, 1);
            double k = to / Math.Max(lum, 1e-5);
            r *= k;
            g *= k;
            b *= k;
        }
        else
        {
            double knee = 1 - (1 - cap) * .72;
            to = lum < knee ? knee - (knee - cap) * (1 - Math.Exp(-(knee - lum) / (knee - cap))) : lum;
        }
        var (L, A, B) = Lab(r, g, b);
        if (recipe.Light)
            L += Math.Cbrt(to) - Math.Cbrt(Math.Max(lum, 0));
        else
        {
            // Couleur chaude assombrie : un peu moins saturée, teinte gardée.
            double k = 1 - .22 * Smooth(0, .05, B) * Smooth(-.05, .02, A) * dimmed;
            A *= k;
            B *= k;
        }
        double calm = recipe.Light ? LightCalm : DarkCalm;
        A += (recipe.HueA - A) * calm;
        B += (recipe.HueB - B) * calm;
        // Une fenêtre couvre bien plus de fond qu'un panneau du shell : la chroma est bornée en douceur, sinon un fond bariolé fait un
        // arc-en-ciel. Sous le genou, la couleur est celle du shell.
        double most = recipe.Light ? LightChroma : DarkChroma, chroma = Math.Sqrt(A * A + B * B), free = most * .5;
        if (chroma > free)
        {
            double k = (free + (most - free) * (1 - Math.Exp(-(chroma - free) / (most - free)))) / chroma;
            A *= k;
            B *= k;
        }
        double l = L + .3963377774 * A + .2158037573 * B;
        double m = L - .1055613458 * A - .0638541728 * B;
        double s = L - .0894841775 * A - 1.2914855480 * B;
        l = l * l * l;
        m = m * m * m;
        s = s * s * s;
        double x = 4.0767416621 * l - 3.3077115913 * m + .2309699292 * s;
        double yy = -1.2684380046 * l + 2.6097574011 * m - .3413193965 * s;
        double z = -.0041960863 * l - .7034186147 * m + 1.7076147010 * s;
        double mid = .2126 * x + .7152 * yy + .0722 * z;
        return Soft(to, x - mid, yy - mid, z - mid);
    }

    // OKLab depuis le sRGB linéaire.
    static (double, double, double) Lab(double r, double g, double b)
    {
        double l = Math.Cbrt(Math.Max(0, .4122214708 * r + .5363325363 * g + .0514459929 * b));
        double m = Math.Cbrt(Math.Max(0, .2119034982 * r + .6806995451 * g + .1073969566 * b));
        double s = Math.Cbrt(Math.Max(0, .0883024619 * r + .2817188376 * g + .6299787005 * b));
        return (.2104542553 * l + .7936177850 * m - .0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + .4505937099 * s,
            .0259040371 * l + .7827717662 * m - .8086757660 * s);
    }

    internal static double Smooth(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // Image traitée (fond de la fenêtre) et image floutée d'origine (échantillonnée par le bord).
    internal sealed class Texture(BitmapSource image, byte[] raw, int w, int h)
    {
        internal readonly BitmapSource Image = image;

        // Bilinéaire, (u, v) de 0 à 1 sur l'écran, en miroir au-delà comme le pinceau.
        internal (double, double, double) Sample(double u, double v)
        {
            u = Fold(u) * w - .5;
            v = Fold(v) * h - .5;
            int x = (int)Math.Floor(u), y = (int)Math.Floor(v);
            double fx = u - x, fy = v - y;
            int x0 = Math.Clamp(x, 0, w - 1), x1 = Math.Clamp(x + 1, 0, w - 1);
            int y0 = Math.Clamp(y, 0, h - 1) * w, y1 = Math.Clamp(y + 1, 0, h - 1) * w;
            double Channel(int c) => ((raw[(y0 + x0) * 4 + c] * (1 - fx) + raw[(y0 + x1) * 4 + c] * fx) * (1 - fy)
                + (raw[(y1 + x0) * 4 + c] * (1 - fx) + raw[(y1 + x1) * 4 + c] * fx) * fy) / 255;
            return (Channel(2), Channel(1), Channel(0));
        }

        static double Fold(double v)
        {
            v = Math.Abs(v) % 2;
            return v > 1 ? 2 - v : v;
        }
    }

    // PNG lu entièrement en mémoire (le frontend peut le supprimer ensuite), traité et figé.
    internal static Texture Render(string png, Recipe recipe, double bound)
    {
        using var stream = new FileStream(png, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        var source = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        int w = source.PixelWidth, h = source.PixelHeight;
        var pixels = new byte[w * h * 4];
        source.CopyPixels(pixels, w * 4, 0);
        var raw = (byte[])pixels.Clone();
        Process(pixels, w, recipe, bound);
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        result.Freeze();
        return new Texture(result, raw, w, h);
    }

    // ------------------------------------------------------------------ fenêtre

    [StructLayout(LayoutKind.Sequential)]
    struct NativePoint
    {
        public int X, Y;
    }
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);
    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    sealed class Host
    {
        internal Window Window = null!;
        internal Brush? Original;
        internal ImageBrush? Brush;
        internal GlassEdge? Edge;
    }

    static readonly List<Host> hosts = new();
    static Shell? shell;
    static Texture?[] images = Array.Empty<Texture?>();
    static double cap;
    static FileSystemWatcher? watcher;
    static Timer? debounce;
    static int generation;
    static bool watchingContrast;

    public static bool IsActive
    {
        get; private set;
    }
    public static event Action? Changed;
    // Lumière du liseré, reprise par le reflet du volet actif.
    internal static Color Shine => shell?.Recipe.RimColor ?? Colors.White;

    internal static string ShellFile => Environment.GetEnvironmentVariable("WINLESTIA_FILES_GLASS_SHELL") is { Length: > 0 } over ? over
        : Path.Combine(Store.DataDir, "glass-shell.json");

    public static void Attach(Window window)
    {
        if (hosts.Exists(h => h.Window == window))
            return;
        var host = new Host { Window = window, Original = window.Background };
#if WINLESTIA_SELFTEST
        (window as MainWindow)?.GlassBench();
#endif
        hosts.Add(host);
        window.LocationChanged += (_, _) => Place(host);
        window.SizeChanged += (_, _) => Place(host);
        window.StateChanged += (_, _) => window.Dispatcher.BeginInvoke(() => Apply(host));
        window.DpiChanged += (_, _) => window.Dispatcher.BeginInvoke(() => Place(host));
        window.SourceInitialized += (_, _) => window.Dispatcher.BeginInvoke(() => Apply(host));
        window.Loaded += (_, _) => Apply(host);
        window.Activated += (_, _) => Place(host);     // le reflet s'atténue quand la fenêtre passe derrière
        window.Deactivated += (_, _) => Place(host);
        window.Closed += (_, _) => hosts.Remove(host);
        if (!watchingContrast)
        {
            watchingContrast = true;
            SystemParameters.StaticPropertyChanged += OnSystemParameter;
        }
        Watch(window);
        Reload();
    }

    // La palette a changé : l'encre aussi, donc la borne ; DWM vient d'être réécrit par la fenêtre.
    internal static void PaletteChanged()
    {
        if (hosts.Count > 0)
            Reload();
    }

    static void OnSystemParameter(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
            foreach (var host in hosts.ToArray())
                host.Window.Dispatcher.BeginInvoke(() => Apply(host));
    }

    static void Watch(Window window)
    {
        if (watcher != null)
            return;
        try
        {
            string file = ShellFile, dir = Path.GetDirectoryName(file)!;
            if (!Directory.Exists(dir))
                return;
            watcher = new FileSystemWatcher(dir, Path.GetFileName(file))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.CreationTime
            };
            void Later()
            {
                debounce ??= new Timer(_ => window.Dispatcher.BeginInvoke(Reload), null, Timeout.Infinite, Timeout.Infinite);
                debounce.Change(250, Timeout.Infinite);
            }
            watcher.Created += (_, _) => Later();
            watcher.Changed += (_, _) => Later();
            watcher.Deleted += (_, _) => Later();
            watcher.Renamed += (_, _) => Later();
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    // Thread UI : lit l'encre courante, calcule hors du thread, la dernière demande gagne.
    static void Reload()
    {
        if (hosts.Count == 0)
            return;
        int mine = Interlocked.Increment(ref generation);
        var ui = hosts[0].Window.Dispatcher;
        Color ink = Theme.Current.Role(M3Role.OnSurfaceVariant), veil = Theme.Current.Role(M3Role.OnSurface);
        Task.Run(() =>
        {
            var (next, bitmaps, bound) = Load(ShellFile, ink, veil);
            ui.BeginInvoke(() =>
            {
                if (mine != generation)
                    return;
                shell = next;
                images = bitmaps;
                cap = bound;
                foreach (var host in hosts.ToArray())
                    Apply(host);
                GlassSurface.Refresh();
            });
        });
    }

    static (Shell?, Texture?[], double) Load(string file, Color ink, Color veil)
    {
        var none = ((Shell?)null, Array.Empty<Texture?>(), 0.0);
        try
        {
            if (!File.Exists(file))
                return none;
            var next = Parse(File.ReadAllText(file));
            if (next == null || BoundFor(next.Recipe, ink) is not { } bound)
                return none;
            bound = UnderVeil(next.Recipe, bound, ink, veil, next.Recipe.Light ? GlassSurface.HoverVeil : GlassSurface.WorstVeil);
            long started = Stopwatch.GetTimestamp();
            var bitmaps = new Texture?[next.Screens.Count];
            bool any = false;
            for (int i = 0; i < bitmaps.Length; i++)
            {
                try
                {
                    bitmaps[i] = Render(next.Screens[i].Png, next.Recipe, bound);
                    any = true;
                }
                catch (Exception ex) { App.CrashLog(ex); }   // PNG disparu ou illisible : cet écran reste sans verre
            }
            Perf.Log($"glass recipe {next.Style} {bitmaps.Length} screen(s) {Perf.Ms(started):F1} ms off UI thread");
            return any ? (next, bitmaps, bound) : none;
        }
        catch (Exception ex)
        {
            App.CrashLog(ex);
            return none;
        }
    }

    static void Apply(Host host)
    {
        try
        {
            bool on = shell != null && !HighContrast;
            var window = host.Window;
            if (!on)
            {
                if (host.Brush == null)
                    return;
                window.Background = host.Original;
                host.Brush = null;
                if (host.Edge != null)
                    host.Edge.Visibility = Visibility.Collapsed;
                Dwm(window, 38, M3.ReducedEffects ? 1 : 2);
                Dwm(window, 34, -1);
                SetActive(false);
                return;
            }
            host.Brush ??= new ImageBrush
            {
                ViewportUnits = BrushMappingMode.Absolute,
                TileMode = TileMode.FlipXY,
                Stretch = Stretch.Fill
            };
            // Sous le contenu ; en dernier dans la liste, pour ne pas décaler les enfants existants.
            if (host.Edge == null && window.Content is Panel panel)
            {
                Panel.SetZIndex(host.Edge = new GlassEdge(), -1);
                Grid.SetColumnSpan(host.Edge, 99);
                Grid.SetRowSpan(host.Edge, 99);
                panel.Children.Add(host.Edge);
            }
            if (!Place(host))
            {
                // Position encore inconnue ou fenêtre hors des écrans publiés : l'apparence d'origine reste.
                if (host.Brush.ImageSource == null)
                    return;
            }
            window.Background = host.Brush;
            Dwm(window, 38, 1);
            Dwm(window, 34, -2);     // pas de bordure DWM par-dessus le liseré
            SetActive(true);
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    // Agrandie ou en plein écran, la plaque n'a pas de bord visible.
    static bool Edged(WindowState state, double width, double height, double screenWidth, double screenHeight) =>
        state == WindowState.Normal && !(width >= screenWidth && height >= screenHeight);

    // Décale le pinceau sous la fenêtre et recalcule le seul bord.
    static bool Place(Host host)
    {
        if (host.Brush == null || shell == null)
            return false;
        if (host.Edge != null && host.Window.WindowState != WindowState.Normal)
            host.Edge.Visibility = Visibility.Collapsed;
        var hwnd = new WindowInteropHelper(host.Window).Handle;
        var origin = new NativePoint();
        if (hwnd == IntPtr.Zero || !GetClientRect(hwnd, out var rect) || !ClientToScreen(hwnd, ref origin))
            return false;
        var client = new Point(origin.X, origin.Y);
        int i = PickScreen(shell.Screens, new Rect(client, new Size(Math.Max(0, rect.Right), Math.Max(0, rect.Bottom))));
        if (i < 0 || images[i] is not { } texture)
            return false;
        if (!ReferenceEquals(host.Brush.ImageSource, texture.Image))
            host.Brush.ImageSource = texture.Image;
        double scale = VisualTreeHelper.GetDpi(host.Window).DpiScaleX;
        var viewport = ViewportFor(shell.Screens[i], client, scale);
        if (host.Brush.Viewport != viewport)
            host.Brush.Viewport = viewport;
        if (host.Edge is not { } edge)
            return true;
        bool edged = Edged(host.Window.WindowState, rect.Right, rect.Bottom, shell.Screens[i].W, shell.Screens[i].H);
        edge.Visibility = edged ? Visibility.Visible : Visibility.Collapsed;
        if (edged)
        {
            var (bezel, shift) = LensFor(shell.Style);
            edge.Bake(new(client.X, client.Y, rect.Right, rect.Bottom, scale, shell.Screens[i], Focused(host.Window)), texture,
                shell.Recipe, cap, bezel, shift);
        }
        return true;
    }

    // Un menu : la même plaque, posée à `area` (pixels). Faux quand le verre est éteint ou l'écran inconnu : fond plein de la palette.
    internal static bool Lay(ImageBrush brush, GlassEdge edge, Rect area, double scale)
    {
        if (!IsActive || shell == null)
            return false;
        int i = PickScreen(shell.Screens, area);
        if (i < 0 || images[i] is not { } texture)
            return false;
        brush.ImageSource = texture.Image;
        brush.Viewport = ViewportFor(shell.Screens[i], area.TopLeft, scale);
        var (bezel, shift) = LensFor(shell.Style);
        edge.Bake(new(area.X, area.Y, (int)area.Width, (int)area.Height, scale, shell.Screens[i], true), texture, shell.Recipe, cap, bezel,
            shift);
        return true;
    }

#if WINLESTIA_SELFTEST
    internal static bool? BenchContrast;   // le réglage de Windows ne se change pas depuis le banc
    static bool HighContrast => BenchContrast ?? SystemParameters.HighContrast;
    internal static bool? BenchFocus;   // le banc capture une fenêtre jamais activée
    static bool Focused(Window window) => BenchFocus ?? window.IsActive;
#else
    static bool HighContrast => SystemParameters.HighContrast;
    static bool Focused(Window window) => window.IsActive;
#endif

    static void Dwm(Window window, int attribute, int value)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
            DwmSetWindowAttribute(hwnd, attribute, ref value, 4);
    }

    static void SetActive(bool value)
    {
        if (IsActive == value)
            return;
        IsActive = value;
        Changed?.Invoke();
    }
}
