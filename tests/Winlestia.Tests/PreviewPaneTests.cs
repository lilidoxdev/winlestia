using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public sealed class PreviewPaneTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("wl-preview-").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    string Put(string name, byte[] bytes)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
    static Task<PreviewData> Load(string path) => PreviewContent.LoadAsync(path, 400, CancellationToken.None);

    [Fact]
    public void Encodages_detectes()
    {
        static (string Text, string Encoding)? D(byte[] b, bool cut = false) => PreviewContent.Decode(b, b.Length, cut);
        Assert.Equal(("é", "UTF-8"), D(Encoding.UTF8.GetBytes("é"))!.Value);
        Assert.Equal(("é", "Windows-1252"), D(new byte[] { 0xE9 })!.Value);
        Assert.Equal(("ab", "UTF-16 LE"), D(new byte[] { 0xFF, 0xFE, 97, 0, 98, 0 })!.Value);
        Assert.Equal(("ab", "UTF-16 LE"), D(new byte[] { 97, 0, 98, 0 })!.Value);
        Assert.Equal(("a", "UTF-8"), D(new byte[] { 97, 0xC3 }, true)!.Value);       // coupé au milieu d'un caractère
        Assert.Null(D(new byte[] { 1, 0, 0, 0, 5, 9, 0, 0 }));
    }

    [Fact]
    public async Task Texte_long_tronque_et_fichier_libre()
    {
        var path = Put("gros.log", Encoding.UTF8.GetBytes(new string('x', 3_000_000)));
        var data = await Load(path);
        Assert.Equal(PreviewKind.Text, data.Kind);
        Assert.True(data.Text!.Length <= PreviewContent.LineChars + 1);
        Assert.NotNull(data.Note);
        File.Move(path, path + ".bak");
        File.Delete(path + ".bak");
    }

    [Fact]
    public async Task Html_reste_du_texte()
    {
        var data = await Load(Put("p.svg", Encoding.UTF8.GetBytes("<svg><script>alert(1)</script></svg>")));
        Assert.Equal(PreviewKind.Text, data.Kind);
        Assert.Contains("<script>", data.Text);
        Assert.Null(data.Image);
    }

    static byte[] Picture(int w, int h, BitmapEncoder encoder, BitmapMetadata? meta = null)
    {
        var source = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, new byte[w * h * 3], w * 3);
        encoder.Frames.Add(BitmapFrame.Create(source, null, meta, null));
        var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    [Fact]
    public void Image_reduite_orientee_et_fichier_libre()
    {
        var meta = new BitmapMetadata("jpg");
        meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        var path = Put("photo.jpg", Picture(800, 400, new JpegBitmapEncoder(), meta));
        var (image, width, height) = PreviewContent.DecodeImage(path, 200);
        Assert.Equal((400, 800), (width, height));
        Assert.Equal((100, 200), (image.PixelWidth, image.PixelHeight));
        Assert.True(image.IsFrozen);
        File.Delete(path);
        // jamais agrandie
        Assert.Equal(10, PreviewContent.DecodeImage(Put("p.png", Picture(10, 6, new PngBitmapEncoder())), 200).Image.PixelWidth);
    }

    [Theory]
    [InlineData("a.png")]
    [InlineData("a.pdf")]
    [InlineData("a.zip")]
    public async Task Fichier_abime_etat_clair(string name)
    {
        var data = await Load(Put(name, Encoding.ASCII.GetBytes("ceci n'est pas un fichier valide")));
        Assert.False(string.IsNullOrEmpty(data.Note));
    }

    [Fact]
    public async Task Disparu_binaire_zip_et_dossier()
    {
        Assert.Equal(PreviewKind.Missing, (await Load(Path.Combine(dir, "rien"))).Kind);
        Assert.NotNull((await Load(Put("b.txt", new byte[] { 1, 0, 0, 0, 2, 0, 0, 0 }))).Note);

        Directory.CreateDirectory(Path.Combine(dir, "s", "t"));
        File.WriteAllBytes(Path.Combine(dir, "s", "t", "f"), new byte[1234]);
        var totals = PreviewContent.Measure(new[] { Path.Combine(dir, "s") }, null, CancellationToken.None);
        Assert.Equal(new FolderTotals(1, 1, 1234, 0), totals);
        Assert.Throws<OperationCanceledException>(() => PreviewContent.Measure(new[] { dir }, null, new CancellationToken(true)));

        var zipPath = Path.Combine(dir, "z.zip");
        ZipFile.CreateFromDirectory(Path.Combine(dir, "s"), zipPath);
        var zip = PreviewContent.SummarizeZip(zipPath);
        Assert.Equal((1, 1234L), (zip.Files, zip.Bytes));
        File.Delete(zipPath);
        var folder = await Load(Path.Combine(dir, "s"));
        Assert.True(folder.CanMeasure);
        Assert.Contains("t\\", folder.Text);
    }

    [Fact]
    public void En_ligne_seulement_et_reseau()
    {
        Assert.Equal(PreviewAvailability.Cloud, PreviewContent.AvailabilityOf(@"C:\x", (FileAttributes)0x400000));
        Assert.Equal(PreviewAvailability.Cloud, PreviewContent.AvailabilityOf(@"C:\x", FileAttributes.Offline));
        Assert.Equal(PreviewAvailability.Network, PreviewContent.AvailabilityOf(@"\\srv\p\x", FileAttributes.Normal));
        Assert.Equal(PreviewAvailability.Local, PreviewContent.AvailabilityOf(Path.GetTempPath(), FileAttributes.Normal));
    }

    [Fact]
    public async Task Un_fichier_hors_ligne_n_est_pas_lu()
    {
        var path = Put("n.txt", Encoding.UTF8.GetBytes("secret"));
        File.SetAttributes(path, FileAttributes.Offline);
        var data = await Load(path);
        Assert.Null(data.Text);
        Assert.Equal(PreviewAvailability.Cloud, data.Availability);
    }
}
