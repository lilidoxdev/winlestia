// Verre de Winlestia Fichiers (GlassBackdrop) : lecture de glass-shell.json, choix d'écran, placement du pinceau, repli, contraste,
// puis une vraie fenêtre hors écran. Types internal de Winlestia.Files : appel par réflexion.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Xunit;
using Xunit.Abstractions;
namespace Winlestia.Tests;

public class GlassBackdropTests(ITestOutputHelper log)
{
    static readonly Type Glass = Assembly.Load("Winlestia.Files").GetType("WinlestiaFiles.GlassBackdrop", true)!;
    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;

    static object? Call(string name, params object?[] args) => Glass.GetMethod(name, Any)!.Invoke(null, args);
    static object? Get(object o, string name) => o.GetType().GetProperty(name, Any)!.GetValue(o);
    static object[] Items(object shell) => ((System.Collections.IEnumerable)Get(shell, "Screens")!).Cast<object>().ToArray();

    static string Json(string style = "profond", bool light = false, double bound = .058, int curve = -1, params string[] screens) =>
        $$"""
        {"version":1,"style":"{{style}}","recipe":{"light":{{(light ? "true" : "false")}},"tint":"#5e676e","alpha":0.14,"gain":1,
        "saturation":1.35,"lift":0,"curve":{{curve}},"bound":{{bound.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
        "rim":1,"glow":0.12,"rimColor":"#e0ebf4"},"screens":[{{string.Join(",", screens)}}]}
        """;
    const string Left = """{"png":"a.png","x":-2560,"y":-200,"w":2560,"h":1440}""";
    const string Main = """{"png":"b.png","x":0,"y":0,"w":3440,"h":1440}""";

    [Fact]
    public void Fichier_invalide_ou_style_actuel_donne_le_repli()
    {
        Assert.NotNull(Call("Parse", Json(screens: Main)));
        var good = Json(screens: Main);
        foreach (var bad in new[]
        {
            null, "", "   ", "{", good[..(good.Length / 2)], "[]", "null", """{"version":1,"style":"actuel","screens":[]}""",
            Json(), Json("actuel", screens: Main), good.Replace("\"version\":1", "\"version\":2"),
            good.Replace("#5e676e", "pas une couleur"), good.Replace("\"alpha\":0.14,", ""), good.Replace("\"w\":3440", "\"w\":\"x\""),
            Json(screens: """{"png":"a.png","x":0,"y":0,"w":0,"h":10}""")
        })
            Assert.Null(Call("Parse", bad));
    }

    [Fact]
    public void Ecran_choisi_et_pinceau_places_en_pixels_physiques()
    {
        var shell = Call("Parse", Json(screens: [Left, Main]))!;
        var screens = Get(shell, "Screens")!;
        int Pick(double x, double y) => (int)Call("PickScreen", screens, new Rect(x, y, 900, 600))!;
        Assert.Equal(0, Pick(-1500, 0));
        Assert.Equal(1, Pick(100, 100));
        Assert.Equal(0, Pick(-600, 0));
        Assert.Equal(1, Pick(-300, 0));
        Assert.Equal(-1, Pick(-32000, -32000));
        var viewport = (Rect)Call("ViewportFor", Items(shell)[0], new Point(-2000, 100), 1.25)!;
        Assert.Equal(new Rect(-448, -240, 2048, 1152), viewport);
    }

