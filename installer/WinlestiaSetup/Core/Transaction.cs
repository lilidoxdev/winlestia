// Échange de fichiers avec retour arrière. Tout se passe dans <dossier>\.winlestia-tx, donc sur le même volume :
// new\ (extraction), old\ (versions remplacées), plan.txt (écrit avant le premier déplacement), commit (réussite).
// La fin est atomique : le dossier est renommé en .winlestia-purge-* avant d'être effacé. Un old\ qui n'est pas connu
// comme étant à nous (installation sans manifeste) n'est jamais effacé : recyclé, sinon mis de côté.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WinlestiaSetup;

sealed class Transaction
{
    public const string FolderName = ".winlestia-tx", PurgePrefix = ".winlestia-purge-", AsidePrefix = "Winlestia-anciens-fichiers-";
    readonly string _root, _tx;
    public Transaction(string root) { _root = root; _tx = Path.Combine(root, FolderName); }
    /// <summary>Avant chaque suppression (tests) : numéro d'ordre.</summary>
    public Action<int>? Deleting { get; init; }
    /// <summary>Un old\ non recyclé vient d'être mis de côté ici.</summary>
    public Action<string>? Kept { get; init; }
    int _deleted;

    public string New(string rel) => Path.Combine(_tx, "new", rel);
    public string Old(string rel) => Path.Combine(_tx, "old", rel);
    public string OldRoot => Path.Combine(_tx, "old");
    public string Target(string rel) => Path.Combine(_root, rel);
    public bool Exists => Directory.Exists(_tx);
    string Plan => Path.Combine(_tx, "plan.txt");
    string Mark => Path.Combine(_tx, "commit");
    public bool Committed => File.Exists(Mark);
    string LegacyMark => Path.Combine(_tx, "legacy");
    /// <summary>old\ peut contenir des fichiers de l'utilisateur.</summary>
    public bool Legacy => File.Exists(LegacyMark);
    public bool Planned => File.Exists(Plan);
    public void MarkLegacy()
    {
        Directory.CreateDirectory(_tx);
        using var f = new FileStream(LegacyMark, FileMode.Create);
        f.Flush(true);
    }

    // Mêmes protections que installer/Deploy-Core.ps1 (Test-Protected), sans .venv ni caches Python : ils viennent du paquet.
    static readonly Regex[] Protected =
    {
        new(@"(^|\\)wallpapers(\\|$)", RegexOptions.IgnoreCase),
        new(@"^(Glass-v5\\lyrics|(Winlestia-Terminal|Caelestia-Windows)\\validation[^\\]*)\\", RegexOptions.IgnoreCase),
        new(@"^Winlestia-Terminal\\(backups|clink-download)\\", RegexOptions.IgnoreCase),
        new(@"^Winlestia-Terminal\\(palette\.(json|colors)|install-result\.json)$", RegexOptions.IgnoreCase),
        new(@"\.log$|(^|\\)(catalog\.json|preferences-glass\.json)[^\\]*$", RegexOptions.IgnoreCase),
        new(@"(^|\\)(caelestia\.enabled|clink_settings|taskbar-session\.json|taskbar-state\.json)$", RegexOptions.IgnoreCase),
    };
    public static bool IsProtected(string rel) => Protected.Any(r => r.IsMatch(rel));

    static void Move(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
    }
    static bool There(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>Premier fichier qu'un autre programme tient ouvert, parmi ceux à déplacer.</summary>
    public string? FirstLocked(IEnumerable<string> rels)
    {
        foreach (var rel in rels)
        {
            var path = Target(rel);
            if (!File.Exists(path)) continue;
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, FileAttributes.Normal);
                using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return path; }
        }
        return null;
    }

    public void Apply(IReadOnlyList<string> retire, IReadOnlyList<string> add, Action<int> before)
    {
        var made = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rel in add)
            for (var dir = Path.GetDirectoryName(rel); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
                if (!Directory.Exists(Target(dir))) made.Add(dir);
        var lines = made.Select(d => "D|" + d).Concat(retire.Select(r => "O|" + r)).Concat(add.Select(a => "N|" + a));
        Directory.CreateDirectory(_tx);
        var bytes = Encoding.UTF8.GetBytes(string.Join("\n", lines));
        using (var f = new FileStream(Plan, FileMode.Create)) { f.Write(bytes); f.Flush(true); }
        int n = 0;
        foreach (var rel in retire) { before(n++); if (There(Target(rel))) Move(Target(rel), Old(rel)); }
        foreach (var rel in add) { before(n++); Move(New(rel), Target(rel)); }
    }

    public void Commit()
    {
        using var f = new FileStream(Mark, FileMode.Create);
        f.Flush(true);
    }

    /// <summary>Remet tout en place. Rejouable : chaque opération regarde l'état réel du disque.</summary>
    public void Rollback()
    {
        if (File.Exists(Plan))
        {
            var ops = File.ReadAllLines(Plan, Encoding.UTF8).Where(l => l.Length > 2).Select(l => (l[0], l[2..])).ToList();
            foreach (var (kind, rel) in Enumerable.Reverse(ops))
                if (kind == 'N' && !There(New(rel)) && There(Target(rel))) Move(Target(rel), New(rel));
                else if (kind == 'O' && There(Old(rel))) Move(Old(rel), Target(rel));
            foreach (var (kind, rel) in Enumerable.Reverse(ops))
                if (kind == 'D') RemoveIfEmpty(Target(rel));
        }
        Discard();
    }

    /// <summary>Termine la transaction. Lève IOException, sans rien avoir effacé, si un fichier y est tenu ouvert.</summary>
    public void Discard(bool oldIsOurs = false)
    {
        if (!Directory.Exists(_tx)) return;
        if (!oldIsOurs) SetAside();
        Directory.Move(_tx, Path.Combine(_root, PurgePrefix + Guid.NewGuid().ToString("N")));
        Sweep();
    }

    void SetAside()
    {
        if (!Directory.Exists(OldRoot) || !Directory.EnumerateFiles(OldRoot, "*", SearchOption.AllDirectories).Any()) return;
        var to = Path.Combine(_root, AsidePrefix + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4]);
        Directory.Move(OldRoot, to);
        Kept?.Invoke(to);
    }

    /// <summary>Efface les restes de purge ; ce qui résiste attendra la prochaine fois.</summary>
    public void Sweep()
    {
        if (!Directory.Exists(_root)) return;
        foreach (var dir in new DirectoryInfo(_root).GetDirectories(PurgePrefix + "*"))
            try
            {
                if ((dir.Attributes & FileAttributes.ReparsePoint) == 0) DeleteTree(dir);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Ne suit jamais une jonction ni un lien : seul le lien est retiré.</summary>
    void DeleteTree(DirectoryInfo dir)
    {
        foreach (var entry in dir.GetFileSystemInfos())
        {
            if (entry is DirectoryInfo sub && (sub.Attributes & FileAttributes.ReparsePoint) == 0) { DeleteTree(sub); continue; }
            Deleting?.Invoke(_deleted++);
            if (entry is FileInfo) entry.Attributes = FileAttributes.Normal;
            entry.Delete();
        }
        Deleting?.Invoke(_deleted++);
        dir.Delete();
    }

    /// <summary>Vrai si le chemin sous root traverse (ou est) une jonction ou un lien.</summary>
    public static bool ThroughLink(string root, string rel)
    {
        for (var at = rel; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
        {
            var path = Path.Combine(root, at);
            if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                return true;
        }
        return false;
    }

    public static void RemoveIfEmpty(string dir)
    {
        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }
}
