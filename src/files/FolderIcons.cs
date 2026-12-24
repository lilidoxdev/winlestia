// Icônes de dossier vectorielles de Files : dessin partagé avec le moteur (FolderArt), aux couleurs de la palette courante.
// Cache par taille/type, vidé quand la palette change ; les vues ouvertes sont alors rafraîchies (PaletteChanged).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

internal static class FolderIcons
{
    static readonly Dictionary<(int, FolderKind, bool), BitmapSource> cache = new();
    static (Color accent, bool dark) look;
    static int stamp;
    static bool watching;

    // Levé sur le thread d'interface quand les icônes déjà affichées sont périmées.
    internal static event Action? PaletteChanged;

    // Change avec la palette : les clés de cache des dossiers l'incluent.
    internal static int Stamp
    {
        get
        {
            lock (cache)
            {
                Check();
                return stamp;
            }
        }
    }

    static void Check()
    {
        var now = (Theme.Current.Role(M3Role.Primary), Theme.Current.IsDark);
        if (now == look)
            return;
        look = now;
        stamp++;
        cache.Clear();
    }

    internal static ImageSource Get(int pixels, FolderKind kind = FolderKind.Normal) => Get(pixels, kind, false);

    internal static BitmapSource Get(int pixels, FolderKind kind, bool link)
    {
        pixels = Math.Clamp(pixels, 8, 512);
        lock (cache)
        {
            Check();
            if (cache.TryGetValue((pixels, kind, link), out var hit))
                return hit;
            var bitmap = FolderArt.Render(pixels, kind, look.accent, look.dark);
            if (link)
                bitmap = LinkBadge(bitmap, pixels);
            cache[(pixels, kind, link)] = bitmap;
            return bitmap;
        }
    }

    // Jonction ou lien symbolique, quand le shell ne fournit pas sa propre superposition : pastille à flèche.
    static BitmapSource LinkBadge(BitmapSource folder, int px)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(folder, new System.Windows.Rect(0, 0, px, px));
            double side = Math.Max(7, Math.Round(px * .4)), u = side / 16;
            dc.PushTransform(new MatrixTransform(u, 0, 0, u, 0, px - side));
            dc.DrawRoundedRectangle(Brushes.White, new Pen(Brushes.DimGray, 1), new System.Windows.Rect(.5, .5, 15, 15), 3, 3);
            var pen = new Pen(Brushes.Black, 1.8) { LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, pen, Geometry.Parse("M4,12 C4,8 7,6 11,6 M8,3 L11.5,6 L8,9.5"));
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // Thread d'interface. Des pinceaux témoins (alpha réservé) sont repeints par UI.RepaintAll : c'est notre notification.
    internal static void Watch()
    {
        if (watching)
            return;
        watching = true;
        var ui = Dispatcher.CurrentDispatcher;
        int shown = Stamp;
        void Later(object? sender, EventArgs e) => ui.BeginInvoke(() =>
        {
            int now = Stamp;
            if (now == shown)
                return;
            shown = now;
            PaletteChanged?.Invoke();
        });
        UI.T(M3Role.Primary, 1).Changed += Later;
        UI.T(M3Role.Surface, 1).Changed += Later;
    }

    // ---- archives : .zip --------------------------------------------------------------------------------------
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int AssocQueryString(int flags, int str, string assoc, string? extra, System.Text.StringBuilder? value,
        ref int length);

    // Notre dessin seulement si l'icône des .zip est celle de Windows ; celle de WinRAR, 7-Zip... reste telle quelle.
    static readonly Lazy<bool> windowsZip = new(() =>
    {
        const int DefaultIcon = 15;
        var value = new System.Text.StringBuilder(512);
        int length = value.Capacity;
        if (AssocQueryString(0, DefaultIcon, ".zip", null, value, ref length) != 0)
            return false;
        string icon = value.ToString();
        return icon.Contains("zipfldr.dll", StringComparison.OrdinalIgnoreCase)
            || icon.Contains("imageres.dll", StringComparison.OrdinalIgnoreCase);
    });

    internal static bool DrawsArchive(string ext) => ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) && windowsZip.Value;

    // ---- dossiers personnels (aucun accès disque : chemins demandés au shell une fois) -----------------------
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    static readonly Lazy<Dictionary<string, FolderKind>> known = new(() =>
    {
        var map = new Dictionary<string, FolderKind>(StringComparer.OrdinalIgnoreCase);
        void Add(string path, FolderKind kind)
        {
            if (path.Length > 0)
                map[Path.TrimEndingDirectorySeparator(path)] = kind;
        }
        Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), FolderKind.Desktop);
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), FolderKind.Document);
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), FolderKind.Picture);
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), FolderKind.Music);
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), FolderKind.Video);
        var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        if (SHGetKnownFolderPath(ref downloads, 0x4000 /* sans vérification */, IntPtr.Zero, out var pointer) == 0)
            Add(Marshal.PtrToStringUni(pointer) ?? "", FolderKind.Download);
        Marshal.FreeCoTaskMem(pointer);
        return map;
    });

    internal static FolderKind? Known(string path) =>
        known.Value.TryGetValue(Path.TrimEndingDirectorySeparator(path), out var kind) ? kind : null;
}