    [Theory]
    [InlineData(false, .058, -1)]   // profond sombre
    [InlineData(false, .09, 0)]     // clair / givre sombres
    [InlineData(true, .66, 1)]      // verre blanchi à encre sombre
    public void Le_texte_garde_4_5_sur_fond_clair_sombre_et_colore(bool light, double bound, int curve)
    {
        var recipe = Get(Call("Parse", Json(light: light, bound: bound, curve: curve, screens: Main))!, "Recipe")!;
        var ink = light ? Color.FromRgb(0x54, 0x43, 0x3e) : Color.FromRgb(0xbd, 0xc7, 0xcf);
        double cap = (double)Call("BoundFor", recipe, ink)!;
        var colours = new List<Color> { Colors.White, Colors.Black, Color.FromRgb(236, 238, 240), Color.FromRgb(9, 11, 17) };
        for (int r = 0; r <= 255; r += 51)
            for (int g = 0; g <= 255; g += 51)
                for (int b = 0; b <= 255; b += 51)
                    colours.Add(Color.FromRgb((byte)r, (byte)g, (byte)b));
        var pixels = colours.SelectMany(c => new byte[] { c.B, c.G, c.R, 255 }).ToArray();
        Call("Process", pixels, colours.Count, recipe, cap);
        double Lum(Color c) => (double)Call("Luminance", c)!;
        double worst = Enumerable.Range(0, colours.Count).Min(i =>
        {
            double a = Lum(Color.FromRgb(pixels[i * 4 + 2], pixels[i * 4 + 1], pixels[i * 4])), t = Lum(ink);
            return (Math.Max(a, t) + .05) / (Math.Min(a, t) + .05);
        });
        log.WriteLine($"light={light} curve={curve}: pire contraste {worst:F2}");
        Assert.True(worst >= 4.5, $"contraste {worst:F2}");
        // Encre du mauvais côté (palette claire sur verre sombre, ou l'inverse) : pas de verre plutôt qu'un texte illisible.
        Assert.Null(Call("BoundFor", recipe, light ? Colors.White : Color.FromRgb(0x20, 0x20, 0x20)));
    }

    // Le texte secondaire reste lisible sur le pire empilement : verre, volet actif, ligne survolée ; biseau compris.
    [Theory]
    [InlineData(false, -1)]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void Le_contraste_tient_sous_les_voiles_et_dans_le_biseau(bool light, int curve)
    {
        Color ink = light ? Color.FromRgb(0x53, 0x43, 0x3f) : Color.FromRgb(0xbd, 0xc7, 0xcf);
        Color veil = light ? Color.FromRgb(0x23, 0x19, 0x17) : Color.FromRgb(0xe0, 0xe3, 0xe8);
        var recipe = Get(Call("Parse", Shell(light, curve))!, "Recipe")!;
        double alpha = (double)Glass.Assembly.GetType("WinlestiaFiles.GlassSurface", true)!
            .GetField(light ? "HoverVeil" : "WorstVeil", Any)!.GetValue(null)!;
        double cap = (double)Call("UnderVeil", recipe, Call("BoundFor", recipe, ink), ink, veil, alpha)!;
        double inkY = (double)Call("Luminance", ink)!, worst = 99;
        for (int c = 0; c < 6 * 6 * 6; c++)
            foreach (double t in new[] { 0, .5, 1 })
            {
                var (r, g, b) = ((double, double, double))Call("Shade", c / 36 / 5.0, c / 6 % 6 / 5.0, c % 6 / 5.0, recipe, cap, t, .12)!;
                byte Over(double v, byte ov) => (byte)Math.Round(v * 255 * (1 - alpha) + ov * alpha);
                double y = (double)Call("Luminance", Color.FromRgb(Over(r, veil.R), Over(g, veil.G), Over(b, veil.B)))!;
                worst = Math.Min(worst, (Math.Max(y, inkY) + .05) / (Math.Min(y, inkY) + .05));
            }
        log.WriteLine($"clair {light}, courbe {curve} : pire contraste {worst:F2}");
        Assert.True(worst >= 4.5, $"{worst:F2}");
    }

    static string Shell(bool light, int curve) => "{\"version\":1,\"style\":\"profond\",\"recipe\":{\"light\":" + (light ? "true"
        : "false") +
        ",\"tint\":\"#5e676e\",\"alpha\":0.14,\"gain\":1,\"saturation\":1.8,\"lift\":0,\"curve\":" + curve + ",\"bound\":" +
        (light ? "0.66" : curve < 0 ? "0.058" : "0.096") + ",\"rim\":1,\"rimColor\":\"#92766e\"}," +
        "\"screens\":[{\"png\":\"-\",\"x\":0,\"y\":0,\"w\":10,\"h\":10}]}";

