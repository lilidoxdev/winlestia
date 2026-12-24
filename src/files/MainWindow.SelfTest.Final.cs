// Captures finales : dossiers d'exemple, fond réel avec la palette et la recette que le frontend en tire (WALLDIR = fond-reel). Les menus
// sont composés sur la fenêtre, à leur place.
#if WINLESTIA_SELFTEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WinlestiaFiles;

public partial class MainWindow
{
    // La fenêtre et son menu dans la même image, coins compris. Le choix éventuel est ignoré : la capture n'exécute jamais de commande.
    void ShotMenu(string dir, string name, IReadOnlyList<NativeMenu.Item?> items, IReadOnlyDictionary<uint, string>? icons, Point at,
        params Key[] keys)
    {
        var client = PointToScreen(new Point(0, 0));
        double scale = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
        GlassMenu.BenchAt = PointToScreen(at);
        GlassMenu.BenchKeyboard = true;
        // la fenêtre et le verre simulé sont hors du vrai écran
        GlassMenu.BenchWork = new Rect(client.X, client.Y, 1600 * scale, 1000 * scale);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (GlassMenu.Current is not { } menu)
                return;
            foreach (var key in keys)
                menu.Press(key);
            Dispatcher.BeginInvoke(() =>
            {
                try { Compose(Path.Combine(dir, name + ".png"), menu, client, scale); }
                finally { menu.Close(); }
            }, DispatcherPriority.ApplicationIdle);
        };
        timer.Start();
        try { GlassMenu.Show(Hwnd, items, icons); }
        finally
        {
            timer.Stop();
            GlassMenu.BenchAt = null;
            GlassMenu.BenchKeyboard = false;
            GlassMenu.BenchWork = null;
        }
    }

    void Compose(string file, GlassMenu menu, Point client, double scale)
    {
        Shot(this, Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file), scale);
        var behind = new BitmapImage();
        behind.BeginInit();
        behind.CacheOption = BitmapCacheOption.OnLoad;
        behind.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        behind.UriSource = new Uri(file);
        behind.EndInit();
        var visual = new System.Windows.Media.DrawingVisual();
        double w = behind.PixelWidth, h = behind.PixelHeight;
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(behind, new Rect(0, 0, w, h));
            foreach (var (root, area, _) in menu.BenchLevels)
            {
                var place = new Rect(area.X - client.X, area.Y - client.Y, area.Width, area.Height);
                w = Math.Max(w, place.Right);
                h = Math.Max(h, place.Bottom);
                var image = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96 * scale, 96 * scale,
                    System.Windows.Media.PixelFormats.Pbgra32);
                image.Render(root);
                double radius = GlassEdge.Radius * scale;
                dc.PushClip(new System.Windows.Media.RectangleGeometry(place, radius, radius));
                dc.DrawImage(image, place);
                dc.Pop();
            }
        }
        var all = new RenderTargetBitmap((int)Math.Ceiling(w), (int)Math.Ceiling(h), 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        all.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(all));
        using var stream = File.Create(file);
        png.Save(stream);
    }

    async Task FinalTest()
    {
        string shots = Environment.GetEnvironmentVariable("WINLESTIA_FILES_SHOTDIR")!;
        string walls = Environment.GetEnvironmentVariable("WINLESTIA_FILES_WALLDIR")!;
        string images = Path.GetFullPath(Path.Combine(walls, "..", "..", "v2", "fonds"));
        string top = Path.Combine(Path.GetTempPath(), "Winlestia-demo-" + Environment.ProcessId), demo = Path.Combine(top, "Atelier");
        string photos = Path.Combine(demo, "Photos de vacances"), recents = Path.Combine(top, "recents");
        var (home, net, searcher) = (HomeItems.Port, NetworkPlaces.Port, FolderTab.Searcher);
        try
        {
            await Task.Delay(1500);
            MakeDemo(demo);
            Directory.CreateDirectory(Path.Combine(demo, "Projets", "Site vitrine", "Maquettes"));
            Directory.CreateDirectory(Path.Combine(demo, "Projets", "Application"));
            Directory.CreateDirectory(recents);
            foreach (var (from, to) in new[] { ("img0", "Falaise.png"), ("claire", "Brume.png"), ("sombre", "Nuit.png") })
                File.Copy(Path.Combine(images, $"{from}-1920x1080.png"), Path.Combine(photos, to));
            File.Copy(Path.Combine(images, "img0-1920x1080.png"), Path.Combine(demo, "Maquette accueil.png"), true);
            string zip = Path.Combine(demo, "Sauvegarde.zip");
            File.Delete(zip);
            using (var made = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                foreach (var (entry, size) in new[] { ("Maquettes/accueil.txt", 900), ("Sources/index.html", 12_400), ("Compte rendu.docx",
                    48_200),
                    ("Budget prévisionnel.xlsx", 131_000), ("Lisez-moi.txt", 1_800), ("Palette.png", 64_000) })
                {
                    using var into = made.CreateEntry(entry).Open();
                    into.Write(new byte[size]);
                }
            var fake = new FakeHome { Dir = recents };
            foreach (var (path, pinned) in new[] { (demo, true), (photos, true), (Path.Combine(demo, "Projets"), true),
                (Path.Combine(demo, "Factures 2026"), false) })
                fake.All.Add(new HomeFolder(path, Path.GetFileName(path), pinned));
            foreach (var file in Directory.GetFiles(demo).Take(8))
            {
                string link = Path.GetFileName(file) + ".lnk";
                File.WriteAllText(Path.Combine(recents, link), "");
                fake.Links[link] = file;
            }
            (HomeItems.Port, NetworkPlaces.Port) = (fake, new FakeNetwork());
            Sidebar.DriveSource = () => new()
            {
                (@"C:\", "Système", 182L << 30, 953L << 30), (@"D:\", "Projets et archives", 41L << 30, 931L << 30),
                (@"E:\", "Clé de démonstration", 21L << 30, 29L << 30)
            };
            await sidebar.DevicesChanged();
            foreach (bool dark in new[] { true, false })
            {
                string tone = dark ? "sombre" : "clair";
                async Task Take(string name, int width = 1200, int wait = 900)
                {
                    if (Width != width)
                    {
                        Width = width;
                        await Task.Delay(1000);
                    }
                    await Task.Delay(wait);
                    Shot(shots, name + "-" + tone);
                }
                async Task At(string folder)
                {
                    Active.Go(folder);
                    await WaitLoaded();
                }
                Height = 760;
                Width = 1200;
                PublishedPalette(Path.Combine(walls, $"palette-{tone}.json"));
                await Publish(Path.Combine(walls, $"shell-img0-profond-{tone}.json"), top);
                ApplyDwm();
                Focus(true);
                await At(Places.Home);
                Keyboard.Focus(list);
                foreach (var scroll in Tree<System.Windows.Controls.ScrollViewer>(this))
                    scroll.ScrollToTop();
                await Take("accueil", wait: 1500);
                await At(ThisPc.Path);
                await Until(() => ActivePane.ThisPcCards.Count == 3);
                Trace("Ce PC : " + ActivePane.Status.Text);
                await Take("cepc");
                await At(Places.Network);
                await Take("reseau");
                await At(demo);
                SetView(ViewMode.Details);
                SetGroup(GroupSpec.None);
                FilesSettings.Update(s => s.Preview = null);
                list.SelectedItem = Active.Items.First(i => i.Name == "Compte rendu.docx");
                await Take("details");
                TogglePreview(PreviewMode.Preview);
                list.SelectedItem = Active.Items.First(i => i.Name == "Maquette accueil.png");
                await Take("details-apercu", 1400, 2500);
                TogglePreview(PreviewMode.Details);
                await Take("details-infos", 1400, 1500);
                TogglePreview(PreviewMode.Details);
                await Take("details-900", 900);
                SetGroup(GroupSpec.For(GroupBy.Type));
                await Take("groupes");
                SetGroup(GroupSpec.None);
                SetView(ViewMode.Tiles);
                await Take("mosaiques");
                SetView(ViewMode.Content);
                await Take("contenu");
                SetView(ViewMode.Large);
                await Take("grandes");
                SetView(ViewMode.Details);
                sidebar.SetTree(true);
                await At(Path.Combine(demo, "Projets", "Site vitrine"));
                await Take("arborescence", wait: 2500);
                sidebar.SetTree(false);
                await At(demo);
                filterBox.Focus();
                filterBox.Text = "type:image ";
                await Take("recherche-jetons", wait: 2000);
                PaintChips();
                chips.IsOpen = true;
                await Task.Delay(400);
                var popup = new System.Windows.Media.Imaging.RenderTargetBitmap((int)chipsHost.ActualWidth, (int)chipsHost.ActualHeight, 96,
                    96, System.Windows.Media.PixelFormats.Pbgra32);
                popup.Render(chipsHost);
                chips.IsOpen = false;
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(popup));
                using (var file = File.Create(Path.Combine(shots, "suggestions-" + tone + ".png")))
                    png.Save(file);
                filterBox.Text = "";
                await WaitLoaded();
                Keyboard.Focus(list);
                SetDual(true);
                OpenInOther(photos);
                await Task.Delay(800);
                foreach (var pane in panes.Where(p => p.Shown))
                    pane.List.SelectedIndex = 2;
                await Take("double-volet", 1400);
                SetDual(false);
                await At(demo);
                var rename = new BatchRenameWindow(Directory.GetFiles(photos).OrderBy(f => f).ToList(), _ => { }) { Left = -20000, Top = 0,
                    ShowActivated = false };
                rename.Show();
                await Task.Delay(800);
                Tree<System.Windows.Controls.TextBox>(rename).First().Text = "é";
                Tree<System.Windows.Controls.TextBox>(rename).ElementAt(1).Text = "e";
                await Task.Delay(1200);
                Shot(rename, shots, "renommage-" + tone);
                rename.Close();
                await At(zip);
                await Take("archive");
                await At(demo);
                await PrepareNewItems();
                var over = new Point(ActualWidth * .45, 170);
                ShotMenu(shots, "menu-nouveau-" + tone, new NativeMenu.Item?[] { new(CxNewFolder, L.M("cmd.newfolder", "Ctrl+Shift+N")) }
                    .Concat(NewItemEntries(NewItems.Cached)).ToList(), cxIcons, new Point(ActualWidth * .24, 150));
                list.SelectedItem = Active.Items.First(i => i.Name == "Contrat signé.pdf");
                var chosen = Selection();
                ShotMenu(shots, "menu-fichier-" + tone, ContextItems(KindOf(chosen, false), chosen, null), cxIcons, over);
                var none = new List<FileItem>();
                ShotMenu(shots, "menu-fond-" + tone, ContextItems(KindOf(none, true), none, null), cxIcons, over, Key.Down, Key.Down,
                    Key.Down, Key.Down, Key.Right);
                ShotMenu(shots, "menu-onglet-" + tone, new NativeMenu.Item?[] { new(TabNew, L.M("tab.new", "Ctrl+T")),
                    new(TabDuplicate, L.T("tab.duplicate")),
                    new(TabDetach, L.T("tab.detach"), false, true), null, new(TabClose, L.M("tab.close", "Ctrl+W")) }, tabIcons,
                    new Point(120, 44));
            }
            Trace("captures finales terminées, verre actif : " + GlassBackdrop.IsActive);
        }
        catch (Exception ex)
        {
            App.CrashLog(ex);
            Trace("capture : " + ex);
        }
        finally
        {
            (HomeItems.Port, NetworkPlaces.Port, FolderTab.Searcher) = (home, net, searcher);
            try { Directory.Delete(top, true); }
            catch (IOException) { }
            App.Quitting = true;
            Application.Current.Shutdown();
        }
    }
}
#endif
