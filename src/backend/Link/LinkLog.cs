// language: C# 12, file: LinkLog.cs, target: Windows 11 / .NET 8, journal de diagnostic de Winlestia Link (link.log, taille plafonnée)
using System;
using System.IO;
using System.Text;
namespace PanneauxGlass.Link;

// Une ligne horodatée par décision. Jamais de clé privée, de contenu de fichier ni de paquet complet : seulement des champs courts
// (identifiants, adresses, types de paquets). Aucune minuterie : chaque appel ajoute une ligne, au-delà du plafond le fichier
// devient link.old.log (un seul exemplaire conservé). Toute erreur d'écriture est avalée : le journal ne doit jamais gêner la liaison.
internal sealed class LinkLog
{
    internal const long DefaultMaxBytes = 1L << 20;
    // Verrou commun : deux services successifs (redémarrage) écrivent dans le même fichier.
    static readonly object gate = new();
    readonly string file, old;
    readonly long maxBytes;
    long length = -1;

    internal string FilePath => file;
    internal string OldFilePath => old;

    internal LinkLog(string dir, long maxBytes = DefaultMaxBytes)
    {
        file = Path.Combine(dir, "link.log");
        old = Path.Combine(dir, "link.old.log");
        this.maxBytes = Math.Max(256, maxBytes);
    }

    // Limite un champ venu du réseau : une seule ligne, sans contrôle, 80 caractères au plus.
    internal static string Clip(string? text, int max = 80)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var sb = new StringBuilder(Math.Min(text.Length, max));
        foreach (char c in text)
        {
            if (sb.Length >= max)
            {
                sb.Append('…');
                break;
            }
            sb.Append(char.IsControl(c) ? ' ' : c);
        }
        return sb.ToString();
    }

    internal void Write(string category, string message)
    {
        string line = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + category + "] " + message + Environment.NewLine;
        try
        {
            lock (gate)
            {
                if (length < 0)
                    length = File.Exists(file) ? new FileInfo(file).Length : 0;
                int bytes = Encoding.UTF8.GetByteCount(line);
                if (length > 0 && length + bytes > maxBytes)
                {
                    File.Move(file, old, true);
                    length = 0;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.AppendAllText(file, line, new UTF8Encoding(false));
                length += bytes;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            length = -1;
        }
    }

    internal void Error(string category, string what, Exception ex)
        => Write(category, what + " : " + ex.GetType().Name + " " + Clip(ex.Message, 160));
}
