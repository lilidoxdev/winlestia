// Miniatures et icônes du shell, sur un thread STA propre à la demande : un gestionnaire tiers qui traîne ne bloque personne.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

public static partial class PreviewContent
{
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageFactory
    {
        [PreserveSig] int GetImage(long size, int flags, out IntPtr hbitmap);
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileInfoNative
    {
        public IntPtr hIcon; public int iIcon; public uint attrs; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string type;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IImageFactory factory);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attributes, ref FileInfoNative info, uint size, uint flags);
    [DllImport("shell32.dll", PreserveSig = true)] static extern int SHGetImageList(int list, ref Guid riid, out IntPtr imageList);
    [DllImport("comctl32.dll")] static extern IntPtr ImageList_GetIcon(IntPtr list, int index, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

    static Task<BitmapSource?> Sta(Func<BitmapSource?> work, CancellationToken ct)
    {
        var done = new TaskCompletionSource<BitmapSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.TrySetResult(ct.IsCancellationRequested ? null : work());
            }
            catch (Exception) { done.TrySetResult(null); }     // image indisponible : le volet montre le reste
            finally { Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown(); }
        })
        {
            IsBackground = true,
            Name = "Winlestia preview"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.WaitAsync(ct);
    }

    static BitmapSource FolderImage(int px) => FolderIcons.Get(Math.Min(px, 256), FolderKind.Normal, false);

    // Miniature (ou, à défaut, rien : l'appelant prend l'icône du type).
    static BitmapSource? Shell(string path, int px, bool thumbnail)
    {
        if (!thumbnail)
            return null;
        var iid = typeof(IImageFactory).GUID;
        if (SHCreateItemFromParsingName(System.IO.Path.GetFullPath(path), IntPtr.Zero, ref iid, out var factory) != 0)
            return null;
        IntPtr handle = IntPtr.Zero;
        try
        {
            if (factory.GetImage(((long)px << 32) | (uint)px, 8 /* THUMBNAILONLY */, out handle) != 0 || handle == IntPtr.Zero)
                return null;
            var bitmap = Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        finally
        {
            if (handle != IntPtr.Zero)
                DeleteObject(handle);
            Marshal.ReleaseComObject(factory);
        }
    }

    // Icône associée à l'extension, sans toucher au fichier (USEFILEATTRIBUTES).
    static BitmapSource? TypeIcon(string ext)
    {
        if (FolderIcons.DrawsArchive(ext))
            return FolderIcons.Get(256, FolderKind.Archive, false);
        var info = new FileInfoNative();
        if (SHGetFileInfo("file" + (ext.Length > 0 ? ext : "."), 0x80, ref info, (uint)Marshal.SizeOf<FileInfoNative>(),
            0x4000 | 0x10) == IntPtr.Zero)
            return null;
        var iid = new Guid("46eb5926-582e-4017-9fdf-e8998daa0950");     // IImageList, taille « jumbo »
        if (SHGetImageList(4, ref iid, out var list) != 0)
            return null;
        IntPtr icon = ImageList_GetIcon(list, info.iIcon, 0);
        if (icon == IntPtr.Zero)
            return null;
        try
        {
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        finally { DestroyIcon(icon); }
    }

    internal static Task<BitmapSource?> IconFor(string path, bool dir, int px, CancellationToken ct) =>
        Sta(() => dir ? FolderImage(px) : TypeIcon(System.IO.Path.GetExtension(path)), ct);
}
