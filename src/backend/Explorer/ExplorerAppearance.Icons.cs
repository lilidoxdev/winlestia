// ExplorerAppearance : génération des icônes de dossier natives.

using System;
using System.IO;
using System.Collections.Generic;
using M = System.Windows.Media;
using B = System.Windows.Media.Imaging;

namespace PanneauxGlass;

internal sealed partial class ExplorerAppearance
{
    internal static void DrawIcon(string path, string hex, string kind) => DrawIcon(path, hex, FolderArt.KindOf(kind), true);
    // Même dessin que l'application Fichiers (FolderArt), en plusieurs tailles.
    static void DrawIcon(string path, string hex, FolderKind kind, bool dark)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var images = new List<byte[]>();
        int[] sizes = { 256, 128, 104, 96, 68, 64, 48, 40, 32, 24, 20, 16 };
        var accentColour = (M.Color)M.ColorConverter.ConvertFromString(hex);
        // Rendu WPF sur un thread STA jetable : son Dispatcher est arrêté avec lui.
        var bitmaps = new List<B.BitmapSource>();
        Exception? failure = null;
        var render = new System.Threading.Thread(() =>
        {
            try
            {
                foreach (int size in sizes)
                    bitmaps.Add(FolderArt.Render(size, kind, accentColour, dark));
            }
            catch (Exception ex) { failure = ex; }
            finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        render.SetApartmentState(System.Threading.ApartmentState.STA);
        render.Start();
        render.Join();
        if (failure != null)
            throw new IOException("Dessin d'icône impossible : " + failure.Message, failure);
        for (int n = 0; n < sizes.Length; n++)
        {
            int size = sizes[n];
            using var memory = new MemoryStream();
            var straight = new B.FormatConvertedBitmap(bitmaps[n], M.PixelFormats.Bgra32, null, 0);
            if (size == 256)
            {
                var png = new B.PngBitmapEncoder();
                png.Frames.Add(B.BitmapFrame.Create(straight));
                png.Save(memory);
            }
            else
            {
                var pixels = new byte[size * size * 4];
                straight.CopyPixels(pixels, size * 4, 0);
                using var dib = new BinaryWriter(memory, System.Text.Encoding.UTF8, true);
                int maskStride = ((size + 31) / 32) * 4;
                dib.Write(40);
                dib.Write(size);
                dib.Write(size * 2);
                dib.Write((ushort)1);
                dib.Write((ushort)32);
                dib.Write(0);
                dib.Write(size * size * 4 + maskStride * size);
                for (int i = 0; i < 4; i++)
                    dib.Write(0);
                for (int y = size - 1; y >= 0; y--)
                    dib.Write(pixels, y * size * 4, size * 4);
                for (int y = size - 1; y >= 0; y--)
                {
                    var mask = new byte[maskStride];
                    for (int x = 0; x < size; x++)
                        if (pixels[(y * size + x) * 4 + 3] == 0)
                            mask[x / 8] |= (byte)(128 >> (x % 8));
                    dib.Write(mask);
                }
            }
            images.Add(memory.ToArray());
        }
        using var output = File.Create(path);
        using var writer = new BinaryWriter(output);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            writer.Write((byte)(sizes[i] % 256));
            writer.Write((byte)(sizes[i] % 256));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(images[i].Length);
            writer.Write(offset);
            offset += images[i].Length;
        }
        foreach (var image in images)
            writer.Write(image);
    }
}
