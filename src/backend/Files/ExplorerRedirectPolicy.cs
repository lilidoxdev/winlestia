// Décisions pures de l'interception des fenêtres de l'Explorateur (voir ExplorerRedirect) : aucune API système ici.
using System;
using System.Collections.Generic;
using System.IO;

namespace PanneauxGlass;

// Ce qu'on a lu d'une fenêtre : dossier de l'onglet, éléments sélectionnés, nombre d'onglets.
internal sealed record ExplorerView(string? Folder, IReadOnlyList<string> Selected, int Tabs);
internal sealed record FilesTarget(string Path, bool Select);

internal static class ExplorerRedirectPolicy
{
    // Une même demande revenant aussitôt (Fichiers qui repasse la main) reste à l'Explorateur : pas de boucle.
    internal const int RecentMs = 5000;
    // Seuls emplacements virtuels que Fichiers sait ouvrir lui-même.
    internal const string ThisPc = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", RecycleBin = "::{645FF040-5081-101B-9F08-00AA002F954E}";

    internal static bool ShouldInspect(bool enabled, bool folderWindow, bool alreadySeen, bool passRequested) =>
        enabled && folderWindow && !alreadySeen && !passRequested;

    // Chemin disque ou UNC ; null pour tout emplacement virtuel (::{..}, MTP, recherche, \\?\).
    internal static string? DiskPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains("::", StringComparison.Ordinal) || path.StartsWith(@"\\?\",
            StringComparison.Ordinal) || !System.IO.Path.IsPathFullyQualified(path))
            return null;
        return path;
    }

    // null : la fenêtre reste telle quelle.
    internal static FilesTarget? Target(ExplorerView? view, Func<string, bool> directory, Func<string, bool> file)
    {
        // Une sélection multiple ne se transmet pas : la fenêtre reste.
        if (view == null || view.Tabs != 1 || view.Selected.Count > 1)
            return null;
        if (SamePath(view.Folder, ThisPc) || SamePath(view.Folder, RecycleBin))
            return new(view.Folder!, false);
        if (DiskPath(view.Folder) is not { } folder)
            return null;
        bool zip = folder.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && file(folder);
        if (!zip && !directory(folder))
            return null;
        if (!zip && view.Selected.Count > 0 && DiskPath(view.Selected[0]) is { } item && SamePath(Path.GetDirectoryName(item), folder)
            && (file(item) || directory(item)))
            return new(item, true);
        return new(folder, false);
    }

    internal static bool IsRecent(FilesTarget? last, long lastMs, FilesTarget next, long now) =>
        last != null && now - lastMs < RecentMs && last.Select == next.Select && SamePath(last.Path, next.Path);

    // Fermer seulement si la fenêtre montre encore le même dossier dans un seul onglet (l'utilisateur n'a pas navigué).
    internal static bool MayClose(ExplorerView first, ExplorerView? now) =>
        now is { Tabs: 1, Selected.Count: <= 1 } && SamePath(first.Folder, now.Folder);

    static bool SamePath(string? a, string? b) => a != null && b != null
        && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
