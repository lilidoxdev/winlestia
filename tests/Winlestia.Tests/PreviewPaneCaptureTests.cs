// Captures hors écran du volet et de la fenêtre de renommage, et contrôle de la lecture (verrou). Ne fait rien sans
// WINLESTIA_PREVIEW_SHOTS (dossier de sortie).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

[Trait("Category", "Desktop")]
public class PreviewPaneCaptureTests
{
    static readonly Assembly Files = Assembly.Load("Winlestia.Files");
    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;

    static object Palette(string name)
    {
        var type = Files.GetType("PanneauxGlass.M3Palette", true)!;
        return type.GetMethod(name, Any)!.Invoke(null, null)!;
    }

    static void Apply(string palette)
    {
        var theme = Files.GetType("PanneauxGlass.Theme", true)!.GetField("Current", Any)!.GetValue(null)!;
        theme.GetType().GetMethod("Set", Any)!.Invoke(theme, new[] { Palette(palette) });
        Files.GetType("PanneauxGlass.UI", true)!.GetMethod("RepaintAll", Any)!.Invoke(null, null);
    }

    static Brush Token(string role)
    {
        var roles = Files.GetType("PanneauxGlass.M3Role", true)!;
        return (Brush)Files.GetType("PanneauxGlass.UI", true)!.GetMethod("T", Any)!.Invoke(null,
            new[] { Enum.Parse(roles, role), (byte)255 })!;
    }

