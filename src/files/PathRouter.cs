// Routage pur de l'argument de ligne de commande : ouvrir dans Winlestia Fichiers (Own) ou passer la main à l'Explorateur.
using System;
using System.IO;

namespace WinlestiaFiles;

internal sealed record RouteDecision(bool IsOwn, string Value, string? Select = null)
{
    internal static RouteDecision Own(string normalizedFullPath, string? select = null) => new(true, normalizedFullPath, select);
    internal static RouteDecision Explorer(string originalArg) => new(false, originalArg);
}

internal static class PathRouter
{
    // La commande enregistrée est "<exe>" "%1" : pour une racine, %1 = C:\ finit par un antislash qui échappe le guillemet fermant, donc
    // l'argument arrive sous la forme  C:"  (ou  \\srv\share" ).
    // Retire UN guillemet fermant orphelin (sans guillemet ouvrant) et rétablit l'antislash de la racine. Tout le reste est renvoyé tel
    // quel.
    internal static string Clean(string? arg)
    {
        string s = arg ?? "";
        string t = s.Trim();
        bool dangling = t.Length > 0 && t[^1] == '"' && t[0] != '"';
        if (dangling)
            t = t[..^1];
        bool drive = t.Length == 2 && t[1] == ':' && char.IsAsciiLetter(t[0]);
        bool unc = dangling && t.StartsWith(@"\\", StringComparison.Ordinal) && !t.EndsWith('\\') && t.Substring(2).Split('\\')
            .Length == 2;
        if (drive && (dangling || t.Length == s.Trim().Length))
            return t + "\\";
        if (unc)
            return t + "\\";
        return dangling ? t : s;
    }

    // « --select <chemin> » (l'argument arrive joint en une seule chaîne).
    internal static bool TrySelect(string? arg, out string target)
    {
        string s = (arg ?? "").Trim();
        target = "";
        if (!s.StartsWith("--select", StringComparison.OrdinalIgnoreCase) || (s.Length > 8 && s[8] != ' '))
            return false;
        target = s[8..].Trim();
        return true;
    }

    static bool IsShell(string v) => v.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
        || v.StartsWith("::{", StringComparison.Ordinal);

    static string Bare(string? arg) => Clean(arg).Trim().Trim('"').Trim();

    // « \\?\C:\x » -> « C:\x » ; « //srv/partage » -> « \\srv\partage ».
    static string Plain(string v)
    {
        if (v.StartsWith("//", StringComparison.Ordinal))
            v = v.Replace('/', '\\');
        if (v.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + v[8..];
        if (v.StartsWith(@"\\?\", StringComparison.Ordinal) && v.Length > 5 && v[5] == ':')
            return v[4..];
        return v;
    }

    static string Trim(string full) => full.Length > (Path.GetPathRoot(full) ?? "").Length ? full.TrimEnd('\\', '/') : full;

    static string Full(string v)
    {
        if (v.Length == 2 && v[1] == ':' && char.IsAsciiLetter(v[0]))
            v += "\\";
        return Trim(Path.GetFullPath(v));
    }

    // Aucune E/S pour un UNC (serveur absent = blocage) : l'onglet charge et signale lui-même.
    internal static RouteDecision Route(string? arg)
    {
        if (TrySelect(arg, out var wanted))
            return RouteSelect(wanted);
        string original = Clean(arg);
        string value = original.Trim().Trim('"').Trim();
        if (value.Length == 0)
            return RouteDecision.Own(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (IsShell(value))
            return VirtualFolders.ResolveShell(value) is { } known ? RouteDecision.Own(known) : RouteDecision.Explorer(original);
        value = Plain(value);
        if (value.StartsWith(@"\\?\", StringComparison.Ordinal) || value.StartsWith(@"\\.\", StringComparison.Ordinal))
            return RouteDecision.Explorer(original);
        try
        {
            string full = Full(value);
            if (VirtualFolders.IsUnc(full))
                return full[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries).Length >= 1
                    ? RouteDecision.Own(full.TrimEnd('\\')) : RouteDecision.Explorer(original);
            // Une archive (présente, disparue ou abîmée) n'est JAMAIS renvoyée à l'Explorateur.
            if (ArchivePath.Names(full))
                return RouteDecision.Own(full);
            // Un fichier n'est jamais confié tel quel à l'Explorateur (il l'exécuterait) : montré sélectionné dans son dossier.
            if (File.Exists(full))
                return RouteSelect(full);
            if (!Directory.Exists(full))
                return RouteDecision.Explorer(original);
            return RouteDecision.Own(full);
        }
        catch
        {
            return ArchivePath.IsZipName(value) ? RouteDecision.Own(value) : RouteDecision.Explorer(original);
        }
    }

    static RouteDecision RouteSelect(string wanted)
    {
        string value = Bare(wanted);
        if (value.Length == 0)
            return Route("");
        if (IsShell(value))
        {
            if (VirtualFolders.ResolveShell(value) is not { } known)
                return RouteDecision.Explorer(Clean(wanted));
            if (known.StartsWith("::", StringComparison.Ordinal))
                return RouteDecision.Own(known);
            value = known;
        }
        try
        {
            string full = Full(Plain(value));
            string? parent = Path.GetDirectoryName(full);
            if (parent != null)
                return RouteDecision.Own(Trim(parent), full);
            return VirtualFolders.IsUnc(full) ? RouteDecision.Own(full)
                : RouteDecision.Own(VirtualFolders.ThisPcId, full);
        }
        catch { return RouteDecision.Explorer(Clean(wanted)); }
    }

    // Posé par l'application : ouvre un emplacement dans Fichiers (vrai = fait).
    internal static Func<string, bool>? OpenInside;

    // « Ouvrir dans l'Explorateur » : la Corbeille reste dans Fichiers, et une archive n'est jamais OUVERTE par l'Explorateur
    // (il la montre seulement sélectionnée dans son dossier).
    internal static void LaunchExplorer(string arg)
    {
        arg = Clean(arg);
        if (string.IsNullOrWhiteSpace(arg))
            return;
        if (TrySelect(arg, out var wanted))
            arg = "/select," + Bare(wanted);
        else if (!arg.StartsWith("/select,", StringComparison.OrdinalIgnoreCase))
        {
            if (VirtualFolders.ResolveShell(arg) == VirtualFolders.RecycleId && OpenInside?.Invoke(VirtualFolders.RecycleId) == true)
                return;
            string v = Bare(arg);
            if (!IsShell(v) && ArchivePath.Names(v))
            {
                if (!ArchivePath.TrySplit(v, out var zip, out _))
                    return;
                arg = "/select," + zip;
            }
        }
        ExplorerFallback.Open(arg);
    }

    static int fallbackClaimed;

    // Repli vers l'Explorateur : seulement pour un vrai chemin demandé, hors démarrage --background, et une seule fois par processus
    // (le catch d'OnStartup et EarlyDeath peuvent tous deux passer ici). `claimed` : 0 = libre.
    internal static bool TryClaimFallback(string? arg, bool background, ref int claimed) =>
        !background && !string.IsNullOrWhiteSpace(Clean(arg)) && System.Threading.Interlocked.Exchange(ref claimed, 1) == 0;

    // Aucun repli pour une archive : associée à Fichiers, elle reviendrait en boucle.
    internal static bool IsArchiveArg(string? arg) => !TrySelect(arg, out _) && ArchivePath.Names(Bare(arg));

    internal static void FallbackToExplorer(string? arg, bool background)
    {
        if (!IsArchiveArg(arg) && TryClaimFallback(arg, background, ref fallbackClaimed))
            LaunchExplorer(arg ?? "");
    }
}
