// Archives .zip vues comme des dossiers (lecture seule) : chemins « C:\x\a.zip\sous\fichier », noms sûrs, encodage, index.
// Logique pure (aucun WPF, aucune traduction) : liée telle quelle dans le projet de tests.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;

namespace WinlestiaFiles;

internal enum ArchiveError
{
    Corrupt, Encrypted, TooManyEntries, Suspicious, NoSpace, Unsafe
}

internal sealed class ArchiveException : Exception
{
    internal ArchiveError Kind
    {
        get;
    }
    internal ArchiveException(ArchiveError kind, Exception? inner = null) : base(kind.ToString(), inner)
    {
        Kind = kind;
    }
}

internal static class ArchivePath
{
    internal static bool IsZipName(string? path) => path != null && path.TrimEnd('\\', '/').EndsWith(".zip",
        StringComparison.OrdinalIgnoreCase);

    static IEnumerable<int> Cuts(string path)
    {
        for (int at = 0; (at = path.IndexOf(".zip", at, StringComparison.OrdinalIgnoreCase)) >= 0; at += 4)
        {
            int end = at + 4;
            if (end == path.Length || path[end] == '\\')
                yield return end;
        }
    }

    // Vrai si le chemin traverse un FICHIER .zip existant ; inner = "" pour la racine de l'archive. Touche le disque.
    internal static bool TrySplit(string? path, out string zip, out string inner)
    {
        zip = inner = "";
        if (path == null)
            return false;
        string p = path.TrimEnd('\\');
        foreach (int end in Cuts(p))
        {
            string head = p[..end];
            if (Directory.Exists(head))
                continue;            // un vrai dossier nommé « x.zip »
            if (!File.Exists(head))
                return false;
            zip = head;
            inner = end < p.Length ? p[(end + 1)..] : "";
            return true;
        }
        return false;
    }

    // Vrai si un segment en .zip n'est pas un dossier (archive présente ou disparue) : ne doit JAMAIS partir vers explorer.exe.
    internal static bool Names(string path)
    {
        string p = path.TrimEnd('\\');
        return Cuts(p).Any(end => !Directory.Exists(p[..end]));
    }

    internal static bool IsInside(string? path) => TrySplit(path, out _, out var inner) && inner.Length > 0;
}

internal static class ArchiveNames
{
    // Une entrée « a/a/a/... » de 64 Ko décrirait 32 000 dossiers : au-delà de ces bornes, elle est refusée.
    internal const int MaxPath = 1024, MaxDepth = 64;

    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"
    };

    static bool SafeSegment(string s)
    {
        if (s.Length == 0 || s.Length > 255 || s == ".." || s[^1] is '.' or ' ')
            return false;
        foreach (char c in s)
            if (c < 32 || c is '<' or '>' or ':' or '"' or '|' or '?' or '*' or '/' or '\\')
                return false;          // « : » couvre les lecteurs et les flux NTFS (ADS)
        int dot = s.IndexOf('.');
        return !Reserved.Contains((dot < 0 ? s : s[..dot]).TrimEnd(' '));
    }

    // Nom d'entrée -> chemin relatif sûr « a\b » ; null = refusé (absolu, sortant, réservé...).
    internal static string? Normalize(string entry)
    {
        string e = entry.Replace('\\', '/');
        if (e.Length is 0 or > MaxPath || e[0] == '/')
            return null;
        var parts = e.TrimEnd('/').Split('/').Where(p => p != ".").ToArray();
        return parts.Length is > 0 and <= MaxDepth && parts.All(SafeSegment) ? string.Join('\\', parts) : null;
    }

    // Nom de dossier tiré du nom de l'archive : toujours un segment sûr (« ...zip » donnerait « .. », « CON.zip » un périphérique).
    internal static string FolderName(string zip)
    {
        string name = new string(Path.GetFileNameWithoutExtension(zip).Select(c => c < 32 || "<>:\"|?*/\\".Contains(c) ? '_' : c)
            .ToArray()).TrimEnd('.', ' ');
        if (name.Length > 0 && !SafeSegment(name))
            name = "_" + name;
        return SafeSegment(name) ? name : "Archive";
    }

    // Dossier d'extraction : enfant direct de parent, vérifié après normalisation par Windows.
    internal static string Destination(string parent, string zip)
    {
        Links.Demand(parent);
        string root = Path.GetFullPath(parent).TrimEnd('\\'), full = Path.GetFullPath(Path.Combine(root + "\\", FolderName(zip)));
        if (Path.GetFileName(full).Length == 0
            || !string.Equals(Path.GetDirectoryName(full)?.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase))
            throw new ArchiveException(ArchiveError.Unsafe);
        return File.Exists(full) ? ArchiveExtractor.Unique(full) : full;
    }

    // Noms sans drapeau UTF-8 : page de codes OEM de la machine (850 en France, 437 aux États-Unis), comme l'Explorateur.
    internal static Encoding Legacy(int codePage = 0)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        if (codePage == 0)
            codePage = CultureInfo.CurrentCulture.TextInfo.OEMCodePage;
        try
        {
            return Encoding.GetEncoding(codePage > 1 ? codePage : 437);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return Encoding.GetEncoding(437); }
    }
}

