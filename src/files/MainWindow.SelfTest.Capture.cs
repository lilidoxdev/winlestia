// Banc de capture (compilation SelfTest seulement) : la vraie fenêtre, hors écran et sans focus, sur un dossier de démonstration,
// enregistrée en PNG. Lancement : WINLESTIA_FILES_SELFTEST=capture avec WINLESTIA_FILES_PIPE, WINLESTIA_FILES_DATA_DIR,
// WINLESTIA_DATA_DIR (dossiers temporaires) et WINLESTIA_FILES_SHOTDIR.
#if WINLESTIA_SELFTEST
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    const int CaptureSettleMs = 900;

    // Avant Main : un banc ne doit jamais transmettre son lancement à l'instance installée (tube d'instance unique propre).
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void IsolateBenchPipe()
    {
        if (Environment.GetEnvironmentVariable("WINLESTIA_FILES_SELFTEST") is { Length: > 0 }
            && Environment.GetEnvironmentVariable("WINLESTIA_FILES_PIPE") is not { Length: > 0 })
            Environment.SetEnvironmentVariable("WINLESTIA_FILES_PIPE", "Winlestia.Files.selftest." + Environment.ProcessId);
    }

    void PrepareCapture()
    {
        ShowActivated = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -20000;
        Top = 0;
        Trace("fenêtre hors écran préparée");
    }

    static void Trace(string line)
    {
        string dir = Environment.GetEnvironmentVariable("WINLESTIA_FILES_SHOTDIR")!;
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "capture.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + "\n");
    }

    async Task CaptureTest()
    {
        string shots = Environment.GetEnvironmentVariable("WINLESTIA_FILES_SHOTDIR")!;
        Directory.CreateDirectory(shots);
        string demo = Path.Combine(Path.GetTempPath(), "Winlestia-demo-" + Environment.ProcessId, "Atelier");
        try
        {
            Trace("contenu affiché");
            await Task.Delay(1500);
            // Le marqueur de démarrage sain vit dans le vrai %LOCALAPPDATA% : le banc ne doit pas y toucher.
            var timer = typeof(App).GetField("healthyTimer",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            (timer?.GetValue(null) as System.Threading.Timer)?.Dispose();
            MakeDemo(demo);
            Trace("démo créée");
            Sidebar.DriveSource = () => new()
            {
                (@"C:\", "Système", 182L << 30, 953L << 30), (@"D:\", "Projets et archives", 41L << 30, 931L << 30),
                (@"E:\", "Clé de démonstration", 21L << 30, 29L << 30)
            };
            await sidebar.DevicesChanged();
            Trace("lecteurs");
            Active.Go(demo);
            await WaitLoaded();
            Trace("dossier chargé");
            foreach (bool dark in new[] { true, false })
            {
                Palette(dark);
                string tone = dark ? "sombre" : "clair";
                foreach (int width in new[] { 1200, 720 })
                {
                    Width = width;
                    Height = 760;
                    Active.Go(demo);
                    await WaitLoaded();
                    foreach (var (mode, name) in new[] { (ViewMode.Details, "details"), (ViewMode.Medium, "moyennes"),
                        (ViewMode.Large, "grandes"), (ViewMode.List, "liste") })
                    {
                        SetView(mode);
                        await Task.Delay(CaptureSettleMs);
                        list.SelectedIndex = 3;
                        await Task.Delay(300);
                        Shot(shots, $"{name}-{width}-{tone}");
                    }
                    SetView(ViewMode.Details);
                    Active.Go(ThisPc.Path);
                    await Task.Delay(CaptureSettleMs);
                    Shot(shots, $"cepc-{width}-{tone}");
                }
            }
            Palette(true);
            Width = 1200;
            Active.Go(demo);
            await WaitLoaded();
            SetView(ViewMode.Details);
            SetDensity(true, false);
            await Task.Delay(CaptureSettleMs);
            Shot(shots, "details-1200-sombre-compact");
            SetDensity(false, false);
            await Task.Delay(CaptureSettleMs);
            Shot(shots, "details-1200-sombre-150", 1.5);
            // cases à cocher et extensions masquées (sans écrire les réglages)
            FilesSettings.Data.CheckBoxes = true;
            FileItem.HideExtensions = true;
            ActivePane.ApplyCheckBoxes();
            list.Items.Refresh();
            await Task.Delay(CaptureSettleMs);
            list.SelectedIndex = 3;
            await Task.Delay(300);
            Shot(shots, "cases-1200-sombre");
            FilesSettings.Data.CheckBoxes = false;
            ApplyItemOptions();
            list.Items.Refresh();
            // fonds flous du dossier de l'agent verre (WINLESTIA_FILES_WALLDIR), comme ceux que publie le moteur
            string walls = Environment.GetEnvironmentVariable("WINLESTIA_FILES_WALLDIR")!;
            foreach (var (wall, dark) in new[] { ("claire", true), ("coloree", true), ("claire", false) })
            {
                Palette(dark);
                GlassDemo(Path.GetDirectoryName(demo)!, Path.Combine(walls, $"flou-{wall}.png"), !dark,
                    $"{wall}-{(dark ? "sombre" : "clair")}");
                await Task.Delay(2500);
                Shot(shots, $"verre-1200-{(dark ? "sombre" : "clair")}-fond-{wall}");
            }
            await DualShots(shots, demo, Path.Combine(walls, "flou-coloree.png"));
            File.AppendAllText(Path.Combine(shots, "capture.log"), $"captures terminées, verre actif : {GlassBackdrop.IsActive}\n");
        }
        catch (Exception ex)
        {
            App.CrashLog(ex);
            File.AppendAllText(Path.Combine(shots, "capture.log"), "capture : " + ex + "\n");
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(demo)!, true); }
            catch (IOException) { }
            App.Quitting = true;
            Application.Current.Shutdown();
        }
    }

    // Double volet, dossiers différents, sélection dans chacun ; verre coloré comme la capture de référence.
    async Task DualShots(string shots, string demo, string wall)
    {
        SetView(ViewMode.Details);
        SetDual(true);
        OpenInOther(Path.Combine(demo, "Photos de vacances"));
        foreach (var (width, dark) in new[] { (1200, true), (1200, false), (1600, true), (660, true) })
        {
            Width = width;
            Palette(dark);
            GlassDemo(Path.GetDirectoryName(demo)!, wall, !dark, $"double-{width}-{dark}");
            await Task.Delay(2500);
            foreach (var pane in panes)
                if (pane.Shown)
                    pane.List.SelectedIndex = pane.Index == 0 ? 3 : 2;
            await Task.Delay(300);
            Shot(shots, $"double-{width}-{(dark ? "sombre" : "clair")}");
        }
        SetDual(false);
    }

    void Palette(bool dark)
    {
        Theme.Current.Set(dark ? M3Palette.DarkDefault() : M3Palette.LightDefault());
        UI.RepaintAll();
        ApplyDwm();
    }

    void Shot(string dir, string name, double scale = 1) => Shot(this, dir, name, scale);

    static void Shot(Window window, string dir, string name, double scale = 1)
    {
        window.UpdateLayout();
        double w = window.ActualWidth, h = window.ActualHeight;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(dir, name + ".png"));
        png.Save(file);
        File.AppendAllText(Path.Combine(dir, "capture.log"), $"capture {name} {w:F0}x{h:F0}\n");
    }

    // Un fond publié là où la fenêtre hors écran se trouve : le verre réel s'applique.
    void GlassDemo(string dir, string image, bool light, string id)
    {
        // faux écran autour de la position réelle (pixels physiques) de la fenêtre hors écran
        var origin = PointToScreen(new Point(0, 0));
        string shell = Path.Combine(dir, $"glass-{id}.json");
        File.WriteAllText(shell, "{\"version\":1,\"style\":\"" + (light ? "givre" : "profond") + "\",\"recipe\":{\"light\":" +
            (light ? "true,\"tint\":\"#f4f4f6\",\"alpha\":0.35,\"bound\":0.7"
            : "false,\"tint\":\"#5e676e\",\"alpha\":0.14,\"bound\":0.058") +
            ",\"gain\":1,\"saturation\":1.35,\"lift\":0,\"curve\":-1,\"rim\":1,\"rimColor\":\"#e0ebf4\"}," +
            "\"screens\":[{\"png\":" + System.Text.Json.JsonSerializer.Serialize(image) +
            ",\"x\":" + (int)(origin.X - 100) + ",\"y\":" + (int)(origin.Y - 100) + ",\"w\":1600,\"h\":1000}]}");
        Environment.SetEnvironmentVariable("WINLESTIA_FILES_GLASS_SHELL", shell);
        GlassBackdrop.PaletteChanged();
    }

    static void MakeDemo(string root)
    {
        Directory.CreateDirectory(root);
        foreach (var name in new[] { "Projets", "Photos de vacances", "Factures 2026",
            "Références visuelles pour la refonte de l'identité" })
            Directory.CreateDirectory(Path.Combine(root, name));
        foreach (var (name, size) in new[] { ("Plage au coucher du soleil.jpg", 4_200_000), ("Randonnée.jpg", 3_800_000),
            ("Carte du trajet.pdf", 640_000), ("Itinéraire et réservations de l'été.docx", 52_000), ("Vidéo du port.mp4", 88_000_000) })
            using (var file = File.Create(Path.Combine(root, "Photos de vacances", name)))
                file.SetLength(size);
        var now = DateTime.Now;
        int day = 0;
        foreach (var (name, size) in new[] { ("Compte rendu.docx", 48_200), ("Budget prévisionnel.xlsx", 131_000),
            ("Présentation client - version finale relue et corrigée (juin).pptx", 8_400_000), ("Notes.txt", 900),
            ("Maquette accueil.png", 2_300_000), ("Bande-annonce.mp4", 61_000_000), ("Ambiance.mp3", 5_100_000),
            ("Sauvegarde.zip", 240_000_000), ("Contrat signé.pdf", 420_000), ("script.ps1", 3_100), ("index.html", 12_400) })
        {
            string path = Path.Combine(root, name);
            using (var file = File.Create(path))
                file.SetLength(size);
            File.SetLastWriteTime(path, now.AddDays(-day++ * 9).AddMinutes(-day * 37));
        }
    }
}
#endif
