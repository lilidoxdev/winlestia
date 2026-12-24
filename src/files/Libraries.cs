// Bibliothèques de Windows : chaque fichier .library-ms du profil donne la liste des vrais dossiers qu'elle réunit.
// Fichiers montre ces dossiers eux-mêmes (page Places.Libraries), jamais une vue fusionnée.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace WinlestiaFiles;

internal sealed record Library(string Name, IReadOnlyList<string> Folders);

internal static class Libraries
{
    // Remplacé au banc.
    internal static string Root = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Libraries");

    internal static List<Library> Read()
    {
        try
        {
            return Directory.EnumerateFiles(Root, "*.library-ms").Select(f =>
                new Library(NameOf(Path.GetFileNameWithoutExtension(f)), Folders(f)))
                .Where(l => l.Folders.Count > 0).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
    }

    internal static List<string> Folders(string file)
    {
        try
        {
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(reader).Descendants().Where(e => e.Name.LocalName == "simpleLocation")
                .Select(e => e.Elements().FirstOrDefault(c => c.Name.LocalName == "url")?.Value.Trim() ?? "").Select(Resolve)
                .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException) { return new(); }
    }

    // « knownfolder:{guid} » ou chemin complet ; tout le reste (recherche, MAPI) est ignoré.
    static string? Resolve(string url) =>
        url.StartsWith("knownfolder:", StringComparison.OrdinalIgnoreCase) ? Guid.TryParse(url[12..], out var id)
        ? VirtualFolders.KnownFolder(id) : null
        : Path.IsPathFullyQualified(url) ? url.TrimEnd('\\') : null;

    // Les bibliothèques d'origine ont un nom de fichier anglais dans toutes les langues.
    static string NameOf(string file) => file switch
    {
        "Documents" => L.T("sb.documents"),
        "Pictures" => L.T("sb.pictures"),
        "Music" => L.T("sb.music"),
        "Videos" => L.T("sb.videos"),
        _ => file
    };
}
