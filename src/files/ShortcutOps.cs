// Raccourcis, « Copier vers », « Déplacer vers » et menu du glisser au bouton droit.
//
// Branchement (chaque OpResult se passe à journal.Record puis ApplyResult ; Error = message à montrer) :
//   await ShortcutOps.CreateAsync(hwnd, cibles, dossier, watch)          « Créer un raccourci ».
// await ShortcutOps.SendToAsync(fenetre, cibles, move, depart, watch) « Copier vers » / « Déplacer vers » : sélecteur de dossier de Windows
//                                                                        puis FileOps.Copy (null = annulé).
//   ShortcutOps.RightDropChoices(fichiers, dossier, effets)              choix permis au dépôt d'un glisser droit (logique pure).
//   ShortcutOps.ShowRightDropMenu(hwnd, fichiers, dossier, effets)       le même en menu, au curseur (ShortcutOps.Menu.cs).
//   await ShortcutOps.DropAsync(hwnd, choix, fichiers, dossier, watch)   exécute le choix (null pour Cancel).
// Le dossier de destination est ajouté à une copie de watch : inutile de l'y mettre avant.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace WinlestiaFiles;

internal enum DropChoice
{
    Cancel, Copy, Move, Link
}

internal sealed record DropMenuEntry(DropChoice Choice, string Text, bool Enabled);

internal static partial class ShortcutOps
{
    internal const int EffectCopy = 1, EffectMove = 2, EffectLink = 4;

    // (fenêtre, titre, dossier de départ) -> dossier choisi ou null ; remplacé dans les tests.
    internal static Func<Window?, string, string?, string?> PickFolder = ShowPicker;

