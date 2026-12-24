// Dossiers : choix de l'icône, reteinte, cache par palette, contraste, planche de contrôle. Tout vit sous %TEMP%.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PanneauxGlass;

namespace Winlestia.Tests;

public class FolderArtTests
{
    static string Ini(string icon) => "[.ShellClassInfo]\r\nIconResource=" + icon + ",0\r\n";

    [Fact]
    public void Choix_de_l_icone()
    {
        Assert.Equal(FolderKind.Normal, FolderArt.Choose(null));
        Assert.Equal(FolderKind.Music, FolderArt.Choose(null, FolderKind.Music));
        foreach (string product in new[] { "Winlestia", "Panneaux" })
        {
            string dir = @"C:\Users\x\AppData\Local\" + product + @"\Explorer\icons\";
            Assert.Equal(FolderKind.Normal, FolderArt.Choose(Ini(dir + "folder-current.ico")));
            Assert.Equal(FolderKind.Download, FolderArt.Choose(Ini(dir + "download-current.ico")));
            Assert.Equal(FolderKind.Picture, FolderArt.Choose(Ini(dir + "3c9cfa-picture-v2.ico")));
        }
        Assert.Null(FolderArt.Choose(Ini(@"D:\Jeux\jeu.ico")));
        Assert.Null(FolderArt.Choose(Ini(@"C:\Windows\system32\shell32.dll")));
        Assert.Null(FolderArt.Choose("[.ShellClassInfo]\r\nIconFile=D:\\a.exe\r\nIconIndex=1\r\n"));
        Assert.Equal(FolderKind.Document, FolderArt.Choose(
            "[.ShellClassInfo]\r\nIconResource=%SystemRoot%\\system32\\imageres.dll,-112\r\n", FolderKind.Document));
        Assert.Equal(FolderKind.Normal, FolderArt.Choose("[.ShellClassInfo]\r\nInfoTip=x\r\n"));
    }

    [Fact]
    public void Ini_disparu_reteinte_et_personnalisation_conservee() => Sta.Run(() =>
    {
        using var temp = new TempDir();
        using var service = new ExplorerAppearance(temp.Combine("state"));
        string icon = service.EnsureIcon("folder");
        using (var reader = new BinaryReader(File.OpenRead(icon)))
        {
            reader.ReadUInt32();
            Assert.Equal(12, reader.ReadUInt16());
            Assert.Equal(0, reader.ReadByte()); // 0 = 256 px
        }
        string folder = temp.Combine("themed"), ini = Path.Combine(folder, "desktop.ini");
        Directory.CreateDirectory(folder);
        service.ApplyFolder(folder, icon);
        Assert.True(File.Exists(ini));
        File.SetAttributes(ini, FileAttributes.Normal);
        File.Delete(ini);
        service.ApplyFolder(folder, icon);
        Assert.Contains("folder-current.ico", File.ReadAllText(ini));
        File.SetAttributes(ini, FileAttributes.Normal);
        File.Delete(ini);
        service.Restore();
        Assert.False(File.Exists(ini));

        string mine = temp.Combine("mine"), own = Path.Combine(mine, "desktop.ini");
        Directory.CreateDirectory(mine);
        File.WriteAllText(own, Ini(@"D:\Jeux\jeu.ico"));
        Assert.Throws<IOException>(() => service.ApplyFolder(mine, icon));
        Assert.Equal(Ini(@"D:\Jeux\jeu.ico"), File.ReadAllText(own));
    });

