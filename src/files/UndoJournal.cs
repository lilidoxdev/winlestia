// Ctrl+Z / Ctrl+Y : un journal interne de ce que cette fenêtre a fait via FileOps (le shell n'expose aucune API publique d'annulation
// fiable). Annulable : renommer, déplacer, copier (les copies vont à la corbeille), nouveau dossier, suppression vers la corbeille
// (restaurée depuis la corbeille).
// NON annulable : suppression définitive (une entrée barrière le dit), opérations lancées depuis le menu natif du shell, glisser
// sortants, et les fichiers qu'une
// copie a remplacés (annuler cette copie met le remplaçant à la corbeille, l'original remplacé n'est pas restauré).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace WinlestiaFiles;

// Ce que la fenêtre qui annule fournit à chaque appel : le journal commun n'en retient aucune.
internal sealed record UndoContext(Func<IntPtr> Owner, Func<HashSet<string>> Watch, Func<string, bool> Confirm);

internal sealed class UndoEntry
{
    internal string Label = "";
    internal bool Irreversible;
    internal string Why = L.T("undo.why.permdelete");
    internal Func<UndoContext, Task<OpResult>> Undo = null!;
    internal Func<UndoContext, Task<OpResult>> Redo = null!;
}

internal sealed class UndoJournal
{
    // Sondage du système de fichiers (50 essais, soit 5 s au plus).
    const int WaitPollMs = 100;
    const int Max = 50;
    readonly List<UndoEntry> undo = new(), redo = new();
    int pushes;   // opérations enregistrées : dit si l'une d'elles est arrivée pendant une annulation
    readonly SemaphoreSlim turn = new(1, 1);   // deux Ctrl+Z rapides s'exécutent l'un après l'autre
    internal event Action? Changed;

    internal UndoEntry? NextUndo => undo.Count > 0 ? undo[^1] : null;
    internal UndoEntry? NextRedo => redo.Count > 0 ? redo[^1] : null;
    internal int UndoCount => undo.Count;
    internal int RedoCount => redo.Count;

    static OpResult Refused(string why) => new() { Error = why };
    static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

    // Annulation/rétablissement d'un déplacement : refuse si quelque chose occupe déjà une cible (pas de boîte de conflit).
    static OpResult? Occupied(IEnumerable<(string From, string To)> pairs) =>
        pairs.FirstOrDefault(p => Exists(p.To)) is { To: { } t }
            ? Refused(L.T("undo.cannot", L.T("undo.why.occupied", Path.GetFileName(t)))) : null;

    // Un renommage simple : la cible doit être libre. Un changement de casse seul désigne le même fichier.
    static OpResult? Occupied(string from, string to)
    {
        if (Same(from, to) && FileSnapshot.Take(from, false).Id == FileSnapshot.Take(to, false).Id)
            return null;
        return Occupied(new[] { (from, to) });
    }

