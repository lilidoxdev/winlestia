// language: C# 12, file: CatalogueRules.cs, target: Windows 11 / .NET 8, décisions pures du catalogue d'applications
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PanneauxGlass;

// Isolées du service pour être testables sans Store, sans disque réel ni dispatcher.
internal static class CatalogueRules
{
    // Seules les cibles absolues avec extension sont jugées : un URI, un "shell:" ou un chemin relatif ne prouve jamais l'absence.
    internal static bool TargetGone(string target)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(target)
                || target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
                || target.Contains("://")
                || target.StartsWith(@"\\", StringComparison.Ordinal)
                || !Path.IsPathRooted(target)
                || Path.GetExtension(target).Length == 0)
                return false;
            return !File.Exists(target) && !Directory.Exists(target);
        }
        catch { return false; }
    }
    // Le doublon se juge aussi parmi les entrées retenues dans le même lot : la surveillance peut voir deux fois le même raccourci.
    internal static List<Entry> NewEntries(IEnumerable<Entry> existing, IEnumerable<Entry> found)
    {
        var known = new List<Entry>(existing);
        var added = new List<Entry>();
        foreach (var entry in found)
        {
            if (known.Exists(x => x.Id == entry.Id || (x.Section == entry.Section && x.Name.Equals(entry.Name,
                StringComparison.OrdinalIgnoreCase))))
                continue;
            known.Add(entry);
            added.Add(entry);
        }
        return added;
    }
    // Un dossier supprimé emporte ses descendants ; le séparateur final évite de confondre "C:\A" et "C:\AB".
    internal static bool IsUnderDeleted(string target, IEnumerable<string> deleted)
    {
        foreach (var d in deleted)
            if (target.Equals(d, StringComparison.OrdinalIgnoreCase)
                || target.StartsWith(d + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
    // -1 = lecture impossible ou première mesure : aucune conclusion tant qu'il n'y a pas deux mesures valides.
    internal static bool PackagesChanged(int previous, int current) => previous >= 0 && current >= 0 && current != previous;
    internal static bool NeedsInventory(bool packagesChanged, bool missingChanged, int missingCount)
        => packagesChanged || (missingChanged && missingCount > 0);

    // Programmes vus en fenêtre : les installeurs, assistants, processus d'aide et programmes système n'ont pas leur place dans l'espace.
    static readonly Regex NoiseFile = new(
        @"^(unins\d*|uninst(all(er)?)?|setup\w*|install(er)?|.*(web|crash|browser|render|gpu)?helper.*|.*crash.*(report|handler|pad).*|" +
        @".*updater?|update|elevate|msiexec|explorer|cmd|powershell|pwsh|conhost|dllhost|rundll32|regsvr32|werfault|wscript|cscript|" +
        @"applicationframehost|searchhost|shellhost|startmenuexperiencehost|shellexperiencehost|textinputhost|systemsettings|" +
        @"taskmgr|mmc|python\w*|dotnet|java\w*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static bool IsNoiseFile(string path) => NoiseFile.IsMatch(Path.GetFileNameWithoutExtension(path) ?? "");
    // Programme lancé par l'utilisateur, portable ou non : exe absolu hors Windows, hors WindowsApps (couvert par shell:AppsFolder),
    // hors shell lui-même et hors bruit.
    internal static bool IsLaunchedCandidate(string? path, string windowsDir, string selfPath)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || path.StartsWith(@"\\", StringComparison.Ordinal)
            || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return false;
        if (windowsDir.Length > 0 && path.StartsWith(windowsDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase))
            return false;
        if (path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, selfPath, StringComparison.OrdinalIgnoreCase))
            return false;
        return !IsNoiseFile(path) && !CatalogueWatchRules.IsExcludedName(Path.GetFileNameWithoutExtension(path));
    }
    // Processus d'aide enregistré avant que la règle d'ajout ne l'exclue : masqué à la lecture, jamais effacé. Un favori ou un
    // renommage prouve que l'utilisateur y tient.
    internal static bool IsSavedHelper(Entry entry, bool userChosen)
        => !userChosen && entry.Id.StartsWith("dock:", StringComparison.Ordinal)
            && entry.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && (IsNoiseFile(entry.Target) || CatalogueWatchRules.IsExcludedName(Path.GetFileNameWithoutExtension(entry.Target)));
    // Nouvelles entrées « dock:<chemin> » (même identité que PersistDockEntry) ; le doublon se juge sur la cible résolue, l'id ou le nom
    // d'application, aussi dans le lot, et les entrées masquées ne reviennent pas.
    internal static List<Entry> LaunchedEntries(IEnumerable<Entry> existing, IEnumerable<(string Path, string Name)> seen,
        ISet<string> hidden, string windowsDir, string selfPath)
    {
        var known = existing.ToList();
        var targets = new HashSet<string>(known.Select(x => x.Target), StringComparer.OrdinalIgnoreCase);
        var added = new List<Entry>();
        foreach (var item in seen)
        {
            if (!IsLaunchedCandidate(item.Path, windowsDir, selfPath) || targets.Contains(item.Path)
                || hidden.Contains("dock:" + item.Path))
                continue;
            string name = CatalogueWatchRules.CleanName(string.IsNullOrWhiteSpace(item.Name) ? Path.GetFileNameWithoutExtension(item.Path)
                : item.Name);
            if (name.Length == 0 || CatalogueWatchRules.IsExcludedName(name))
                continue;
            var entry = new Entry
            {
                Id = "dock:" + item.Path,
                Name = name,
                Target = item.Path,
                IconPath = item.Path,
                Section = "Applications",
                Category = "Applications"
            };
            if (NewEntries(known, new[] { entry }).Count == 0)
                continue;
            known.Add(entry);
            targets.Add(item.Path);
            added.Add(entry);
        }
        return added;
    }
}
