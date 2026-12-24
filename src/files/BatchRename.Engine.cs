// Moteur du renommage groupé : pur (aucun accès disque hormis le prédicat « existe » fourni), donc testable.
// Ordre des règles : remplacement -> casse -> préfixe/suffixe -> numéro -> date.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace WinlestiaFiles;

public enum RenameCase
{
    Keep, Lower, Upper, Title, Sentence
}
public enum RenamePlace
{
    None, Before, After
}
public enum RenameStatus
{
    Unchanged, Ok, Empty, InvalidChars, Reserved, TooLong, Duplicate, Exists, BadRegex, Timeout
}

public sealed record RenameOptions
{
    public string Find { get; init; } = "";
    public string Replace { get; init; } = "";
    public bool UseRegex
    {
        get; init;
    }
    public bool MatchCase
    {
        get; init;
    }
    public string Prefix { get; init; } = "";
    public string Suffix { get; init; } = "";
    public RenamePlace Number
    {
        get; init;
    }
    public int Start { get; init; } = 1;
    public int Step { get; init; } = 1;
    public int Digits { get; init; } = 1;                    // zéros à gauche : largeur minimale
    public RenameCase Case
    {
        get; init;
    }
    public RenamePlace Date
    {
        get; init;
    }                   // date de modification, aaaa-MM-jj
    public string Separator { get; init; } = " ";            // entre le nom et le numéro ou la date
    public bool IncludeExtension
    {
        get; init;
    }              // faux : l'extension est conservée telle quelle
}

public sealed record RenameSource(string Path, bool IsDirectory, DateTime Modified);
public sealed record RenameItem(string OldPath, string NewPath, string OldName, string NewName, RenameStatus Status)
{
    public bool IsError => Status > RenameStatus.Ok;
}
public sealed record RenamePair(string OldPath, string NewPath);

public static class BatchRenameEngine
{
    public const int MaxName = 255, MaxPath = 259;
    static readonly TimeSpan RegexLimit = TimeSpan.FromMilliseconds(200);
    const StringComparison Fs = StringComparison.OrdinalIgnoreCase;

    public static IReadOnlyList<RenameItem> Preview(IReadOnlyList<RenameSource> sources, RenameOptions o, Func<string, bool> exists,
        CancellationToken ct = default)
    {
        Regex? regex = null;
        RenameStatus? broken = null;
        if (o.UseRegex && o.Find.Length > 0)
        {
            try
            {
                regex = new Regex(o.Find, (o.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant,
                    RegexLimit);
            }
            catch (ArgumentException) { broken = RenameStatus.BadRegex; }
        }

        var items = new RenameItem[sources.Count];
        long number = o.Start;
        for (int i = 0; i < sources.Count; i++, number += o.Step)
        {
            ct.ThrowIfCancellationRequested();
            var s = sources[i];
            string full = Path.TrimEndingDirectorySeparator(s.Path);
            string dir = Path.GetDirectoryName(full) ?? "", old = Path.GetFileName(full), name = old;
            var status = broken ?? RenameStatus.Ok;
            if (status == RenameStatus.Ok)
            {
                try
                {
                    name = Compose(old, s, o, regex, number);
                }
                catch (RegexMatchTimeoutException)
                {
                    // Un motif qui s'emballe s'emballerait pour chaque nom : inutile de payer le délai N fois.
                    broken = RenameStatus.Timeout;
                    status = RenameStatus.Timeout;
                }
            }
            string target = string.Equals(name, old, StringComparison.Ordinal) ? full : Path.Join(dir, name);
            if (status == RenameStatus.Ok)
                status = name == old ? RenameStatus.Unchanged : Check(name, target);
            items[i] = new RenameItem(full, target, old, name, status);
        }
        MarkConflicts(items, exists, ct);
        return items;
    }

    static string Compose(string old, RenameSource s, RenameOptions o, Regex? regex, long number)
    {
        string ext = s.IsDirectory || o.IncludeExtension ? "" : Path.GetExtension(old);
        if (ext.Length == old.Length)
            ext = "";                                        // « .gitignore » : un nom, pas une extension
        string stem = old.Substring(0, old.Length - ext.Length);
        if (regex != null)
            stem = regex.Replace(stem, o.Replace);
        else if (o.Find.Length > 0 && !o.UseRegex)
            stem = stem.Replace(o.Find, o.Replace, o.MatchCase ? StringComparison.Ordinal : Fs);
        var culture = CultureInfo.CurrentCulture;
        stem = o.Case switch
        {
            RenameCase.Lower => stem.ToLower(culture),
            RenameCase.Upper => stem.ToUpper(culture),
            RenameCase.Title => culture.TextInfo.ToTitleCase(stem.ToLower(culture)),
            RenameCase.Sentence => stem.Length == 0 ? stem : char.ToUpper(stem[0], culture) + stem.Substring(1).ToLower(culture),
            _ => stem
        };
        stem = o.Prefix + stem + o.Suffix;
        if (o.Number != RenamePlace.None)
            stem = Join(stem, number.ToString("D" + Math.Clamp(o.Digits, 1, 12), CultureInfo.InvariantCulture), o.Number, o.Separator);
        if (o.Date != RenamePlace.None)
            stem = Join(stem, s.Modified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), o.Date, o.Separator);
        return stem + ext;
    }

    static string Join(string stem, string part, RenamePlace place, string separator) =>
        stem.Length == 0 ? part : place == RenamePlace.Before ? part + separator + stem : stem + separator + part;