    static string Norm(string path) => path.TrimEnd('\\', '/');
    static bool Same(string a, string b) => string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase);
    static bool Within(string path, string folder) => Same(path, folder)
        || Norm(path).StartsWith(Norm(folder) + "\\", StringComparison.OrdinalIgnoreCase);
    static bool Writable(string folder) => folder.Length > 0 && !folder.StartsWith("::", StringComparison.Ordinal)
        && !ArchivePath.IsInside(folder) && !ArchivePath.TrySplit(folder, out _, out _);
    static bool Real(string path) => path.Length > 0 && !path.StartsWith("::", StringComparison.Ordinal) && !ArchivePath.IsInside(path);
    static HashSet<string> Watching(HashSet<string> watch, string folder) => new(watch, StringComparer.OrdinalIgnoreCase) { Norm(folder) };
    static OpResult Refused(string id) => new() { Error = ExtrasText.T(id), Aborted = true };

    // ---- raccourcis ------------------------------------------------------------------------------------------------

    // « photo.jpg » -> « photo.jpg - Raccourci.lnk », « D:\ » -> « D - Raccourci.lnk ».
    internal static string LinkName(string target)
    {
        string leaf = Path.GetFileName(Norm(target));
        leaf = Staging.CleanName(leaf.Length > 0 ? leaf : Norm(target));
        return Staging.CleanName(ExtrasText.T("link.suffix", leaf.Length > 0 ? leaf : "Winlestia")) + ".lnk";
    }

    internal static async Task<OpResult> CreateAsync(IntPtr owner, IReadOnlyList<string> targets, string folder, HashSet<string> watch)
    {
        if (!Writable(folder) || targets.Any(t => !Real(t)))
            return Refused("link.badfolder");
        if (targets.Count == 0)
            return new OpResult();
        List<(string, string)> pairs;
        try
        {
            // Écrits d'abord dans un dossier temporaire puis copiés par IFileOperation : élévation, annulation et rétablissement compris.
            pairs = await ShellSta.Run("Shortcuts", () =>
            {
                var list = new List<(string, string)>();
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string stage = Staging.NewDir();
                foreach (var target in targets)
                {
                    string to = Staging.Unique(folder, LinkName(target), p => used.Contains(p) || File.Exists(p) || Directory.Exists(p));
                    used.Add(to);
                    string from = Path.Combine(stage, Path.GetFileName(to));
                    // Raccourci d'un raccourci : l'Explorateur en fait une copie, un .lnk ne peut pas en viser un autre.
                    if (Path.GetExtension(target).Equals(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(target))
                        File.WriteAllBytes(from, File.ReadAllBytes(target));
                    else
                        ShellLink.Write(from, target);
                    list.Add((from, to));
                }
                return list;
            });
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Perf.Log("shortcut: " + ex.Message);
            return new OpResult { Error = ExtrasText.T("link.failed") };
        }
        return await FileOps.Transfer(owner, pairs, false, Watching(watch, folder));
    }

    // ---- Copier vers / Déplacer vers -------------------------------------------------------------------------------

    internal static async Task<OpResult?> SendToAsync(Window? owner, IReadOnlyList<string> sources, bool move, string? start,
        HashSet<string> watch)
    {
        if (sources.Count == 0)
            return null;
        if (sources.Any(s => !Real(s)))
            return Refused("to.readonly");
        if (PickFolder(owner, ExtrasText.T(move ? "to.move.title" : "to.copy.title"), start) is not { Length: > 0 } dest)
            return null;
        if (!Writable(dest))
            return Refused("to.readonly");
        if (sources.Any(s => Within(dest, s)))
            return Refused("to.inside");
        var hwnd = owner == null ? IntPtr.Zero : new WindowInteropHelper(owner).Handle;
        return await FileOps.Copy(hwnd, sources, dest, move, Watching(watch, dest));
    }

    static string? ShowPicker(Window? owner, string title, string? start)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title, Multiselect = false };
        // Un dossier de départ réseau ou virtuel n'est pas sondé : Windows rouvre alors son dernier emplacement.
        if (start is { Length: > 0 } && Path.IsPathFullyQualified(start) && !VirtualFolders.IsUnc(start) && Directory.Exists(start))
            dialog.InitialDirectory = start;
        return (owner == null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true ? dialog.FolderName : null;
    }

    // ---- glisser au bouton droit -----------------------------------------------------------------------------------

    // effects : effets que la source autorise (1 copie, 2 déplacement, 4 lien). Annuler est toujours en dernier.
    internal static IReadOnlyList<DropMenuEntry> RightDropChoices(IReadOnlyList<string> files, string folder, int effects)
    {
        bool ok = files.Count > 0 && Writable(folder) && files.All(Real), inside = files.Any(f => Within(folder, f));
        bool allHere = files.All(f => Path.GetDirectoryName(Norm(f)) is { } parent && Same(parent, folder));
        return new DropMenuEntry[]
        {
            new(DropChoice.Copy, ExtrasText.T("drop.copy"), ok && !inside && (effects & EffectCopy) != 0),
            new(DropChoice.Move, ExtrasText.T("drop.move"), ok && !inside && !allHere && (effects & EffectMove) != 0),
            // Une source qui n'annonce que la copie laisse quand même créer un raccourci vers ses fichiers.
            new(DropChoice.Link, ExtrasText.T("drop.link"), ok && (effects & (EffectLink | EffectCopy)) != 0),
            new(DropChoice.Cancel, ExtrasText.T("drop.cancel"), true)
        };
    }

    internal static async Task<OpResult?> DropAsync(IntPtr owner, DropChoice choice, IReadOnlyList<string> files, string folder,
        HashSet<string> watch)
    {
        if (choice == DropChoice.Cancel || !RightDropChoices(files, folder, EffectCopy | EffectMove | EffectLink).First(e =>
            e.Choice == choice).Enabled)
            return null;
        return choice == DropChoice.Link ? await CreateAsync(owner, files, folder, watch)
            : await FileOps.Copy(owner, files, folder, choice == DropChoice.Move, Watching(watch, folder));
    }
}
