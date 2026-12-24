// Icônes et miniatures du shell. Les requêtes n'existent que pour les conteneurs réalisés (ShellImage se lie au DataContext, annule au
// changement de liaison/déchargement).
// Un petit pool de threads STA (BelowNormal) les sert, dernier lot d'abord ; les résultats deviennent des BitmapSource figés postés à
// l'interface en priorité Background.
// Deux caches LRU à budget d'octets (miniatures, icônes). Pas de minuteur : les workers inactifs bloquent sur un Monitor. Reset()
// (masquage résident) vide les caches et termine les threads.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

internal static partial class Thumbs
{
    // ---- native ----------------------------------------------------------------------------------------------
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbitmap);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct SIZE
    {
        public int cx, cy;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint attrs; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string type;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attributes,
        ref SHFILEINFO info, uint size, uint flags);
    [DllImport("shell32.dll", PreserveSig = true)] static extern int SHGetImageList(int list, ref Guid riid, out IntPtr imageList);
    [DllImport("comctl32.dll")] static extern IntPtr ImageList_GetIcon(IntPtr list, int index, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

    const int SIIGBF_BIGGERSIZEOK = 1, SIIGBF_ICONONLY = 4, SIIGBF_THUMBNAILONLY = 8;
    const uint SHGFI_SYSICONINDEX = 0x4000, SHGFI_USEFILEATTRIBUTES = 0x10, SHGFI_ICON = 0x100, SHGFI_OVERLAYINDEX = 0x40;

    // ---- public surface ----------------------------------------------------------------------------------------
    internal static double Dpi = 1.0;                        // posé par la fenêtre (tailles tenant compte du DPI)
    internal static int Pending;                              // requêtes en cours, pour la mesure
    internal static int Shown;

    internal sealed class Req
    {
        internal string Path = "", Key = "", Ext = ""; internal bool Dir, Thumb; internal int Px;
        internal long Batch, Seq; internal volatile bool Cancelled; internal Action<BitmapSource?> Done = null!;
    }

    // Tailles : seau SHIL pour les icônes (16/32/48/256), taille en pixels demandée pour les miniatures.
    internal static int IconBucket(double dips)
    {
        double px = dips * Dpi;
        return px <= 16 ? 16 : px <= 32 ? 32 : px <= 48 ? 48 : 256;
    }
    internal static int ThumbPx(double dips) => (int)Math.Clamp(Math.Round(dips * Dpi), 96, dips > ViewZoom.Large ? 256 : 128);

    static bool PerPath(string ext) => ext is ".exe" or ".ico" or ".lnk" or ".url" or ".scr" or ".msi" or ".appref-ms" or ".cur" or ".ani";

    // Clé de cache de l'image qu'un élément afficherait ; c'est la même clé sous laquelle le worker stocke.
    internal static string KeyOf(FileItem item, string ext, bool thumb, int px) =>
        item.IsDir ? "p:" + item.FullPath + "|" + px + "|" + FolderIcons.Stamp
        : FolderIcons.DrawsArchive(ext) ? "a:" + px + "|" + FolderIcons.Stamp
        : PerPath(ext) ? "p:" + item.FullPath + "|" + px
        : thumb && !ThumbBlocked(ext) ? "t:" + item.FullPath + "|" + px
        : "e:" + ext + "|" + px;

    internal static BitmapSource? TryGet(string key) => (key[0] == 't' ? thumbCache : iconCache).Get(key);

    internal static Req? Request(FileItem item, string ext, bool thumb, int px, string key, Action<BitmapSource?> done)
    {
        var r = new Req
        {
            Path = item.FullPath,
            Ext = ext,
            Dir = item.IsDir,
            Thumb = thumb && key[0] == 't',
            Px = px,
            Key = key,
            Done = done,
            Batch = Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 50),
            Seq = Interlocked.Increment(ref seq)
        };
        Interlocked.Increment(ref Pending);
        lock (queue)
        {
            if (queue.Count > 512)
                queue.RemoveAll(q => { if (!q.Cancelled) return false; Interlocked.Decrement(ref Pending); return true; });
            queue.Add(r);
            if (workers == null)
                StartWorkers();
            Monitor.Pulse(queue);
        }
        return r;
    }

    // Masquage résident / fermeture d'onglet : tout oublier et laisser les threads se terminer (ils repartent à la requête suivante).
    internal static void Reset()
    {
        lock (queue)
        {
            foreach (var r in queue)
            {
                r.Cancelled = true;
                Interlocked.Decrement(ref Pending);
            }
            queue.Clear();
            if (workers != null)
            {
                workers.Stop = true;
                workers = null;
            }
            Monitor.PulseAll(queue);
        }
        thumbCache.Clear();
        iconCache.Clear();
        lock (thumbFail)
        {
            thumbFail.Clear();
            thumbOk.Clear();
        }
    }

    // ---- thread pool -------------------------------------------------------------------------------------------
    sealed class WorkerSet
    {
        internal volatile bool Stop;
    }
    static readonly List<Req> queue = new();
    static WorkerSet? workers;
    static long seq;

    static void StartWorkers()
    {
        var set = workers = new WorkerSet();
        int n = Math.Clamp(Environment.ProcessorCount / 4, 2, 3);
        for (int i = 0; i < n; i++)
        {
            var t = new Thread(() => Work(set)) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Winlestia thumbs" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
    }

    // Dernier lot d'abord (ce que l'utilisateur vient de faire défiler), le plus ancien d'abord au sein d'un lot (de haut en bas).
    static Req? Next()
    {
        Req? best = null;
        for (int i = queue.Count - 1; i >= 0; i--)
        {
            if (i >= queue.Count)
                // défensif : ne jamais indexer au-delà d'une file qui a rétréci (les appelants tiennent le verrou, ceinture et
                // bretelles)
                continue;
            var q = queue[i];
            if (q.Cancelled)
            {
                queue.RemoveAt(i);
                Interlocked.Decrement(ref Pending);
                continue;
            }
            if (best == null || q.Batch > best.Batch || (q.Batch == best.Batch && q.Seq < best.Seq))
                best = q;
        }
        if (best != null)
            queue.Remove(best);
        return best;
    }

    static void Work(WorkerSet set)
    {
        while (true)
        {
            Req? r = null;
            lock (queue)
            {
                while (!set.Stop && (r = Next()) == null)
                    Monitor.Wait(queue);
                if (set.Stop)
                {
                    // le rendu WPF des dossiers a pu créer un Dispatcher sur ce thread
                    Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
                    return;
                }
            }
            if (r == null)
                continue;
            BitmapSource? bmp = null;
            try
            {
                if (!r.Cancelled)
                    bmp = Load(r);
            }
            catch (Exception)
            {
                // Vignette illisible : l'icône générique reste affichée, sans journal par fichier.
            }
            var req = r;
            var result = bmp;
            Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                int left = Interlocked.Decrement(ref Pending);
                if (!req.Cancelled)
                {
                    Interlocked.Increment(ref Shown);
                    req.Done(result);
                }
                if (left == 0 && Perf.Enabled)
                    Perf.Log($"icons settled {Perf.SinceProcess():F0} ms since process start (shown {Shown})");
            });
        }
    }

    // ---- chargement (thread de travail) ----
    static BitmapSource? Load(Req r)
    {
        BitmapSource? bmp = null;
        if (!r.Dir && FolderIcons.DrawsArchive(r.Ext))
        {
            bmp = FolderIcons.Get(r.Thumb ? IconBucketFor(r.Px) : r.Px, FolderKind.Archive, false);
            iconCache.Put(r.Key, bmp, 0);
            return bmp;
        }
        if (r.Thumb)
        {
            long t0 = Stopwatch.GetTimestamp();
            bmp = Factory(r.Path, r.Px, SIIGBF_THUMBNAILONLY);
            if (Perf.Enabled)
                Perf.Log($"thumb {r.Path} ok={bmp != null} {Perf.Ms(t0):F1} ms");
            NoteThumb(r.Ext, bmp != null);
            if (bmp != null)
            {
                thumbCache.Put(r.Key, bmp);
                return bmp;
            }
        }
        if (r.Dir)
            return Folder(r);
        int bucket = r.Thumb ? IconBucketFor(r.Px) : r.Px;
        bool unique = PerPath(r.Ext);
        if (unique)
            bmp = Factory(r.Path, bucket, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK);
        if (bmp == null)
            bmp = Generic(r.Ext, bucket);
        if (bmp != null)
            // les images génériques sont comptées une seule fois, sous leur index d'icône
            (r.Key[0] == 't' ? thumbCache : iconCache).Put(r.Key, bmp, unique ? -1 : 0);
        return bmp;
    }

    static int IconBucketFor(int thumbPx) => thumbPx <= 48 ? 48 : 256;

    // Dossiers : notre dessin, sauf icône choisie par l'utilisateur ou un logiciel (celle du shell).
    static BitmapSource Folder(Req r)
    {
        var known = FolderIcons.Known(r.Path);
        FolderKind? kind = known ?? FolderKind.Normal;
        bool link = false, local = !r.Path.StartsWith(@"\\");
        try
        {
            var info = new DirectoryInfo(r.Path);
            var attributes = info.Attributes;
            link = local && (attributes & FileAttributes.ReparsePoint) != 0 && info.LinkTarget != null;
            // Windows ne lit desktop.ini que dans un dossier « lecture seule » ou « système ».
            if ((attributes & (FileAttributes.ReadOnly | FileAttributes.System)) != 0)
                kind = FolderArt.Choose(FolderArt.ReadIni(r.Path), known);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Dossier illisible ou disparu : dossier simple.
        }
        BitmapSource? bmp = null;
        if (kind == null)
            bmp = Factory(r.Path, r.Px, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK);
        bool ownSize = bmp != null;
        if (bmp == null)
        {
            var overlay = local ? Overlay(r.Path, r.Px) : null;
            bmp = FolderIcons.Get(r.Px, kind ?? FolderKind.Normal, link && overlay == null);
            if (overlay != null)
            {
                bmp = Compose(bmp, overlay, r.Px);
                ownSize = true;
            }
        }
        // nos images partagées sont déjà tenues par FolderIcons : alias
        iconCache.Put(r.Key, bmp, ownSize ? -1 : 0);
        return bmp;
    }

    // Superposition du shell (raccourci, partage, synchronisation) : image seule, à poser sur notre dossier.
    static BitmapSource? Overlay(string path, int px)
    {
        var info = new SHFILEINFO();
        if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_OVERLAYINDEX) == IntPtr.Zero)
            return null;
        if (info.hIcon != IntPtr.Zero)
            DestroyIcon(info.hIcon);
        int overlay = (info.iIcon >> 24) & 0xFF;
        if (overlay == 0)
            return null;
        IntPtr list = ImageList(px);
        if (list == IntPtr.Zero)
            return null;
        // IImageList::GetOverlayImage (32e entrée de la table virtuelle).
        var method = Marshal.GetDelegateForFunctionPointer<GetOverlayImage>(
            Marshal.ReadIntPtr(Marshal.ReadIntPtr(list), 31 * IntPtr.Size));
        return method(list, overlay, out int index) == 0 ? FromList(list, index) : null;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetOverlayImage(IntPtr self, int overlay, out int index);

    static BitmapSource Compose(BitmapSource folder, BitmapSource overlay, int px)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(folder, new Rect(0, 0, px, px));
            dc.DrawImage(overlay, new Rect(0, 0, px, px));
        }
        var bitmap = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    static IntPtr ImageList(int bucket)
    {
        int shil = bucket <= 16 ? 1 : bucket <= 32 ? 0 : bucket <= 48 ? 2 : 4;   // SMALL, LARGE, EXTRALARGE, JUMBO
        var iid = new Guid("46eb5926-582e-4017-9fdf-e8998daa0950");              // IImageList
        lock (imageLists)
        {
            if (!imageLists.TryGetValue(shil, out var list))
            {
                if (SHGetImageList(shil, ref iid, out list) != 0 || list == IntPtr.Zero)
                    return IntPtr.Zero;
                imageLists[shil] = list;
            }
            return list;
        }
    }

    static BitmapSource? FromList(IntPtr list, int index)
    {
        IntPtr icon = ImageList_GetIcon(list, index, 0);
        if (icon == IntPtr.Zero)
            return null;
        try
        {
            var bmp = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze();
            return bmp;
        }
        finally { DestroyIcon(icon); }
    }

    // Image standard d'une extension : aucun accès disque (USEFILEATTRIBUTES), un bitmap par index d'icône système.
    static BitmapSource? Generic(string ext, int bucket)
    {
        var info = new SHFILEINFO();
        string probe = "file" + (ext.Length > 0 ? ext : ".");
        if (SHGetFileInfo(probe, 0x80u, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(),
            SHGFI_SYSICONINDEX | SHGFI_USEFILEATTRIBUTES) == IntPtr.Zero)
            return null;
        string key = "i:" + info.iIcon + "|" + bucket;
        var hit = iconCache.Get(key);
        if (hit != null)
            return hit;
        IntPtr list = ImageList(bucket);
        var bmp = list == IntPtr.Zero ? null : FromList(list, info.iIcon);
        if (bmp != null)
            iconCache.Put(key, bmp);
        return bmp;
    }
}
