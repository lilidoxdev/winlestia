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
        foreach (char ch in s)
        {
            if (char.GetUnicodeCategory(ch) == UnicodeCategory.Format)
                continue;
            sb.Append(ch < 32 || ch == ':' || Array.IndexOf(Invalid, ch) >= 0 ? '_' : ch);
        }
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
}