// Ordinal = rang de l'entrée dans l'archive (-1 : dossier implicite).
internal sealed record ArchiveEntry(string Path, bool IsDir, long Size, long Compressed, DateTime Modified, bool Encrypted, int Ordinal)
{
    internal string Name => Path[(Path.LastIndexOf('\\') + 1)..];
    internal string Folder => Path.LastIndexOf('\\') is var i && i < 0 ? "" : Path[..i];
}

internal sealed class ArchiveListing
{
    internal const int HardMaxEntries = 200_000;
    // Dossiers implicites (déduits des chemins) : nombre et caractères cumulés, donc mémoire bornée quelle que soit l'archive.
    internal const int MaxFolders = 200_000, MaxFolderChars = 32_000_000;
    internal readonly List<ArchiveEntry> Entries = new();
    internal int Rejected;

    // .NET 8 n'expose pas le chiffrement : bit 0 du drapeau général de l'entrée.
    static readonly FieldInfo? Flags = typeof(ZipArchiveEntry).GetField("_generalPurposeBitFlag",
        BindingFlags.NonPublic | BindingFlags.Instance);

    // .NET décode tous les noms avec la page OEM fournie, même ceux marqués UTF-8 (bit 11) : on repart des octets bruts.
    static readonly FieldInfo? RawName = typeof(ZipArchiveEntry).GetField("_storedEntryNameBytes",
        BindingFlags.NonPublic | BindingFlags.Instance);

    static string NameOf(ZipArchiveEntry e) => Flags?.GetValue(e) is { } v && (Convert.ToInt32(v) & 0x800) != 0
        && RawName?.GetValue(e) is byte[] raw ? Encoding.UTF8.GetString(raw) : e.FullName;

    internal static bool IsEncrypted(ZipArchiveEntry e) => Flags?.GetValue(e) is { } v && (Convert.ToInt32(v) & 1) != 0;

    internal static ZipArchive OpenZip(string zip)
    {
        var stream = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        try
        {
            var archive = new ZipArchive(stream, ZipArchiveMode.Read, false, ArchiveNames.Legacy());
            if (archive.Entries.Count > HardMaxEntries)
            {
                archive.Dispose();
                throw new ArchiveException(ArchiveError.TooManyEntries);
            }
            return archive;
        }
        catch (Exception ex)
        {
            stream.Dispose();
            if (ex is InvalidDataException or ArgumentException or NotSupportedException or OverflowException)
                throw new ArchiveException(ArchiveError.Corrupt, ex);
            throw;
        }
    }

    internal static ArchiveListing Read(string zip, int maxFolders = MaxFolders, int maxFolderChars = MaxFolderChars)
    {
        var result = new ArchiveListing();
        using var archive = OpenZip(zip);
        var dirs = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var explicitDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fresh = new List<string>();
        int ordinal = -1;
        long folderChars = 0;
        foreach (var e in archive.Entries)
        {
            ordinal++;
            string name = NameOf(e);
            string? path = ArchiveNames.Normalize(name);
            if (path == null)
            {
                result.Rejected++;
                continue;
            }
            bool isDir = name.EndsWith('/') || name.EndsWith('\\');
            var time = e.LastWriteTime.DateTime;
            // Du parent vers la racine ; un ancêtre est toujours au moins aussi récent que ses descendants : arrêt au premier à jour.
            fresh.Clear();
            int added = 0;
            long chars = 0;
            for (int i = path.LastIndexOf('\\'); i > 0; i = path.LastIndexOf('\\', i - 1))
            {
                string parent = path[..i];
                bool known = dirs.TryGetValue(parent, out var t);
                if (known && t >= time)
                    break;
                fresh.Add(parent);
                if (known)
                    continue;
                added++;
                chars += parent.Length;
            }
            if (added > 0 && (dirs.Count + added > maxFolders || folderChars + chars > maxFolderChars))
            {
                result.Rejected++;
                continue;
            }
            folderChars += chars;
            foreach (string parent in fresh)
                dirs[parent] = time;
            if (isDir)
            {
                if (explicitDirs.Add(path))
                    result.Entries.Add(new ArchiveEntry(path, true, 0, 0, time, false, ordinal));
            }
            else
                result.Entries.Add(new ArchiveEntry(path, false, e.Length, e.CompressedLength, time, IsEncrypted(e), ordinal));
        }
        foreach (var (path, time) in dirs)
            if (!explicitDirs.Contains(path))
                result.Entries.Add(new ArchiveEntry(path, true, 0, 0, time, false, -1));
        return result;
    }

    internal bool HasFolder(string inner) => inner.Length == 0 || Entries.Exists(e => e.IsDir && string.Equals(e.Path, inner,
        StringComparison.OrdinalIgnoreCase));

    internal IEnumerable<ArchiveEntry> Children(string inner) => Entries.Where(e => string.Equals(e.Folder, inner,
        StringComparison.OrdinalIgnoreCase));

    internal IEnumerable<ArchiveEntry> Under(string inner) => inner.Length == 0 ? Entries : Entries.Where(e => e.Path.StartsWith(
        inner + "\\", StringComparison.OrdinalIgnoreCase));
}