    [Fact]
    public void Cache_vide_au_changement_de_palette() => Sta.Run(() =>
    {
        var files = Assembly.Load("Winlestia.Files");
        const BindingFlags all = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
        var icons = files.GetType("WinlestiaFiles.FolderIcons", true)!;
        var get = icons.GetMethods(all).Single(m => m.Name == "Get" && m.GetParameters().Length == 2);
        var normal = Enum.ToObject(files.GetType("PanneauxGlass.FolderKind", true)!, 0);
        var theme = files.GetType("PanneauxGlass.Theme", true)!.GetField("Current", all)!.GetValue(null)!;
        var palettes = files.GetType("PanneauxGlass.M3Palette", true)!;
        void Set(string name) => theme.GetType().GetMethod("Set", all)!
            .Invoke(theme, new[] { palettes.GetMethod(name, all)!.Invoke(null, null) });
        object Get() => get.Invoke(null, new[] { (object)32, normal })!;
        Set("DarkDefault");
        var first = Get();
        Assert.Same(first, Get());
        Set("LightDefault");
        Assert.NotSame(first, Get());
        Set("DarkDefault");
    });

    static readonly (string name, string accent, string surface, bool dark)[] Palettes =
    {
        ("violette sombre", "#d0a8ff", "#261a2e", true),
        ("bleue sombre", "#8ab4f8", "#101828", true),
        ("verte claire", "#3f6b3a", "#f4faef", false),
        ("peu saturee", "#9aa0a6", "#1d1f21", true),
        ("peu saturee claire", "#6b6660", "#faf9f7", false),
    };

    [Fact]
    public void Contraste_et_saturation_minimaux()
    {
        var accents = Palettes.Select(p => p.accent).Concat(new[] { "#ffff00", "#000000", "#ffffff", "#0000ff" });
        foreach (string accent in accents)
            foreach (var (_, _, surface, dark) in Palettes)
            {
                var colours = FolderArt.Palette(Colour(accent), dark);
                FolderArt.ToHsl(colours.Face, out _, out double saturation, out _);
                Assert.True(saturation >= .5, accent + " saturation " + saturation);
                double contrast = FolderArt.Contrast(colours.Face, Colour(surface));
                Assert.True(contrast >= 2.1, $"{accent} sur {surface} : {contrast:F2}");
                Assert.True(FolderArt.Contrast(colours.Face, colours.Glyph) >= 2.2, accent + " pictogramme");
            }
    }

    static Color Colour(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    // Planche de contrôle : seulement quand WINLESTIA_ICON_SHEET donne le dossier de sortie.
    [Fact]
    public void Planche() => Sta.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("WINLESTIA_ICON_SHEET") is not { Length: > 0 } output)
            return;
        Directory.CreateDirectory(output);
        int[] sizes = { 256, 104, 68, 48, 32, 24, 16 };
        var kinds = Enum.GetValues<FolderKind>();
        foreach (var (name, accent, surface, dark) in Palettes)
        {
            int width = 40 + kinds.Length * 272, height = 40 + sizes.Sum(s => s + 24);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Colour(surface)), null, new Rect(0, 0, width, height));
                int y = 24;
                foreach (int size in sizes)
                {
                    for (int k = 0; k < kinds.Length; k++)
                        dc.DrawImage(FolderArt.Render(size, kinds[k], Colour(accent), dark),
                            new Rect(24 + k * 272 + (256 - size) / 2, y, size, size));
                    y += size + 24;
                }
            }
            Save(visual, width, height, Path.Combine(output, name.Replace(' ', '-') + ".png"));
            // Petites tailles agrandies 6 fois, sans lissage, pour juger les pixels.
            var zoom = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(zoom, BitmapScalingMode.NearestNeighbor);
            int[] little = { 32, 24, 16 };
            using (var dc = zoom.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Colour(surface)), null, new Rect(0, 0, kinds.Length * 210, 480));
                int y = 12;
                foreach (int size in little)
                {
                    for (int k = 0; k < kinds.Length; k++)
                        dc.DrawImage(FolderArt.Render(size, kinds[k], Colour(accent), dark),
                            new Rect(12 + k * 210, y, size * 6, size * 6));
                    y += size * 6 + 12;
                }
            }
            Save(zoom, kinds.Length * 210, 480, Path.Combine(output, name.Replace(' ', '-') + "-zoom.png"));
        }
    });

    static void Save(Visual visual, int width, int height, string path)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        png.Save(file);
    }
}