    static RenameStatus Check(string name, string target)
    {
        if (name.Trim().Length == 0 || name is "." or "..")
            return RenameStatus.Empty;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name[^1] is '.' or ' ')
            return RenameStatus.InvalidChars;
        if (IsReserved(name))
            return RenameStatus.Reserved;
        return name.Length > MaxName || target.Length > MaxPath ? RenameStatus.TooLong : RenameStatus.Ok;
    }

    public static bool IsReserved(string name)
    {
        int dot = name.IndexOf('.');
        string stem = (dot < 0 ? name : name.Substring(0, dot)).TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && "0123456789¹²³".Contains(stem[3]);
    }

    static void MarkConflicts(RenameItem[] items, Func<string, bool> exists, CancellationToken ct)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var targets = items.GroupBy(i => i.NewPath, comparer).ToDictionary(g => g.Key, g => g.Count(), comparer);
        // Les chemins libérés : éléments qui changent réellement de nom.
        var leaving = new HashSet<string>(items.Where(i => i.Status == RenameStatus.Ok).Select(i => i.OldPath), comparer);
        for (int k = 0; k < items.Length; k++)
        {
            ct.ThrowIfCancellationRequested();
            var i = items[k];
            if (i.Status != RenameStatus.Ok)
                continue;
            if (targets[i.NewPath] > 1)
                items[k] = i with
                {
                    Status = RenameStatus.Duplicate
                };
            else if (!string.Equals(i.OldPath, i.NewPath, Fs) && !leaving.Contains(i.NewPath) && exists(i.NewPath))
                items[k] = i with
                {
                    Status = RenameStatus.Exists
                };
        }
    }

    public static bool CanApply(IReadOnlyList<RenameItem> items) =>
        items.Any(i => i.Status == RenameStatus.Ok) && !items.Any(i => i.IsError);

    /// <summary>Renommages à exécuter l'un après l'autre : chaque cible est libre au moment de son tour. Les permutations passent
    /// par un nom temporaire. Liste vide si l'aperçu n'est pas applicable.</summary>
    public static IReadOnlyList<RenamePair> Plan(IReadOnlyList<RenameItem> items, Func<string, bool>? exists = null)
    {
        var steps = new List<RenamePair>();
        if (!CanApply(items))
            return steps;
        var comparer = StringComparer.OrdinalIgnoreCase;
        // Les plus profonds d'abord : renommer un dossier n'invalide pas un chemin encore à traiter.
        foreach (var level in items.Where(i => i.Status == RenameStatus.Ok).GroupBy(i => Depth(i.OldPath)).OrderByDescending(g => g.Key))
        {
            var pending = level.ToDictionary(i => i.OldPath, i => i.NewPath, comparer);
            var order = level.Select(i => i.OldPath).ToList();
            var last = new List<RenamePair>();
            var done = new HashSet<string>(comparer);
            foreach (var start in order)
            {
                if (done.Contains(start))
                    continue;
                // Chaîne a -> b -> c : on la suit jusqu'au bout, puis on renomme à rebours.
                var chain = new List<string>();
                var seen = new HashSet<string>(comparer);
                string? at = start;
                while (at != null && !done.Contains(at) && seen.Add(at))
                {
                    chain.Add(at);
                    string next = pending[at];
                    at = !string.Equals(next, at, Fs) && pending.ContainsKey(next) ? next : null;
                }
                if (at != null && seen.Contains(at))
                {
                    // Boucle (forcément fermée sur le départ, les cibles étant uniques).
                    string temp = TempName(chain[0], exists);
                    steps.Add(new RenamePair(chain[0], temp));
                    for (int k = chain.Count - 1; k >= 1; k--)
                        steps.Add(new RenamePair(chain[k], pending[chain[k]]));
                    last.Add(new RenamePair(temp, pending[chain[0]]));
                }
                else
                    for (int k = chain.Count - 1; k >= 0; k--)
                        steps.Add(new RenamePair(chain[k], pending[chain[k]]));
                done.UnionWith(chain);
            }
            steps.AddRange(last);
        }
        return steps;
    }

    /// <summary>Découpe le plan en lots dont toutes les sources existent au moment de les mettre en file (un IFileOperation par
    /// lot) : un lot sans permutation, deux avec.</summary>
    public static IReadOnlyList<IReadOnlyList<RenamePair>> Phases(IReadOnlyList<RenamePair> steps)
    {
        var phases = new List<IReadOnlyList<RenamePair>>();
        var batch = new List<RenamePair>();
        var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in steps)
        {
            // Source produite dans ce lot, ou placée sous un dossier qui vient d'y être renommé.
            if (Lineage(step.OldPath).Any(created.Contains))
            {
                phases.Add(batch);
                batch = new List<RenamePair>();
                created.Clear();
            }
            batch.Add(step);
            created.Add(step.NewPath);
        }
        if (batch.Count > 0)
            phases.Add(batch);
        return phases;
    }

    static IEnumerable<string> Lineage(string path)
    {
        for (string? p = path; !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
            yield return p;
    }

    static int Depth(string path) => path.Count(c => c is '\\' or '/');

    static string TempName(string path, Func<string, bool>? exists)
    {
        string dir = Path.GetDirectoryName(path) ?? "";
        string temp;
        do
            temp = Path.Join(dir, "~wl-" + Guid.NewGuid().ToString("N").Substring(0, 10) + Path.GetExtension(path));
        while (exists?.Invoke(temp) == true);
        return temp;
    }
}
