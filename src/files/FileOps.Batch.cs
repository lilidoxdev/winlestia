// Renommage en série : un IFileOperation par phase. Tout ou rien : à la première étape manquée, ce qui était fait est défait.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace WinlestiaFiles;

internal static partial class FileOps
{
    internal static Task<OpResult> RenameMany(IntPtr owner, IReadOnlyList<RenamePair> steps, Func<HashSet<string>> watch) =>
        steps.Any(s => ReadOnlyPath(s.OldPath)) ? Refused()
            : Unsafe(steps.Select(s => s.OldPath), out var refused) ? refused : RenameSteps(owner, steps, watch, true);

    static async Task<OpResult> RenameSteps(IntPtr owner, IReadOnlyList<RenamePair> steps, Func<HashSet<string>> watch, bool rollback)
    {
        var all = new OpResult { Batch = true };
        var done = new List<RenamePair>();
        foreach (var phase in BatchRenameEngine.Phases(steps))
        {
            var r = await Run(owner, FOF_ALLOWUNDO | FOFX_ADDUNDORECORD, watch(), (op, held) =>
            {
                foreach (var step in phase)
                    op.RenameItem(Item(step.OldPath, held), Path.GetFileName(step.NewPath), null);
            });
            Merge(all, r);
            var made = r.Log.Where(d => d.Src != null && d.Dst != null).Select(d => new RenamePair(d.Src!, d.Dst!)).ToList();
            done.AddRange(made);
            bool exact = made.Count == phase.Count && made.Zip(phase).All(p =>
                string.Equals(p.First.NewPath, p.Second.NewPath, StringComparison.OrdinalIgnoreCase));
            if (exact && r.Error == null && !r.Aborted)
                continue;
            all.Error ??= Words.Of("a file could not be renamed", "un fichier n'a pas pu être renommé",
                "no se pudo cambiar el nombre de un archivo", "не удалось переименовать файл");
            if (rollback && done.Count > 0)
            {
                var back = await RenameSteps(owner, Reverse(done), watch, false);
                Merge(all, back);
                if (back.Error == null)
                    all.Log.Clear();        // tout est revenu en place : rien à annuler
            }
            break;
        }
        return all;
    }

    internal static List<RenamePair> Reverse(IEnumerable<RenamePair> steps) =>
        steps.Reverse().Select(s => new RenamePair(s.NewPath, s.OldPath)).ToList();

    // Seul l'état final compte : un nom de passage ne doit pas apparaître dans la liste.
    static void Merge(OpResult all, OpResult r)
    {
        all.Log.AddRange(r.Log);
        foreach (var (path, photo) in r.Photos)
            all.Photos[path] = photo;
        foreach (var gone in r.Removed)
        {
            all.Added.RemoveAll(i => string.Equals(i.FullPath, gone, StringComparison.OrdinalIgnoreCase));
            if (!all.Removed.Contains(gone, StringComparer.OrdinalIgnoreCase))
                all.Removed.Add(gone);
        }
        all.Added.AddRange(r.Added);
        all.Removed.RemoveAll(p => r.Added.Any(i => string.Equals(i.FullPath, p, StringComparison.OrdinalIgnoreCase)));
        all.Aborted |= r.Aborted;
    }
}
