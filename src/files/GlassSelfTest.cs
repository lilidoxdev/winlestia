// Banc du verre (compilation SelfTest seulement) : la vraie fenêtre, hors écran, sur les glass-shell.json de WINLESTIA_FILES_WALLDIR.
// Lancement : WINLESTIA_FILES_SELFTEST=verre, mêmes variables que le banc « capture ». Chaque vue est aussi enregistrée sans texte ni
// icône (« -nu »), pour mesurer le contraste sur les vraies surfaces.
#if WINLESTIA_SELFTEST
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    internal void GlassBench()
    {
        if (Environment.GetEnvironmentVariable("WINLESTIA_FILES_SELFTEST") != "verre")
            return;
        PrepareCapture();
        ContentRendered += async (_, _) => await GlassShots();
    }

    async Task GlassShots()
    {
        string shots = Environment.GetEnvironmentVariable("WINLESTIA_FILES_SHOTDIR")!;
        string walls = Environment.GetEnvironmentVariable("WINLESTIA_FILES_WALLDIR")!;
        string demo = Path.Combine(Path.GetTempPath(), "Winlestia-verre-" + Environment.ProcessId, "Atelier");
        try
        {
            await Task.Delay(1500);
            (typeof(App).GetField("healthyTimer", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
                as System.Threading.Timer)?.Dispose();
            MakeDemo(demo);
            Sidebar.DriveSource = () => new() { (@"C:\", "Système", 182L << 30, 953L << 30), (@"D:\", "Projets et archives", 41L << 30,
                931L << 30) };
            await sidebar.DevicesChanged();
            Width = 1200;
            Height = 760;
            Active.Go(demo);
            await WaitLoaded();
            SetView(ViewMode.Details);
            Focus(true);
            foreach (bool two in new[] { false, true })
            {
                if (two)
                {
                    SetDual(true);
                    OpenInOther(Path.Combine(demo, "Photos de vacances"));
                    await Task.Delay(CaptureSettleMs);
                }
                foreach (string look in new[] { "profond-sombre", "clair-sombre", "profond-clair", "givre-clair" })
                    foreach (string wall in new[] { "img0", "coloree" })
                    {
                        Palette(look.EndsWith("sombre"));
                        await Publish(Path.Combine(walls, $"shell-{wall}-{look}.json"), Path.GetDirectoryName(demo)!);
                        string name = $"{(two ? "double" : "simple")}-{wall}-{look}";
                        foreach (var pane in panes)
                            pane.List.SelectedIndex = -1;
                        await Task.Delay(200);
                        var hidden = Hide(this).ToList();
                        Shot(shots, name + "-nu");
                        Trace($"encres {name} {Theme.Current.Role(M3Role.OnSurfaceVariant)} {Theme.Current.Role(M3Role.OnSurface)}");
                        foreach (var (e, o) in hidden)
                            e.Opacity = o;
                        foreach (var pane in panes)
                            if (pane.Shown)
                                pane.List.SelectedIndex = pane.Index == 0 ? 3 : 2;
                        await Task.Delay(200);
                        Shot(shots, name);
                        if (look.StartsWith("profond"))
                        {
                            Focus(false);
                            await Task.Delay(100);
                            Shot(shots, name + "-inactive");
                            Focus(true);
                        }
                    }
            }
            await Measure();
            Trace($"terminé, verre actif : {GlassBackdrop.IsActive}");
        }
        catch (Exception ex) { Trace("échec : " + ex); }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(demo)!, true); }
            catch (IOException) { }
            App.Quitting = true;
            Application.Current.Shutdown();
        }
    }

    // Fausse activation : la fenêtre du banc ne prend jamais le focus.
    void Focus(bool on)
    {
        typeof(GlassBackdrop).GetField("BenchFocus", BindingFlags.NonPublic | BindingFlags.Static)?.SetValue(null, (bool?)on);
        Left += on ? 1 : -1;
    }

    static IEnumerable<(UIElement, double)> Hide(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock or Image or System.Windows.Shapes.Shape or System.Windows.Controls.Primitives.TextBoxBase)
            {
                var e = (UIElement)child;
                double was = e.Opacity;
                e.Opacity = 0;
                yield return (e, was);
            }
            else
                foreach (var inner in Hide(child))
                    yield return inner;
        }
    }

    // Même place que la fenêtre de référence du shell : (300, 150) dans son écran.
    async Task Publish(string source, string dir, bool whole = false)
    {
        var origin = PointToScreen(new Point(0, 0));
        var json = JsonNode.Parse(File.ReadAllText(source))!;
        foreach (var screen in json["screens"]!.AsArray())
        {
            screen!["x"] = (int)origin.X - (whole ? 0 : 300);
            screen["y"] = (int)origin.Y - (whole ? 0 : 150);
            if (whole)     // fenêtre agrandie : le fond couvre exactement son écran
            {
                double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                screen["w"] = (int)(ActualWidth * scale);
                screen["h"] = (int)(ActualHeight * scale);
            }
        }
        string shell = Path.Combine(dir, "glass-" + Path.GetFileName(source));
        File.WriteAllText(shell, json.ToJsonString());
        Environment.SetEnvironmentVariable("WINLESTIA_FILES_GLASS_SHELL", shell);
        GlassBackdrop.PaletteChanged();
        await Task.Delay(1200);
    }

    async Task Measure()
    {
        async Task Run(string what, Action<int> step)
        {
            var sync = new List<double>();
            var full = new List<double>();
            for (int i = 0; i < 150; i++)
            {
                long t = Stopwatch.GetTimestamp();
                step(i);
                sync.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                full.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
            }
            sync.Sort();
            full.Sort();
            Trace($"{what} : appel médiane {sync[75]:F2} ms, p95 {sync[142]:F2} ; jusqu'au rendu médiane {full[75]:F2} ms, p95 "
                + $"{full[142]:F2}");
        }
        double left = Left;
        await Run("déplacement", i => Left = left + i % 50);
        await Run("redimensionnement", i => { Width = 1200 + i % 50 * 4; Height = 760 + i % 50; UpdateLayout(); });
    }
}
#endif