    static void Pump(Func<bool> done, int settle = 250)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        DateTime? since = null;
        while (DateTime.UtcNow < until)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            since = done() ? since ?? DateTime.UtcNow : null;
            if (since != null && (DateTime.UtcNow - since.Value).TotalMilliseconds > settle)
                return;
            System.Threading.Thread.Sleep(20);
        }
        throw new TimeoutException();
    }

    static void Save(FrameworkElement element, string file, double scale = 1)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(element.ActualWidth * scale), (int)(element.ActualHeight * scale), 96 * scale,
            96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        png.Save(stream);
    }

    static Window Offscreen(Window w)
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = -20000;
        w.Top = 0;
        w.ShowActivated = false;
        w.ShowInTaskbar = false;
        return w;
    }

    static Dictionary<string, string> Demo(string dir)
    {
        var paths = new Dictionary<string, string>();
        string At(string name) => Path.Combine(dir, name);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(36, 62, 110), Color.FromRgb(236, 150, 110), 90), null,
                new Rect(0, 0, 1200, 800));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 224, 170)), null, new Point(860, 300), 90, 90);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(38, 44, 76)), null,
                Geometry.Parse("M0,640 L300,390 520,580 760,430 1200,700 1200,800 0,800Z"));
        }
        var render = new RenderTargetBitmap(1200, 800, 96, 96, PixelFormats.Pbgra32);
        render.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(render));
        using (var s = File.Create(paths["image"] = At("Maquette accueil.png")))
            png.Save(s);
        File.WriteAllText(paths["code"] = At("script.ps1"),
            "# Sauvegarde hebdomadaire\nparam([string]$Cible = 'D:\\Sauvegardes')\n\n$date = Get-Date -Format 'yyyy-MM-dd'\n"
            + "foreach ($dossier in 'Documents', 'Images') {\n    $source = Join-Path $HOME $dossier\n    Compress-Archive $source "
            + "\"$Cible\\$dossier-$date.zip\"\n}\n"
            + "Write-Host \"Terminé : $date\"\n");
        File.WriteAllText(paths["pdf"] = At("Contrat signé.pdf"), Pdf(), Encoding.Latin1);
        using (var wav = new BinaryWriter(File.Create(paths["audio"] = At("Ambiance.wav"))))
        {
            const int rate = 8000, bytes = rate * 2 * 3;
            wav.Write("RIFF"u8); wav.Write(36 + bytes); wav.Write("WAVEfmt "u8); wav.Write(16); wav.Write((short)1); wav.Write((short)1);
            wav.Write(rate); wav.Write(rate * 2); wav.Write((short)2); wav.Write((short)16); wav.Write("data"u8); wav.Write(bytes);
            wav.Write(new byte[bytes]);
        }
        var folder = Directory.CreateDirectory(paths["folder"] = At("Projets")).FullName;
        Directory.CreateDirectory(Path.Combine(folder, "Site vitrine"));
        Directory.CreateDirectory(Path.Combine(folder, "Application mobile"));
        foreach (var n in new[] { "Planning.xlsx", "Notes de réunion.txt", "Logo.svg" })
            File.WriteAllText(Path.Combine(folder, n), new string('x', 4000));
        ZipFile.CreateFromDirectory(folder, paths["zip"] = At("Sauvegarde.zip"));
        File.WriteAllText(paths["broken"] = At("Photo abîmée.jpg"), "pas une image");
        return paths;
    }

    static string Pdf()
    {
        var content = "BT /F1 22 Tf 60 770 Td (Contrat de prestation) Tj /F1 11 Tf 0 -40 Td (Entre les soussignes, il a ete convenu ce qui "
            + "suit.) Tj ET\n"
            + string.Concat(Enumerable.Range(0, 24).Select(i => $"0.75 g 60 {690 - i * 22} {(i % 5 == 4 ? 280 : 470)} 7 re f\n"));
        var objects = new[]
        {
            "<</Type/Catalog/Pages 2 0 R>>", "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 595 842]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
            $"<</Length {content.Length}>>stream\n{content}endstream", "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>"
        };
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets)
            pdf.Append($"{o:D10} 00000 n \n");
        pdf.Append($"trailer\n<</Size {objects.Length + 1}/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF");
        return pdf.ToString();
    }

    static string Fr(string fr, string en) => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr" ? fr : en;

    static T Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject =>
        All(root).OfType<T>().First(match);
    static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var sub in All(child))
                yield return sub;
        }
    }

    [Fact]
    public void Captures()
    {
        string? shots = Environment.GetEnvironmentVariable("WINLESTIA_PREVIEW_SHOTS");
        if (string.IsNullOrEmpty(shots))
            return;
        Directory.CreateDirectory(shots);
        var temp = Directory.CreateTempSubdirectory("wl-demo-").FullName;
        var previous = Environment.GetEnvironmentVariable("WINLESTIA_DATA_DIR");
        Environment.SetEnvironmentVariable("WINLESTIA_DATA_DIR", temp);
        try
        {
            Sta.Run(() =>
            {
                var demo = Demo(temp);
                var log = new StringBuilder();
                foreach (var (suffix, palette) in new[] { ("sombre", "DarkDefault"), ("clair", "LightDefault") })
                {
                    Apply(palette);
                    var pane = new PreviewPane { Width = PreviewPane.PreferredWidth };
                    var host = Offscreen(new Window
                    {
                        Width = PreviewPane.PreferredWidth + 24, Height = 640, WindowStyle = WindowStyle.None,
                            ResizeMode = ResizeMode.NoResize,
                        Content = new Border { Background = Token("Surface"), Padding = new Thickness(12), Child = pane }
                    });
                    var styles = (ResourceDictionary)Files.GetType("WinlestiaFiles.Styles", true)!.GetMethod("Load", Any)!.Invoke(null,
                        null)!;
                    host.Resources.MergedDictionaries.Add(styles);
                    host.Show();
                    var root = (FrameworkElement)host.Content;
                    void Shot(string name, params string[] keys)
                    {
                        pane.Show(keys.Select(k => demo.TryGetValue(k, out var p) ? p : k).ToList());
                        Pump(() => !pane.IsLoading);
                        Save(root, Path.Combine(shots, "volet-" + name + "-" + suffix + ".png"));
                    }
                    Shot("vide");
                    foreach (var key in new[] { "image", "code", "pdf", "audio", "folder", "zip", "broken" })
                        Shot(key, key);
                    Shot("multiple", "image", "code", "pdf", "folder");
                    pane.Mode = PreviewMode.Details;
                    Shot("details", "image");

                    // Lecture sur clic : le fichier doit rester renommable pendant et après.
                    pane.Mode = PreviewMode.Preview;
                    pane.Show(new[] { demo["audio"] });
                    Pump(() => !pane.IsLoading);
                    var play = Find<Button>(pane, b => Equals(b.Content, "Lire") || Equals(b.Content, "Play"));
                    play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var start = DateTime.UtcNow;
                    Pump(() => (DateTime.UtcNow - start).TotalSeconds > 1);
                    Save(root, Path.Combine(shots, "volet-audio-lecture-" + suffix + ".png"));
                    var moved = demo["audio"] + ".moved";
                    try { File.Move(demo["audio"], moved); File.Move(moved, demo["audio"]);
                        log.AppendLine("renommage pendant lecture : ok"); }
                    catch (IOException ex) { log.AppendLine("renommage pendant lecture : refusé " + ex.HResult.ToString("X")); }
                    pane.Clear();
                    Pump(() => true, 500);
                    File.Move(demo["audio"], moved); File.Move(moved, demo["audio"]);
                    log.AppendLine("renommage après Clear : ok");
                    host.Close();

                    var names = new[] { "IMG_0412.jpg", "IMG_0413.jpg", "IMG_0414.jpg", "IMG_0415.jpg", "IMG_brouillon.jpg", "Plage.jpg" };
                    var photos = Directory.CreateDirectory(Path.Combine(temp, "photos-" + suffix)).FullName;
                    var list = names.Select(n => Path.Combine(photos, n)).ToList();
                    list.ForEach(p => File.WriteAllText(p, ""));
                    var window = new BatchRenameWindow(list, _ => { });
                    Offscreen(window);
                    window.Show();
                    var form = (FrameworkElement)window.Content;
                    Pump(() => !window.IsBusy);
                    T Named<T>(string name) where T : FrameworkElement => Find<T>(form, e => AutomationProperties.GetName(e) == name);
                    void Window(string name)
                    {
                        Pump(() => !window.IsBusy);
                        Save(form, Path.Combine(shots, "renommage-" + name + "-" + suffix + ".png"));
                    }
                    Named<TextBox>(Fr("Rechercher", "Find")).Text = "IMG_";
                    Named<TextBox>(Fr("Remplacer par", "Replace with")).Text = "Vacances ";
                    Named<RadioButton>(Fr("Numérotation : Après", "Numbering : After")).IsChecked = true;
                    Named<TextBox>(Fr("Chiffres", "Digits")).Text = "2";
                    Window("ok");
                    Named<CheckBox>(Fr("Expression régulière", "Regular expression")).IsChecked = true;
                    Named<TextBox>(Fr("Rechercher", "Find")).Text = @"IMG_\w+";
                    Named<TextBox>(Fr("Remplacer par", "Replace with")).Text = "Plage";
                    Named<RadioButton>(Fr("Numérotation : Non", "Numbering : None")).IsChecked = true;
                    Window("conflit");
                    window.Close();
                }
                File.WriteAllText(Path.Combine(shots, "verrous.log"), log.ToString());
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("WINLESTIA_DATA_DIR", previous);
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }
}
