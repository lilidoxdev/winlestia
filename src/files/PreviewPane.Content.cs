// Lecture du contenu d'un aperçu, hors du thread d'interface. Aucun fichier n'est gardé ouvert (partage lecture/écriture/
// suppression, fermeture immédiate) ; rien n'est exécuté ; les fichiers réseau ou « en ligne seulement » ne sont jamais lus.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using StorageFile = Windows.Storage.StorageFile;
using InMemoryRandomAccessStream = Windows.Storage.Streams.InMemoryRandomAccessStream;

namespace WinlestiaFiles;

public enum PreviewKind
{
    Icon, Image, Text, Pdf, Audio, Video, Zip, Folder, Missing
}
public enum PreviewAvailability
{
    Local, Cloud, Network
}

public sealed class PreviewData
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public string TypeName { get; set; } = "";
    public string Summary { get; set; } = "";                // sous le nom
    public PreviewKind Kind
    {
        get; set;
    }
    public PreviewAvailability Availability
    {
        get; set;
    }
    public ImageSource? Image
    {
        get; set;
    }
    public string? Text
    {
        get; set;
    }                        // texte, ou liste du contenu d'un dossier / d'une archive
    public string? Note
    {
        get; set;
    }                        // état : abîmé, trop grand, en ligne seulement...
    public bool CanMeasure
    {
        get; set;
    }
    public List<(string Label, string Value)> Details { get; } = new();
}

public sealed record FolderTotals(long Files, long Folders, long Bytes, long Denied);
public sealed record ZipSummary(int Files, int Folders, long Bytes, IReadOnlyList<string> Names);

public static partial class PreviewContent
{
    public const int TextBytes = 64 * 1024, TextLines = 400, LineChars = 400, ListMax = 60;
    const long MaxPdfBytes = 150L << 20, MaxImageBytes = 512L << 20, MaxImagePixels = 250_000_000;

    static readonly HashSet<string> Images = Set(".jpg .jpeg .jfif .png .gif .bmp .tif .tiff .ico .webp .heic .heif .avif .jxr");
    static readonly HashSet<string> Audios = Set(".mp3 .wav .flac .m4a .aac .ogg .opus .wma .aif .aiff .mid");
    static readonly HashSet<string> Videos = Set(".mp4 .mkv .avi .mov .wmv .webm .m4v .mpg .mpeg .3gp");
    static readonly HashSet<string> Texts = Set(".txt .md .log .csv .tsv .json .jsonc .xml .xaml .yml .yaml .toml .ini .cfg .conf .env "
        + ".cs .csproj .sln .c .h .cpp .hpp .java .kt .go .rs .py .rb .php .pl .lua .swift .js .mjs .cjs .jsx .ts .tsx .css .scss "
        + ".less .html .htm .xhtml .svg .vue .svelte .sql .sh .bat .cmd .ps1 .psm1 .psd1 .vbs .reg .qml .gradle .props .targets "
        + ".gitignore .gitattributes .editorconfig .dockerfile .srt .vtt .tex .rst");

    static HashSet<string> Set(string list) => new(list.Split(' '), StringComparer.OrdinalIgnoreCase);

