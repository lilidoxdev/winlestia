// language: C# 12, file: FileNameSanitizer.cs, target: Windows 11 / .NET 8, noms de fichiers reçus d'un téléphone (Winlestia Link)
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
namespace PanneauxGlass.Link;

// Un nom reçu du réseau est hostile par défaut : un seul segment, aucun caractère interdit, aucun nom réservé de Windows.
internal static class FileNameSanitizer
{
    const int MaxLength = 150;
    static readonly string[] Reserved = new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }
        .Concat(Enumerable.Range(1, 9).SelectMany(i => new[] { "COM" + i, "LPT" + i }))
        .Concat(new[] { "COM\u00B9", "COM\u00B2", "COM\u00B3", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3" })
        .ToArray();
    static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    internal static string Clean(string? raw)
    {
        string s = raw ?? "";
        int cut = s.LastIndexOfAny(new[] { '/', '\\' });
        if (cut >= 0)
            s = s[(cut + 1)..];
        var sb = new StringBuilder(s.Length);
        foreach (char ch in Visible(s))
            sb.Append(ch == ':' || Array.IndexOf(Invalid, ch) >= 0 ? '_' : ch);
        s = sb.ToString().TrimStart(' ').TrimEnd(' ', '.');
        if (s.Length == 0)
            return "file";
        int dot = s.IndexOf('.');
        string stem = (dot >= 0 ? s[..dot] : s).TrimEnd(' ');
        if (Reserved.Contains(stem.ToUpperInvariant(), StringComparer.Ordinal))
            s = "_" + s;
        if (s.Length > MaxLength)
        {
            string ext = Path.GetExtension(s);
            if (ext.Length > 20)
                ext = "";
            s = s[..(MaxLength - ext.Length)].TrimEnd(' ', '.') + ext;
        }
        return s;
    }

    // Retire ce qui ne se voit pas mais change la lecture (contrôles, sens d'écriture, ZWJ, sauts de ligne). Parcours par
    // point de code : les caractères hors du plan de base (émojis) restent entiers.
    internal static string Visible(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
            if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))
                sb.Append(rune.ToString());
        return sb.ToString();
    }

    // "a.txt" -> "a (2).txt" pour n = 2.
    internal static string Numbered(string name, int n)
    {
        if (n <= 1)
            return name;
        string ext = Path.GetExtension(name), stem = name[..(name.Length - ext.Length)];
        return stem + " (" + n + ")" + ext;
    }

    // Crée le fichier sans jamais écraser un existant (CreateNew est atomique : pas de course entre deux transferts).
    internal static FileStream CreateUnique(string directory, string cleanName, out string path)
    {
        Directory.CreateDirectory(directory);
        for (int n = 1; n < 10000; n++)
        {
            string candidate = Path.Combine(directory, Numbered(cleanName, n));
            try
            {
                var fs = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
                path = candidate;
                return fs;
            }
            catch (IOException) when (File.Exists(candidate)) { }
        }
        throw new IOException("Trop de fichiers portant le même nom.");
    }

    const string PartPrefix = "winlestia-recv-";

    // Restes d'une réception interrompue : seuls les noms exacts que CreatePart écrit sont supprimés, jamais le .part d'un autre
    // programme. Un fichier encore ouvert est laissé.
    internal static void RemoveLeftoverParts(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
                return;
            foreach (string path in Directory.EnumerateFiles(directory, PartPrefix + "*.part"))
            {
                string name = Path.GetFileName(path);
                if (name.Length != PartPrefix.Length + 37 || !Guid.TryParseExact(name.AsSpan(PartPrefix.Length, 32), "N", out _))
                    continue;
                try
                {
                    File.Delete(path);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Fichier de travail d'une réception : marqué avant le premier octet, renommé seulement une fois complet et vérifié.
    internal static FileStream CreatePart(string directory, out string path, out bool marked)
    {
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, PartPrefix + Guid.NewGuid().ToString("N") + ".part");
        new FileStream(path, FileMode.CreateNew).Dispose();
        marked = MarkFromInternet(path);
        return new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
    }

    // Renomme sans jamais écraser ; en cas de collision, essaie le nom numéroté suivant. Le flux Zone.Identifier suit le fichier.
    internal static string MoveToUnique(string source, string directory, string cleanName)
    {
        for (int n = 1; n < 10000; n++)
        {
            string candidate = Path.Combine(directory, Numbered(cleanName, n));
            try
            {
                File.Move(source, candidate, false);
                return candidate;
            }
            catch (IOException) when (File.Exists(candidate) || Directory.Exists(candidate)) { }
        }
        throw new IOException("Trop de fichiers portant le même nom.");
    }

    // « Mark of the Web » : Windows et les applications traitent alors le fichier comme venant d'Internet. Sans flux alternatifs
    // (FAT32, exFAT, certains partages) ou en cas de refus, le fichier reçu est gardé tel quel.
    internal static bool MarkFromInternet(string path)
    {
        try
        {
            File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }
}
