// Lot 8 du banc : verre, fenêtre agrandie, contraste élevé et style « actuel ». À lancer sur un bureau masqué (CACHE=1).
#if WINLESTIA_SELFTEST
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    static void PublishedPalette(string file)
    {
        Environment.SetEnvironmentVariable("WINLESTIA_FILES_PALETTE_SHELL", file);
        Theme.Current.Set(PaletteLoader.FromShellFile() ?? throw new InvalidOperationException("palette illisible : " + file));
        UI.RepaintAll();
    }

    async Task Integ8()
    {
        string walls = Environment.GetEnvironmentVariable("WINLESTIA_FILES_WALLDIR")!;
        string shots = Environment.GetEnvironmentVariable("WINLESTIA_FILES_SHOTDIR")!;
        string deep = Path.Combine(walls, "shell-img0-profond-sombre.json"),
            was = Environment.GetEnvironmentVariable("WINLESTIA_FILES_GLASS_SHELL") ?? "";
        if (!File.Exists(deep))
        {
            T("SKIP lot 8 : WALLDIR sans fond réel");
            return;
        }
        string demo = Path.Combine(integRoot, "demo", "Atelier");
        MakeDemo(demo);
        while (tabs.Count > 1)
            CloseTab(tabs[^1]);
        Active.Go(demo);
        await WaitLoaded();
        SetView(ViewMode.Details);
        PublishedPalette(Path.Combine(walls, "palette-sombre.json"));
        Width = 1200;
        Height = 760;

        GlassEdge? Edge() => frame.Children.OfType<GlassEdge>().FirstOrDefault() ?? Tree<GlassEdge>(this).FirstOrDefault();
        bool Rim() => Edge() is { Visibility: Visibility.Visible };
        bool Solid() => Background is SolidColorBrush { Color.A: 255 };
        async Task<bool> Glass(bool on) => await Until(() => GlassBackdrop.IsActive == on);
        try
        {
            await Publish(deep, integRoot);
            Check("(verre) actif sur le fond publié", await Glass(true) && Background is ImageBrush
                && Rim(), $"{GlassBackdrop.IsActive} {Background}");

            WindowState = WindowState.Maximized;
            await Task.Delay(500);
            await Publish(deep, integRoot, true);
            var root = (FrameworkElement)frame.Children[0];
            UpdateLayout();
            var p = root.TranslatePoint(new Point(), frame);
            var edges = new Thickness(p.X, p.Y, frame.ActualWidth - p.X - root.ActualWidth, frame.ActualHeight - p.Y - root.ActualHeight);
            Check("(agrandie) marge égale sur les quatre côtés", edges == new Thickness(Metrics.WindowPad), edges.ToString());
            WindowRect(Hwnd, out var r);
            Check("(agrandie) débordement de Windows rendu", frame.Margin.Left > 0
                || r.Left >= 0, $"{frame.Margin} {r.Left},{r.Top},{r.Right},{r.Bottom} {ActualWidth}x{ActualHeight} {Overflow()}");
            var screen = new ScreenInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<ScreenInfo>() };
            ScreenData(ScreenOf(Hwnd, 2), ref screen);
            Check("(agrandie) remplit exactement la zone de travail", (r.Left, r.Top, r.Right, r.Bottom) == (screen.Work.Left,
                screen.Work.Top, screen.Work.Right, screen.Work.Bottom),
                $"{screen.Work.Left},{screen.Work.Top},{screen.Work.Right},{screen.Work.Bottom}");
            Check("(agrandie) verre sans liseré ni coin", GlassBackdrop.IsActive && !Rim());
            Shot(shots, "agrandie-sombre");
            WindowState = WindowState.Normal;
            await Task.Delay(400);
            await Publish(deep, integRoot);
            Check("(agrandie) restaurée : liseré revenu, marge nulle", await Until(Rim) && frame.Margin == new Thickness());

            foreach (string tone in new[] { "sombre", "clair" })
            {
                PublishedPalette(Path.Combine(walls, $"palette-{tone}.json"));
                await Publish(Path.Combine(walls, $"shell-img0-profond-{tone}.json"), integRoot);
                await Glass(true);
                void Readable(string what)
                {
                    Color back = ((SolidColorBrush)Background).Color, panel = Over(UI.Panel.Color, back);
                    double main = Ratio(Theme.Current.Role(M3Role.OnSurface), panel),
                        quiet = Ratio(Theme.Current.Role(M3Role.OnSurfaceVariant), panel);
                    Check($"({what} {tone}) texte lisible sur fond opaque", main >= 7 && quiet >= 4.5, $"{main:F1} / {quiet:F1}");
                }
                GlassBackdrop.BenchContrast = true;
                GlassBackdrop.PaletteChanged();
                Check($"(contraste élevé {tone}) verre et liseré retirés, fond opaque", await Glass(false) && !Rim()
                    && Solid(), $"{Background}");
                if (Solid())
                    Readable("contraste élevé");
                Shot(shots, "contraste-eleve-" + tone);
                GlassBackdrop.BenchContrast = null;
                GlassBackdrop.PaletteChanged();
                Check($"(contraste élevé {tone}) fin : le verre revient", await Glass(true) && await Until(Rim));

                string plain = Path.Combine(integRoot, "glass-actuel.json");
                File.WriteAllText(plain, File.ReadAllText(Path.Combine(walls, $"shell-img0-profond-{tone}.json"))
                    .Replace("\"profond\"", "\"actuel\""));
                Environment.SetEnvironmentVariable("WINLESTIA_FILES_GLASS_SHELL", plain);
                GlassBackdrop.PaletteChanged();
                Check($"(style actuel {tone}) sans verre ni liseré, fond opaque", await Glass(false) && !Rim() && Solid(), $"{Background}");
                if (Solid())
                    Readable("style actuel");
                Shot(shots, "style-actuel-" + tone);
            }
        }
        finally
        {
            GlassBackdrop.BenchContrast = null;
            Environment.SetEnvironmentVariable("WINLESTIA_FILES_GLASS_SHELL", was);
            WindowState = WindowState.Normal;
            GlassBackdrop.PaletteChanged();
        }
    }
}
#endif