    [Theory]
    [InlineData(WindowState.Normal, 1200, 760, true)]
    [InlineData(WindowState.Normal, 1920, 760, true)]
    [InlineData(WindowState.Normal, 1920, 1080, false)]
    [InlineData(WindowState.Maximized, 1920, 1032, false)]
    public void Une_fenetre_agrandie_n_a_pas_de_bord(WindowState state, double w, double h, bool edged) =>
        Assert.Equal(edged, Call("Edged", state, w, h, 1920.0, 1080.0));

    // Le reflet vient du haut-gauche, revient faiblement en bas et s'éteint à droite.
    [Fact]
    public void Le_reflet_est_directionnel()
    {
        var edge = Glass.Assembly.GetType("WinlestiaFiles.GlassEdge", true)!;
        double Rim(double x, double y) => (double)edge.GetMethod("RimAlpha", Any)!.Invoke(null, [x, y, .5])!;
        Assert.True(Rim(0, -1) > .8);
        Assert.True(Rim(0, -1) > Rim(0, 1) && Rim(0, 1) > Rim(1, 0));
        Assert.True(Rim(-1, 0) > Rim(1, 0));
        double Inner(double x, double y) => (double)edge.GetMethod("Inner", Any)!.Invoke(null, [x, y, 100.0, 80.0])!;
        Assert.Equal(0, Inner(0, 0));
        Assert.Equal(5, Inner(5, 40), 6);
        Assert.Equal(5, Inner(95, 40), 6);
    }