    // Série de renommages rejouée à blanc : une cible prise par un fichier étranger à la série la refuse avant de toucher à rien.
    static OpResult? Blocked(IReadOnlyList<RenamePair> steps)
    {
        var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in steps)
        {
            if (!string.Equals(s.OldPath, s.NewPath, StringComparison.OrdinalIgnoreCase) && !gone.Contains(s.NewPath) && Exists(s.NewPath))
                return Refused(L.T("undo.cannot", L.T("undo.why.occupied", Path.GetFileName(s.NewPath))));
            gone.Add(s.OldPath);
            gone.Remove(s.NewPath);
        }
        return null;
    }

    // Vérifie hors du fil d'interface, puis exécute. `items` : les éléments sur lesquels on agit ; remplacés ou modifiés depuis, rien
    // n'est fait ; invérifiables, on demande. `check` : autres refus (cible occupée).
    // `after` : où se trouvent les éléments ensuite, pour l'opération inverse.
    static async Task<OpResult> Guarded(UndoContext on, SnapshotSet items, Func<OpResult?>? check, Func<Task<OpResult>> run,
        Func<OpResult, IEnumerable<string>> after)
    {
        var found = await items.CheckAsync();
        if (found.Match == SnapMatch.Unsure)
        {
            if (!on.Confirm(Path.GetFileName(found.Path)))
                return Declined;
            found = await items.CheckAsync(true);   // le oui vaut pour ce qui était là au moment de la question
        }
        if (found.Match is SnapMatch.Other or SnapMatch.Modified)
            return Refused(L.T("undo.cannot", L.T(found.Match == SnapMatch.Other ? "undo.why.other" : "undo.why.modified",
                Path.GetFileName(found.Path))));
        if (check != null && await Task.Run(check) is { } refusal)
            return refusal;
        var r = await run();
        if (r.Error == null && !r.Aborted)
            items.Retake(after(r), r.Photos);
        return r;
    }

    // L'utilisateur a préféré ne pas annuler : l'entrée reste dans le journal.
    static readonly OpResult Declined = new() { Aborted = true };

    void Push(UndoEntry e)
    {
        pushes++;
        undo.Add(e);
        if (undo.Count > Max)
            undo.RemoveAt(0);
        redo.Clear();
        Changed?.Invoke();
    }

    internal void RecordPermanentDelete() => Push(new UndoEntry { Label = L.T("undo.label.permdelete"), Irreversible = true });

    // Construit l'entrée à partir de ce que l'opération a réellement fait. Rien de réussi -> rien d'enregistré.
    internal void Record(OpResult r)
    {
        if (r.Log.Count == 0)
            return;
        if (r.Replaced)
        {
            Push(new UndoEntry { Label = L.T("undo.label.replace"), Irreversible = true, Why = L.T("undo.why.replace") });
            return;
        }
        var log = Acted(r);
        var kind = log[0].Kind;
        string n = log.Count > 1 ? " (" + L.N("undo.items.one", "undo.items.many", log.Count) + ")" : "";
        switch (kind)
        {
            case DoneKind.Rename when r.Batch:
                {
                    var steps = log.Select(d => new RenamePair(d.Src!, d.Dst!)).ToList();
                    var back = FileOps.Reverse(steps);
                    // une série peut passer par des noms provisoires : seuls les noms de départ et d'arrivée comptent
                    var ends = steps.Where(s => !steps.Any(o => Same(o.OldPath, s.NewPath))).Select(s => s.NewPath).ToList();
                    var starts = steps.Where(s => !steps.Any(o => Same(o.NewPath, s.OldPath))).Select(s => s.OldPath).ToList();
                    var items = new SnapshotSet(ends, false, r.Photos);
                    Push(new UndoEntry
                    {
                        Label = L.T("cmd.rename") + n,
                        Undo = on => Guarded(on, items, () => Blocked(back),
                            () => FileOps.RenameMany(on.Owner(), back, on.Watch), _ => starts),
                        Redo = on => Guarded(on, items, () => Blocked(steps),
                            () => FileOps.RenameMany(on.Owner(), steps, on.Watch), _ => ends),
                    });
                    break;
                }
            case DoneKind.Rename:
                {
                    var d = log[0];
                    string oldPath = d.Src!, newPath = d.Dst!;
                    var items = new SnapshotSet(new[] { newPath }, false, r.Photos);
                    Push(new UndoEntry
                    {
                        Label = L.T("cmd.rename"),
                        Undo = on => Guarded(on, items, () => Occupied(newPath, oldPath),
                            () => FileOps.Rename(on.Owner(), newPath, Path.GetFileName(oldPath), on.Watch()), _ => new[] { oldPath }),
                        Redo = on => Guarded(on, items, () => Occupied(oldPath, newPath),
                            () => FileOps.Rename(on.Owner(), oldPath, Path.GetFileName(newPath), on.Watch()), _ => new[] { newPath }),
                    });
                    break;
                }
            case DoneKind.Move:
                {
                    var pairs = log.Where(d => d.Src != null && d.Dst != null).Select(d => (From: d.Src!, To: d.Dst!)).ToList();
                    var back = pairs.Select(p => (From: p.To, To: p.From)).ToList();
                    var items = new SnapshotSet(pairs.Select(p => p.To), false, r.Photos);
                    Push(new UndoEntry
                    {
                        Label = L.T("undo.label.move") + n,
                        Undo = on => Guarded(on, items, () => Occupied(back), () => FileOps.Transfer(on.Owner(), back, true, on.Watch()),
                            _ => pairs.Select(p => p.From)),
                        Redo = on => Guarded(on, items, () => Occupied(pairs), () => FileOps.Transfer(on.Owner(), pairs, true, on.Watch()),
                            _ => pairs.Select(p => p.To)),
                    });
                    break;
                }
            case DoneKind.Copy:
                {
                    var pairs = log.Where(d => d.Src != null && d.Dst != null).Select(d => (From: d.Src!, To: d.Dst!)).ToList();
                    var copies = pairs.Select(p => p.To).ToList();
                    var items = new SnapshotSet(copies, true, r.Photos);
                    Push(new UndoEntry
                    {
                        Label = L.T("cmd.copy") + n,
                        Undo = on => Guarded(on, items, null, async () =>
                        {
                            var gone = await FileOps.Delete(on.Owner(), copies, false, on.Watch(), true);
                            // le shell se dit parfois interrompu après avoir tout supprimé (dossier non vide) : seul le disque compte
                            gone.Aborted = gone.Aborted && await Task.Run(() => copies.Any(Exists));
                            return gone;
                        }, _ => Array.Empty<string>()),
                        Redo = on => Guarded(on, items, () => Occupied(pairs), () => FileOps.Transfer(on.Owner(), pairs, false, on.Watch()),
                            _ => copies),
                    });
                    break;
                }
            case DoneKind.New:
                {
                    string made = log[0].Dst!;
                    var items = new SnapshotSet(new[] { made }, false, r.Photos);
                    Push(new UndoEntry
                    {
                        Label = L.T("cmd.newfolder"),
                        Undo = on => Guarded(on, items,
                            () => Directory.Exists(made) && Directory.EnumerateFileSystemEntries(made).Any()
                                ? Refused(L.T("undo.cannot", L.T("undo.why.notempty"))) : null,
                            () => FileOps.Delete(on.Owner(), new[] { made }, false, on.Watch(), true), _ => Array.Empty<string>()),
                        Redo = on => Guarded(on, items, null, async () =>
                        {
                            var res = await FileOps.NewFolder(on.Owner(), Path.GetDirectoryName(made)!, Path.GetFileName(made), on.Watch());
                            if (res.Log.FirstOrDefault(x => x.Kind == DoneKind.New)?.Dst is { } again)
                                made = again;
                            return res;
                        }, _ => new[] { made }),
                    });
                    break;
                }
            case DoneKind.Delete:
                {
                    static List<(string Orig, string? Bin, FileSnapshot? Was)> Gone(OpResult from, IEnumerable<Done> log) =>
                        log.Where(d => d.Kind == DoneKind.Delete && d.Src != null)
                            .Select(d => (d.Src!, d.Dst, from.Photos.GetValueOrDefault(d.Src!))).ToList();
                    var gone = Gone(r, log);
                    var items = new SnapshotSet(Array.Empty<string>(), false);
                    Push(new UndoEntry
                    {
                        Label = L.T("cmd.delete") + n,
                        Undo = on => Guarded(on, items, () => Occupied(gone.Select(i => (i.Bin ?? "", i.Orig))),
                            () => RestoreAsync(gone, on.Watch()), _ => gone.Select(i => i.Orig)),
                        Redo = on => Guarded(on, items, null, async () =>
                        {
                            var res = await FileOps.Delete(on.Owner(), gone.Select(i => i.Orig).ToList(), false, on.Watch(), true);
                            var again = Gone(res, res.Log);
                            if (again.Count > 0)
                            {
                                gone.Clear();
                                gone.AddRange(again);
                            }
                            return res;
                        }, _ => Array.Empty<string>()),
                    });
                    break;
                }
        }
    }

    // Ce que l'entrée annulera : la première sorte d'action du journal de l'opération, sans les enfants des dossiers.
    internal static List<Done> Acted(OpResult r) =>
        r.Log.Count == 0 ? r.Log : Roots(r.Log.Where(d => d.Kind == r.Log[0].Kind).ToList());

    // Le shell signale aussi chaque enfant d'un dossier copié : rejouer l'enfant après son dossier échouerait. Seul le dossier compte.
    static List<Done> Roots(List<Done> log)
    {
        static string? Where(Done d) => d.Kind == DoneKind.Delete ? d.Src : d.Dst;
        if (log.Count < 2 || log[0].Kind is not (DoneKind.Copy or DoneKind.Move or DoneKind.Delete))
            return log;
        var all = new HashSet<string>(log.Select(d => Where(d) ?? ""), StringComparer.OrdinalIgnoreCase);
        return log.Where(d =>
        {
            for (var up = Path.GetDirectoryName(Where(d)); !string.IsNullOrEmpty(up); up = Path.GetDirectoryName(up))
                if (all.Contains(up))
                    return false;
            return true;
        }).ToList();
    }

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // Renvoie null quand il n'y avait rien à faire, sinon l'entrée exécutée et son résultat (Error renseigné en cas d'échec).
    internal Task<(UndoEntry Entry, OpResult? Result)?> UndoAsync(UndoContext on) => RunAsync(undo, redo, on, (e, c) => e.Undo(c));

    internal Task<(UndoEntry Entry, OpResult? Result)?> RedoAsync(UndoContext on) => RunAsync(redo, undo, on, (e, c) => e.Redo(c));

    async Task<(UndoEntry Entry, OpResult? Result)?> RunAsync(List<UndoEntry> from, List<UndoEntry> to, UndoContext on,
        Func<UndoEntry, UndoContext, Task<OpResult>> run)
    {
        await turn.WaitAsync();
        try
        {
            if (from.Count == 0)
                return null;
            var e = from[^1];
            int at = from.Count - 1, before = pushes;
            from.RemoveAt(at);
            if (e.Irreversible)
            {
                Changed?.Invoke();
                return (e, null);
            }
            var r = await run(e, on);
            // Une opération enregistrée entre-temps a vidé le rétablissement : il reste vide, et l'entrée refusée reprend sa place dessous.
            bool stale = pushes != before;
            if (ReferenceEquals(r, Declined))
            {
                if (!stale || from == undo)
                    from.Insert(Math.Min(at, from.Count), e);
            }
            else if (r.Error == null && !r.Aborted && (!stale || to == undo))
                to.Add(e);
            Changed?.Invoke();
            return (e, r);
        }
        finally { turn.Release(); }
    }

    // ---- restauration de la Corbeille ----

    // Un élément de la Corbeille et ses deux façons de revenir : le verbe canonique, puis le libellé du menu (Restaurer / Restore).
    internal sealed record BinItem(string Path, Action Undelete, Action ByLabel);

    // Remplacé dans les tests. (emplacement d'origine, chemin dans la Corbeille) -> les candidats, le plus sûr d'abord.
    internal static Func<string, string?, List<BinItem>> Bin = ShellBin;

    // Shell.Application sur le dossier de la Corbeille (CSIDL_BITBUCKET = 10) : par chemin dans la Corbeille, sinon par nom et dossier
    // d'origine.
    static List<BinItem> ShellBin(string orig, string? bin)
    {
        var found = new List<BinItem>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        dynamic folder = shell.NameSpace(10);
        string name = Path.GetFileName(orig), bare = Path.GetFileNameWithoutExtension(orig);
        string from = Path.GetDirectoryName(orig)!.TrimEnd('\\');
        foreach (dynamic it in folder.Items())
        {
            string p = "", nm = "", where = "";
            try
            {
                p = (string)it.Path;
                nm = (string)it.Name;
                where = ((string)folder.GetDetailsOf(it, 1)).TrimEnd('\\');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                App.LogLine("UndoJournal.ShellBin : " + ex.GetType().Name + ": " + ex.Message);
            }
            // GetDetailsOf peut préfixer des marques de direction invisibles
            where = where.Trim('\u200e', '\u200f', '\u202a', '\u202c');
            bool byBin = bin != null && Same(p, bin);
            if (!byBin && !((Same(nm, name) || Same(nm, bare)) && Same(where, from)))
                continue;
            found.Insert(byBin ? 0 : found.Count, new BinItem(p, () => it.InvokeVerb("undelete"), () =>
            {
                foreach (dynamic verb in it.Verbs())
                {
                    string caption = ((string)verb.Name).Replace("&", "");
                    if (caption.StartsWith("Restaur", StringComparison.OrdinalIgnoreCase) || caption.StartsWith("Restore",
                        StringComparison.OrdinalIgnoreCase))
                    {
                        verb.DoIt();
                        break;
                    }
                }
            }));
            if (byBin)
                break;
        }
        return found;
    }

    static void Attempt(Action verb)
    {
        try
        {
            verb();
        }
        catch (Exception ex)
        {
            App.LogLine("UndoJournal.RestoreAsync : " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    // Chaque élément est reconnu à son identité, dans la Corbeille puis à son retour : un homonyme ou un fichier arrivé entre-temps à
    // l'emplacement d'origine n'est jamais pris pour lui.
    internal static Task<OpResult> RestoreAsync(IReadOnlyList<(string Orig, string? Bin, FileSnapshot? Was)> items,
        HashSet<string> watch)
    {
        var done = new TaskCompletionSource<OpResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var result = new OpResult();
            try
            {
                foreach (var (orig, bin, was) in items)
                {
                    string name = Path.GetFileName(orig);
                    if (Exists(orig))
                    {
                        result.Error = L.T("undo.cannot", L.T("undo.why.occupied", name));
                        continue;
                    }
                    FileSnapshot inBin = null!;
                    var found = Bin(orig, bin).FirstOrDefault(b =>
                    {
                        inBin = FileSnapshot.Take(b.Path, false);
                        return was?.Id != null && inBin.Id != null ? was.Id == inBin.Id : bin != null && Same(b.Path, bin);
                    });
                    if (found == null)
                    {
                        result.Error = L.T("undo.notinbin", name);
                        continue;
                    }
                    Attempt(found.Undelete);
                    var back = WaitBack(orig, found.Path, inBin);
                    if (back == null && !Exists(orig))
                    {
                        Attempt(found.ByLabel);
                        back = WaitBack(orig, found.Path, inBin);
                    }
                    if (back != null)
                    {
                        result.Log.Add(new Done(DoneKind.Move, bin, orig));
                        result.Photos[orig] = back;
                        var item = FileItem.Probe(orig, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                        if (item != null && watch.Contains(Path.GetDirectoryName(orig)?.TrimEnd('\\') ?? ""))
                            result.Added.Add(item);
                    }
                    else
                        result.Error = L.T("undo.restorefail", name);
                }
            }
            catch (Exception ex) { result.Error = ex.Message; }
            done.TrySetResult(result);
        })
        {
            IsBackground = true,
            Name = "BinRestore"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    // L'élément sorti de la Corbeille et revenu à sa place, ou null : rien n'est revenu, ou c'est autre chose qui s'y trouve.
    static FileSnapshot? WaitBack(string orig, string bin, FileSnapshot was)
    {
        for (int i = 0; i < 50; i++)
        {
            var now = FileSnapshot.Take(orig, false);
            if (now.Exists)
            {
                bool same = was.Id != null && now.Id != null ? was.Id == now.Id
                    : was.IsDir == now.IsDir && was.Size == now.Size && was.Written == now.Written && !Exists(bin);
                return same ? now : null;
            }
            Thread.Sleep(WaitPollMs);
        }
        return null;
    }
}