    public static PreviewKind Classify(string path)
    {
        string ext = System.IO.Path.GetExtension(path);
        return Images.Contains(ext) ? PreviewKind.Image : Audios.Contains(ext) ? PreviewKind.Audio
            : Videos.Contains(ext) ? PreviewKind.Video : Texts.Contains(ext) ? PreviewKind.Text
            : ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? PreviewKind.Pdf
            : ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) ? PreviewKind.Zip : PreviewKind.Icon;
    }

    // Hors ligne, rappel à l'ouverture, rappel à l'accès aux données : lire ce fichier le téléchargerait.
    public static PreviewAvailability AvailabilityOf(string path, FileAttributes attributes)
    {
        if (((int)attributes & (0x1000 | 0x40000 | 0x400000)) != 0)
            return PreviewAvailability.Cloud;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return PreviewAvailability.Network;
        try
        {
            string? root = System.IO.Path.GetPathRoot(path);
            if (root is { Length: >= 2 } && root[1] == ':' && new DriveInfo(root).DriveType == DriveType.Network)
                return PreviewAvailability.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException) { }
        return PreviewAvailability.Local;
    }

    static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);

    // ---- texte -----------------------------------------------------------------------------------------------

    /// <summary>Décode le début d'un fichier ; null si le contenu n'est pas du texte.</summary>
    public static (string Text, string Encoding)? Decode(byte[] bytes, int count, bool cut)
    {
        var data = bytes.AsSpan(0, count);
        if (data.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
            return (Encoding.UTF8.GetString(data.Slice(3)), "UTF-8");
        if (data.StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 }))
            return (Encoding.UTF32.GetString(data.Slice(4)), "UTF-32 LE");
        if (data.StartsWith(new byte[] { 0xFF, 0xFE }))
            return (Encoding.Unicode.GetString(data.Slice(2)), "UTF-16 LE");
        if (data.StartsWith(new byte[] { 0xFE, 0xFF }))
            return (Encoding.BigEndianUnicode.GetString(data.Slice(2)), "UTF-16 BE");
        int even = 0, odd = 0;
        for (int i = 0; i < count; i++)
            if (bytes[i] == 0)
            {
                if ((i & 1) == 0)
                    even++;
                else
                    odd++;
            }
        if (even + odd > 0)
        {
            if (odd > count / 8 && even == 0)
                return (Encoding.Unicode.GetString(data), "UTF-16 LE");
            if (even > count / 8 && odd == 0)
                return (Encoding.BigEndianUnicode.GetString(data), "UTF-16 BE");
            return null;
        }
        try
        {
            // flush:false quand la lecture a été coupée : une séquence incomplète à la fin n'est pas une erreur.
            var decoder = new UTF8Encoding(false, true).GetDecoder();
            var chars = new char[count + 1];
            int n = decoder.GetChars(bytes, 0, count, chars, 0, !cut);
            return (new string(chars, 0, n), "UTF-8");
        }
        catch (DecoderFallbackException)
        {
            return (CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(data), "Windows-1252");
        }
    }

    // Lignes et longueurs bornées : un fichier minifié d'une seule ligne figerait la mise en page.
    public static (string Text, bool Cut) Clip(string text)
    {
        var sb = new StringBuilder();
        bool cut = false;
        using var reader = new StringReader(text);
        int lines = 0;
        while (reader.ReadLine() is { } line)
        {
            if (lines++ == TextLines)
            {
                cut = true;
                break;
            }
            if (line.Length > LineChars)
            {
                line = line.Substring(0, LineChars) + "…";
                cut = true;
            }
            sb.Append(line.Replace("\t", "    ")).Append('\n');
            if (sb.Length > 24_000)
            {
                cut = true;
                break;
            }
        }
        return (sb.ToString().TrimEnd('\n'), cut);
    }

    public static (string? Text, string? Encoding, bool Cut) ReadHead(string path)
    {
        var buffer = new byte[TextBytes];
        int count;
        bool more;
        using (var stream = Open(path))
        {
            count = stream.ReadAtLeast(buffer, buffer.Length, false);
            more = stream.Length > count;
        }
        if (Decode(buffer, count, more) is not { } decoded)
            return (null, null, false);
        var clip = Clip(decoded.Text);
        return (clip.Text, decoded.Encoding, more || clip.Cut);
    }

    // ---- images et PDF ---------------------------------------------------------------------------------------

    /// <summary>Image réduite à <paramref name="max"/> pixels au plus, orientation EXIF appliquée, première image d'un GIF.</summary>
    public static (BitmapSource Image, int Width, int Height) DecodeImage(string path, int max)
    {
        using var stream = Open(path);
        if (stream.Length > MaxImageBytes)
            throw new NotSupportedException("size");
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        int width = frame.PixelWidth, height = frame.PixelHeight, orientation = Orientation(frame);
        if ((long)width * height > MaxImagePixels)
            throw new NotSupportedException("size");
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        if (Math.Max(width, height) > max)
        {
            if (width >= height)
                image.DecodePixelWidth = max;
            else
                image.DecodePixelHeight = max;
        }
        image.EndInit();
        image.Freeze();
        BitmapSource result = Orient(image, orientation);
        return orientation >= 5 ? (result, height, width) : (result, width, height);
    }

    static int Orientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata meta)
                foreach (var query in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}" })
                    if (meta.ContainsQuery(query) && meta.GetQuery(query) is ushort value)
                        return value;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException
            or System.Runtime.InteropServices.COMException)
        {
        }
        return 1;
    }

    static BitmapSource Orient(BitmapSource source, int orientation)
    {
        var (angle, flip) = orientation switch
        {
            2 => (0, true),
            3 => (180, false),
            4 => (180, true),
            5 => (90, true),
            6 => (90, false),
            7 => (270, true),
            8 => (270, false),
            _ => (0, false)
        };
        if (angle == 0 && !flip)
            return source;
        var group = new TransformGroup();
        group.Children.Add(new RotateTransform(angle));
        if (flip)
            group.Children.Add(new ScaleTransform(-1, 1));
        var turned = new TransformedBitmap(source, group);
        turned.Freeze();
        return turned;
    }

    static async Task<(BitmapSource Image, uint Pages)> RenderPdf(string path, int max, CancellationToken ct)
    {
        byte[] bytes;
        using (var stream = Open(path))
        {
            if (stream.Length > MaxPdfBytes)
                throw new NotSupportedException("size");
            bytes = new byte[stream.Length];
            await stream.ReadExactlyAsync(bytes, ct);
        }
        using var input = new MemoryStream(bytes).AsRandomAccessStream();
        var document = await PdfDocument.LoadFromStreamAsync(input).AsTask(ct);
        using var page = document.GetPage(0);
        using var output = new InMemoryRandomAccessStream();
        var size = page.Size;
        double scale = max / Math.Max(1, Math.Max(size.Width, size.Height));
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, size.Width * scale),
            DestinationHeight = (uint)Math.Max(1, size.Height * scale)
        };
        await page.RenderToStreamAsync(output, options).AsTask(ct);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = output.AsStream();
        image.EndInit();
        image.Freeze();
        return (image, document.PageCount);
    }

    // ---- archives et dossiers --------------------------------------------------------------------------------

    public static ZipSummary SummarizeZip(string path, CancellationToken ct = default)
    {
        using var stream = Open(path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        int files = 0, folders = 0;
        long bytes = 0;
        var names = new List<string>();
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                folders++;
            else
            {
                files++;
                bytes += Math.Max(0, entry.Length);
                if (names.Count < ListMax)
                    names.Add(entry.FullName.Length > 120 ? "…" + entry.FullName[^119..] : entry.FullName);
            }
        }
        return new ZipSummary(files, folders, bytes, names);
    }

    static readonly EnumerationOptions Flat = new() { IgnoreInaccessible = false, AttributesToSkip = 0 };

    /// <summary>Nombre et taille, sous-dossiers compris, sans suivre les jonctions ni les liens. N'ouvre aucun fichier.</summary>
    public static FolderTotals Measure(IEnumerable<string> paths, IProgress<FolderTotals>? progress, CancellationToken ct)
    {
        long files = 0, folders = 0, bytes = 0, denied = 0, last = Environment.TickCount64;
        var stack = new Stack<DirectoryInfo>();
        foreach (var path in paths.Select(Links.Exact))
        {
            if (Directory.Exists(path))
                stack.Push(new DirectoryInfo(path));
            else if (File.Exists(path))
            {
                files++;
                bytes += new FileInfo(path).Length;
            }
        }
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (var info in stack.Pop().EnumerateFileSystemInfos("*", Flat))
                {
                    ct.ThrowIfCancellationRequested();
                    if (info is DirectoryInfo sub)
                    {
                        folders++;
                        if (!Links.Closed(sub))
                            stack.Push(sub);
                    }
                    else
                    {
                        files++;
                        bytes += ((FileInfo)info).Length;
                    }
                    if (progress != null && Environment.TickCount64 - last > 200)
                    {
                        last = Environment.TickCount64;
                        progress.Report(new FolderTotals(files, folders, bytes, denied));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                denied++;
            }
        }
        return new FolderTotals(files, folders, bytes, denied);
    }

    // ---- chargement d'un élément -----------------------------------------------------------------------------

    public static async Task<PreviewData> LoadAsync(string path, int px, CancellationToken ct)
    {
        string name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path));
        var data = new PreviewData { Path = path, Name = name.Length > 0 ? name : path };
        FileSystemInfo info;
        bool dir;
        try
        {
            var attributes = File.GetAttributes(path);
            dir = (attributes & FileAttributes.Directory) != 0;
            info = dir ? new DirectoryInfo(path) : new FileInfo(path);
            data.Availability = AvailabilityOf(path, attributes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            data.Kind = PreviewKind.Missing;
            data.Note = PreviewText.T(ex is FileNotFoundException or DirectoryNotFoundException ? "missing" : "unreadable");
            return data;
        }
        string ext = dir ? "" : info.Extension;
        data.Kind = dir ? PreviewKind.Folder : Classify(path);
        data.TypeName = dir ? L.T("type.folder")
            : ext.Length > 1 ? L.T("type.fileext", ext.Substring(1).ToUpperInvariant()) : L.T("type.file");
        long length = dir ? 0 : ((FileInfo)info).Length;
        data.Summary = dir ? data.TypeName : data.TypeName + " · " + L.Bytes(length);
        BasicDetails(data, info, dir, length);

        bool readable = data.Availability == PreviewAvailability.Local;
        if (dir)
        {
            data.CanMeasure = true;
            data.Image = await Sta(() => FolderImage(px), ct);
            // Lister un dossier distant ne télécharge aucun contenu, mais peut traîner : le bouton « Calculer » reste le seul accès.
            if (data.Availability == PreviewAvailability.Network)
                data.Note = PreviewText.T("network");
            else
                List(data, (DirectoryInfo)info, ct);
            return data;
        }
        if (!readable)
        {
            data.Note = PreviewText.T(data.Availability == PreviewAvailability.Cloud ? "cloud" : "network");
            data.Image = await Sta(() => TypeIcon(ext), ct);
            data.Kind = PreviewKind.Icon;
            return data;
        }
        try
        {
            switch (data.Kind)
            {
                case PreviewKind.Image:
                    var picture = await Task.Run(() => DecodeImage(path, px), ct);
                    data.Image = picture.Image;
                    Add(data, "d.dimensions", picture.Width + " × " + picture.Height);
                    data.Summary += " · " + picture.Width + " × " + picture.Height;
                    break;
                case PreviewKind.Pdf:
                    var pdf = await RenderPdf(path, px, ct);
                    data.Image = pdf.Image;
                    Add(data, "d.content", pdf.Pages + " page" + (pdf.Pages > 1 ? "s" : ""));
                    data.Summary += " · " + pdf.Pages + " page" + (pdf.Pages > 1 ? "s" : "");
                    break;
                case PreviewKind.Text:
                    var head = ReadHead(path);
                    if (head.Text == null)
                        data.Note = PreviewText.T("binary");
                    else
                    {
                        data.Text = head.Text;
                        data.Summary += " · " + head.Encoding;
                        data.Note = head.Text.Length == 0 ? PreviewText.T("emptyfile") : head.Cut ? PreviewText.T("truncated") : null;
                    }
                    break;
                case PreviewKind.Zip:
                    var zip = SummarizeZip(path, ct);
                    data.Text = string.Join("\n", zip.Names) + (zip.Files > zip.Names.Count
                        ? "\n" + PreviewText.T("more", zip.Files - zip.Names.Count) : "");
                    string content = PreviewText.T("zipsum", zip.Files, L.Bytes(zip.Bytes));
                    Add(data, "d.content", content);
                    data.Summary = content;
                    break;
                case PreviewKind.Audio:
                case PreviewKind.Video:
                    await MediaDetails(data, ct);
                    break;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            // Fichier abîmé, verrouillé, codec absent, mémoire insuffisante : un état clair, jamais un plantage.
            data.Note = PreviewText.T(data.Kind switch
            {
                PreviewKind.Image => ex is NotSupportedException { Message: "size" } or OutOfMemoryException ? "hugeimage" : "badimage",
                PreviewKind.Pdf => ex is NotSupportedException ? "hugepdf" : ex.HResult == unchecked((int)0x8007052B) ? "lockedpdf"
                : "badpdf",
                PreviewKind.Zip => "badzip",
                _ => "unreadable"
            });
        }
        if (data.Image == null && data.Text == null)
            data.Image = await Sta(() => Shell(path, px, data.Kind is not (PreviewKind.Zip or PreviewKind.Text)) ?? TypeIcon(ext), ct);
        return data;
    }

    static void Add(PreviewData data, string label, string value) => data.Details.Add((PreviewText.T(label), value));

    static void BasicDetails(PreviewData data, FileSystemInfo info, bool dir, long length)
    {
        Add(data, "d.name", data.Name);
        Add(data, "d.type", data.TypeName);
        if (!dir)
            Add(data, "d.size", L.Bytes(length));
        try
        {
            Add(data, "d.created", L.DateTime(info.CreationTime));
            Add(data, "d.modified", L.DateTime(info.LastWriteTime));
            Add(data, "d.accessed", L.DateTime(info.LastAccessTime));
        }
        catch (Exception ex) when (ex is IOException or ArgumentOutOfRangeException) { }
        Add(data, "d.location", System.IO.Path.GetDirectoryName(System.IO.Path.TrimEndingDirectorySeparator(data.Path)) ?? data.Path);
        if (data.Availability != PreviewAvailability.Local)
            Add(data, "d.availability", PreviewText.T(data.Availability == PreviewAvailability.Cloud ? "a.cloud" : "a.network"));
    }

    static void List(PreviewData data, DirectoryInfo folder, CancellationToken ct)
    {
        try
        {
            var names = new List<string>();
            int total = 0;
            foreach (var entry in folder.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true }))
            {
                ct.ThrowIfCancellationRequested();
                if (total++ < ListMax)
                    names.Add(entry is DirectoryInfo ? entry.Name + "\\" : entry.Name);
                if (total >= 20_000)
                    break;
            }
            names.Sort((a, b) => a.EndsWith('\\') != b.EndsWith('\\') ? (a.EndsWith('\\') ? -1 : 1)
                : StringComparer.CurrentCultureIgnoreCase.Compare(a, b));
            if (total == 0)
                data.Note = PreviewText.T("emptyfolder");
            else
                data.Text = string.Join("\n", names) + (total > names.Count ? "\n" + PreviewText.T("more", total - names.Count) : "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            data.Note = PreviewText.T("unreadable");
        }
    }

    static async Task MediaDetails(PreviewData data, CancellationToken ct)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(System.IO.Path.GetFullPath(data.Path)).AsTask(ct);
            TimeSpan duration;
            if (data.Kind == PreviewKind.Video)
            {
                var video = await file.Properties.GetVideoPropertiesAsync().AsTask(ct);
                duration = video.Duration;
                if (video.Width > 0)
                    Add(data, "d.dimensions", video.Width + " × " + video.Height);
            }
            else
                duration = (await file.Properties.GetMusicPropertiesAsync().AsTask(ct)).Duration;
            if (duration > TimeSpan.Zero)
            {
                string text = duration.ToString(duration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
                Add(data, "d.duration", text);
                data.Summary += " · " + text;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            // Propriétés illisibles : l'aperçu reste, sans durée.
        }
    }
}