    static void Pump(Func<bool> until, int ms = 8000)
    {
        var watch = Stopwatch.StartNew();
        while (!until() && watch.ElapsedMilliseconds < ms)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(10);
        }
    }

    static void Save(BitmapSource image, string file)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    // Fenêtre réelle hors de tout écran (jamais visible, jamais activée) ; l'écran publié est placé autour d'elle.
    // GLASS_COMPARE_DIR : rend aussi les fonds du banc (shell-<fond>.json de qt_ref.py) en wpf-<fond>.png.
    [Fact]
    public void Une_vraie_fenetre_suit_le_verre_puis_revient_a_son_apparence()
    {
        if (SystemParameters.HighContrast)
            return;
        var temp = Directory.CreateTempSubdirectory("wl-verre-").FullName;
        var compare = Environment.GetEnvironmentVariable("GLASS_COMPARE_DIR");
        var previous = Environment.GetEnvironmentVariable("WINLESTIA_FILES_GLASS_SHELL");
        var shellFile = Path.Combine(temp, "glass-shell.json");
        Environment.SetEnvironmentVariable("WINLESTIA_FILES_GLASS_SHELL", shellFile);
        try
        {
            Sta.Run(() =>
            {
                const int x = -20000, y = -20000;
                void Publish(string source, string png)
                {
                    var node = JsonNode.Parse(source)!;
                    var screen = node["screens"]![0]!;
                    screen["png"] = png;
                    screen["x"] = x;
                    screen["y"] = y;
                    File.WriteAllText(shellFile + ".tmp", node.ToJsonString());
                    File.Move(shellFile + ".tmp", shellFile, true);
                }
                var png = Path.Combine(temp, "fond.png");
                var pixels = Enumerable.Range(0, 240 * 135).SelectMany(i =>
                    new byte[] { (byte)(i % 240), 90, (byte)(i / 240), 255 }).ToArray();
                Save(BitmapSource.Create(240, 135, 96, 96, PixelFormats.Bgra32, null, pixels, 960), png);
                var demo = Json(screens: """{"png":"","x":0,"y":0,"w":1920,"h":1080}""".Replace("\"\"", "\"-\""));

                var original = new SolidColorBrush(Color.FromRgb(16, 21, 24));
                var window = new Window
                {
                    WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize,
                    Background = original, Content = new Grid(), Left = x + 500, Top = y + 250, Width = 900, Height = 600
                };
                var active = Glass.GetProperty("IsActive", Any)!;
                bool Active() => (bool)active.GetValue(null)!;
                int changes = 0;
                Action counted = () => changes++;
                Glass.GetEvent("Changed", Any)!.AddEventHandler(null, counted);
                try
                {
                    window.Show();
                    double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
                    window.Width = 900 / scale;
                    window.Height = 600 / scale;
                    window.Left = (x + 500) / scale;
                    window.Top = (y + 250) / scale;
                    Call("Attach", window);
                    Assert.False(Active());                      // fichier absent
                    Publish(demo, png);                           // l'observateur voit l'écriture atomique
                    Pump(Active);
                    Assert.True(Active());
                    var brush = Assert.IsType<ImageBrush>(window.Background);
                    Assert.True(brush.ImageSource.IsFrozen);
                    var before = brush.Viewport;
                    window.Left += 100;
                    Pump(() => brush.Viewport != before, 2000);
                    Assert.Equal(before.X - 100, brush.Viewport.X, 1.0);
                    var host = ((System.Collections.IList)Glass.GetField("hosts", Any)!.GetValue(null)!)[0]!;
                    var place = Glass.GetMethod("Place", Any)!;
                    var clock = Stopwatch.StartNew();
                    for (int i = 0; i < 2000; i++)
                        place.Invoke(null, [host]);
                    log.WriteLine($"fenêtre immobile : {clock.Elapsed.TotalMilliseconds / 2000:F4} ms par événement");
                    window.Left -= 100;
                    // Le bord passe sous le contenu sans décaler ses enfants ; il est caché avec le verre.
                    var edge = (UIElement)host.GetType().GetField("Edge", Any)!.GetValue(host)!;
                    Assert.Same(edge, ((Grid)window.Content).Children[^1]);
                    Assert.Equal(-1, Panel.GetZIndex(edge));
                    Assert.False(edge.IsHitTestVisible);
                    Assert.Equal(Visibility.Visible, edge.Visibility);

                    File.WriteAllText(shellFile, "{\"version\":1,");   // à moitié écrit
                    Pump(() => !Active());
                    Assert.False(Active());
                    Assert.Same(original, window.Background);
                    Assert.Equal(2, changes);

                    if (compare == null)
                        return;
                    foreach (var fond in new[] { "coloree", "sombre", "claire" })
                    {
                        Publish(File.ReadAllText(Path.Combine(compare, $"shell-{fond}.json")), Path.Combine(compare, $"flou-{fond}.png"));
                        var last = (window.Background as ImageBrush)?.ImageSource;
                        Pump(() => window.Background is ImageBrush b && !ReferenceEquals(b.ImageSource, last));
                        Pump(() => false, 300);
                        var shot = new RenderTargetBitmap(900, 600, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                        shot.Render(window);
                        Save(shot, Path.Combine(compare, $"wpf-{fond}.png"));
                        var loaded = Glass.GetMethod("Load", Any)!;
                        clock.Restart();
                        loaded.Invoke(null, [shellFile, Color.FromRgb(0xbd, 0xc7, 0xcf), Colors.White]);
                        log.WriteLine($"recette {fond} 1920x1080 (texture 240x135) : {clock.Elapsed.TotalMilliseconds:F1} ms");
                    }
                    var big = new byte[860 * 360 * 4];
                    var recipe = Get(Call("Parse", demo)!, "Recipe")!;
                    clock.Restart();
                    Call("Process", big, 860, recipe, .058);
                    log.WriteLine($"recette texture 860x360 (clair, 4300x1800) : {clock.Elapsed.TotalMilliseconds:F1} ms");
                }
                finally
                {
                    Glass.GetEvent("Changed", Any)!.RemoveEventHandler(null, counted);
                    window.Close();
                }
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("WINLESTIA_FILES_GLASS_SHELL", previous);
            try
            {
                Directory.Delete(temp, true);
            }
            catch (IOException)
            {
                // Observateur encore ouvert sur le dossier temporaire : sans conséquence.
            }
        }
    }
}
