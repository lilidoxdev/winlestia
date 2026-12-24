// Extraction (plan puis exécution), compression, fichiers temporaires et marque « provenant d'Internet ».
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace WinlestiaFiles;

internal enum ConflictChoice
{
    Replace, Skip, KeepBoth, Cancel
}

internal readonly record struct ArchiveProgress(long Done, long Total, string Name);

// Au-delà de ces seuils, l'extraction demande une confirmation (bombe de décompression possible).
internal sealed record ArchiveLimits(int Entries = 20_000, long TotalBytes = 4L << 30, int Ratio = 200, long RatioFloor = 100L << 20);

internal sealed class ExtractPlan
{
    internal string Zip = "";
    internal readonly List<(ArchiveEntry Entry, string Relative)> Items = new();
    internal long Total;
    internal int Rejected;
    internal bool Encrypted, Suspicious;
    internal int Files => Items.Count(i => !i.Entry.IsDir);
}

internal sealed class ExtractResult
{
    // chemins de premier niveau réellement écrits (pour le presse-papiers, le glisser et l'ouverture)
    internal readonly List<string> Top = new();
    internal int Written, Skipped, Failed, Rejected;
}

// Ce qu'une extraction a créé ou remplacé, pour tout retirer si elle est annulée ou échoue.
internal sealed class ExtractJournal
{
    readonly List<string> folders = new();
    readonly Dictionary<string, (DateTime Time, long Size)> files = new(StringComparer.OrdinalIgnoreCase);
    // Fichiers qui existaient avant et dont l'ancien contenu est perdu ; éléments créés mais laissés (modifiés depuis, ou ouverts).
    internal readonly List<string> Replaced = new(), Left = new();

    // Crée le dossier et note chaque niveau réellement absent, parents d'abord.
    internal void Folder(string dir)
    {
        var missing = new Stack<string>();
        for (string? p = dir; !string.IsNullOrEmpty(p) && !Directory.Exists(p); p = Path.GetDirectoryName(p))
            missing.Push(p);
        foreach (string p in missing)
        {
            Directory.CreateDirectory(p);
            folders.Add(p);
        }
    }

    internal void Wrote(string path, bool replaced)
    {
        if (replaced && !files.ContainsKey(path))
        {
            Replaced.Add(path);
            return;
        }
        var info = new FileInfo(path);
        files[path] = info.Exists ? (info.LastWriteTimeUtc, info.Length) : default;
    }

    internal void Undo()
    {
        foreach (var (path, stamp) in files)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                    continue;
                if (info.LastWriteTimeUtc == stamp.Time && info.Length == stamp.Size)
                    info.Delete();
                else
                    Left.Add(path);        // modifié par quelqu'un d'autre pendant l'extraction
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Left.Add(path); }
        }
        for (int i = folders.Count - 1; i >= 0; i--)
        {
            try
            {
                Directory.Delete(folders[i]);          // non récursif : échoue, et c'est voulu, si le dossier contient autre chose
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Dossier non vide ou occupé : il reste.
            }
        }
        files.Clear();
        folders.Clear();
    }
}

internal enum DragKind
{
    Files, Virtual, Suspicious, LongNames, Slow, Empty
}

// Ce qu'un glisser depuis une archive peut offrir : vrais fichiers, fichiers virtuels, ou la raison du refus.
internal sealed record DragOffer(DragKind Kind, List<string>? Files = null, ArchiveDataObject? Data = null);

internal static class ArchiveExtractor
{
    // Glisser : le bouton est enfoncé et l'interface attend. Petite sélection seulement, et jamais plus longtemps que DragBudget.
    internal const long MaxDragBytes = 16L << 20;
    internal const int MaxDragEntries = 200;
    internal static readonly TimeSpan DragBudget = TimeSpan.FromMilliseconds(300);

    // Lecture de la table de l'archive seule : au-delà, on renonce au glisser.
    internal static readonly TimeSpan PlanBudget = TimeSpan.FromSeconds(2);

    // Petit contenu : extrait hors du fil appelant et proposé en vrais fichiers. Trop gros ou trop long : fichiers virtuels lus à la
    // demande par la cible (l'extraction tardive est annulée, ce qui était écrit est retiré).
    internal static DragOffer ForDrag(string zip, IReadOnlyList<string> picks, string baseInner, TimeSpan budget,
        TimeSpan? planBudget = null, ArchiveLimits? limits = null)
    {
        var stamp = ArchiveSource.Stamp(zip);
        var planning = Task.Run(() => Plan(zip, picks, baseInner, limits));
        if (Task.WaitAny(new Task[] { planning }, planBudget ?? PlanBudget) != 0)
        {
            planning.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            return new DragOffer(DragKind.Slow);
        }
        var plan = planning.GetAwaiter().GetResult();
        if (plan.Encrypted)
            throw new ArchiveException(ArchiveError.Encrypted);
        if (plan.Items.Count == 0)
            return new DragOffer(DragKind.Empty);
        if (plan.Suspicious)
            return new DragOffer(DragKind.Suspicious);
        if (plan.Total <= MaxDragBytes && plan.Items.Count <= MaxDragEntries && budget > TimeSpan.Zero
            && Quick(plan, budget) is { } files)
            return new DragOffer(DragKind.Files, files);
        return ArchiveDataObject.Fits(plan)
            ? new DragOffer(DragKind.Virtual, null, new ArchiveDataObject(plan, stamp, new ArchiveDrop(zip, baseInner, picks)))
            : new DragOffer(DragKind.LongNames);
    }

    static List<string>? Quick(ExtractPlan plan, TimeSpan budget)
    {
        var cts = new CancellationTokenSource();
        var task = Task.Run(() =>
        {
            cts.Token.ThrowIfCancellationRequested();
            string folder = ArchiveTemp.NewFolder();
            try
            {
                return Run(plan, folder, false, _ => ConflictChoice.KeepBoth, null, cts.Token).Top;
            }
            catch
            {
                ArchiveTemp.Drop(folder);
                throw;
            }
        });
        if (Task.WaitAny(new Task[] { task }, budget) == 0)
        {
            cts.Dispose();
            return task.GetAwaiter().GetResult();
        }
        cts.Cancel();
        task.ContinueWith(t =>
        {
            _ = t.Exception;         // observée : l'annulation tardive n'intéresse plus personne
            cts.Dispose();
        }, TaskScheduler.Default);
        return null;
    }

    // picks null = tout le contenu de baseInner ; sinon les chemins internes choisis.
    internal static ExtractPlan Plan(string zip, IReadOnlyList<string>? picks = null, string baseInner = "", ArchiveLimits? limits = null)
    {
        limits ??= new ArchiveLimits();
        var listing = ArchiveListing.Read(zip);
        var plan = new ExtractPlan { Zip = zip, Rejected = listing.Rejected };
        var chosen = picks == null ? null : new HashSet<string>(picks, StringComparer.OrdinalIgnoreCase);
        long compressed = 0;
        bool bomb = false;
        foreach (var e in listing.Under(baseInner))
        {
            if (chosen != null)
            {
                bool wanted = chosen.Contains(e.Path);
                for (string f = e.Folder; !wanted && f.Length > 0; f = f.LastIndexOf('\\') is var i && i < 0 ? "" : f[..i])
                    wanted = chosen.Contains(f);
                if (!wanted)
                    continue;
            }
            plan.Items.Add((e, baseInner.Length == 0 ? e.Path : e.Path[(baseInner.Length + 1)..]));
            plan.Total = plan.Total > long.MaxValue - Math.Max(0, e.Size) ? long.MaxValue : plan.Total + Math.Max(0, e.Size);
            compressed += Math.Max(0, e.Compressed);
            bomb |= e.Size > limits.RatioFloor && e.Size / Math.Max(1, e.Compressed) > limits.Ratio;
            plan.Encrypted |= e.Encrypted;
        }
        // dossiers d'abord, parents avant enfants
        plan.Items.Sort((a, b) => a.Entry.IsDir != b.Entry.IsDir ? (a.Entry.IsDir ? -1 : 1)
            : a.Entry.IsDir ? a.Relative.Length.CompareTo(b.Relative.Length) : a.Entry.Ordinal.CompareTo(b.Entry.Ordinal));
        // Tailles compressées annoncées fausses ou entrées superposées : jamais plus que l'archive elle-même.
        compressed = Math.Min(compressed, new FileInfo(zip).Length);
        plan.Suspicious = bomb || plan.Items.Count > limits.Entries || plan.Total > limits.TotalBytes
            || (plan.Total > limits.RatioFloor && plan.Total / Math.Max(1, compressed) > limits.Ratio);
        return plan;
    }

    internal static ExtractResult Run(ExtractPlan plan, string destination, bool confirmed, Func<string, ConflictChoice> conflict,
        IProgress<ArchiveProgress>? progress = null, CancellationToken token = default, ExtractJournal? journal = null)
    {
        if (plan.Encrypted)
            throw new ArchiveException(ArchiveError.Encrypted);
        if (plan.Suspicious && !confirmed)
            throw new ArchiveException(ArchiveError.Suspicious);
        Links.Demand(destination);
        string root = Path.GetFullPath(destination).TrimEnd('\\');
        CheckSpace(root, plan.Total);
        journal ??= new ExtractJournal();
        var result = new ExtractResult { Rejected = plan.Rejected };
        var top = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? zone = Zone.Read(plan.Zip);
        long done = 0, last = 0;
        try
        {
            token.ThrowIfCancellationRequested();
            using var archive = ArchiveListing.OpenZip(plan.Zip);
            journal.Folder(root);
            foreach (var (entry, relative) in plan.Items)
            {
                token.ThrowIfCancellationRequested();
                string full = Path.GetFullPath(Path.Combine(root, relative));
                if (!full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) || ThroughLink(root, full))
                {
                    result.Rejected++;
                    continue;
                }
                string parent = Path.GetDirectoryName(full)!;
                if (BlockedByFile(root, entry.IsDir ? full : parent))
                {
                    result.Failed++;
                    continue;
                }
                if (entry.IsDir)
                {
                    journal.Folder(full);
                    AddTop(full);
                    continue;
                }
                journal.Folder(parent);
                bool replace = false;
                if (File.Exists(full) || Directory.Exists(full))
                {
                    var choice = conflict(full);
                    if (choice == ConflictChoice.Cancel)
                        throw new OperationCanceledException();
                    if (choice == ConflictChoice.Skip)
                    {
                        result.Skipped++;
                        continue;
                    }
                    if (choice == ConflictChoice.KeepBoth || Directory.Exists(full))
                        full = Unique(full);
                    else
                        replace = true;
                }
                // Archive remplacée depuis le plan : les tailles vérifiées et confirmées ne valent plus.
                if (entry.Ordinal >= archive.Entries.Count || archive.Entries[entry.Ordinal].Length != entry.Size)
                    throw new ArchiveException(ArchiveError.Corrupt);
                Write(archive.Entries[entry.Ordinal], full, replace, zone, token, n =>
                {
                    done += n;
                    if (Environment.TickCount64 - last < 100)
                        return;
                    last = Environment.TickCount64;
                    progress?.Report(new ArchiveProgress(done, plan.Total, entry.Name));
                });
                journal.Wrote(full, replace);
                result.Written++;
                AddTop(full);
            }
        }
        catch
        {
            journal.Undo();
            throw;
        }
        result.Top.AddRange(top);
        return result;

        void AddTop(string full)
        {
            int cut = full.IndexOf('\\', root.Length + 1);
            top.Add(cut < 0 ? full : full[..cut]);
        }
    }

    static void Write(ZipArchiveEntry entry, string full, bool replace, string? zone, CancellationToken token, Action<int> wrote)
    {
        string part = Path.Combine(Path.GetDirectoryName(full)!, ".wl" + Guid.NewGuid().ToString("N") + ".part");
        try
        {
            uint crc = 0xFFFFFFFF;
            long total = 0;
            try
            {
                using var source = entry.Open();
                using var target = new FileStream(part, FileMode.CreateNew, FileAccess.Write);
                var buffer = new byte[81920];
                for (int n; (n = source.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    token.ThrowIfCancellationRequested();
                    total += n;
                    if (total > entry.Length)
                        throw new ArchiveException(ArchiveError.Corrupt);   // taille annoncée mensongère
                    crc = Crc(crc, buffer.AsSpan(0, n));
                    target.Write(buffer, 0, n);
                    wrote(n);
                }
            }
            catch (InvalidDataException ex) { throw new ArchiveException(ArchiveError.Corrupt, ex); }
            if (total != entry.Length || ~crc != entry.Crc32)
                throw new ArchiveException(ArchiveError.Corrupt);
            if (zone != null)
                Zone.Write(part, zone);
            try
            {
                File.SetLastWriteTime(part, entry.LastWriteTime.DateTime);
            }
            catch (ArgumentOutOfRangeException)
            {
                // Date impossible dans l'archive : on garde l'heure d'extraction.
            }
            if (!replace)
            {
                File.Move(part, full);         // un fichier apparu entre-temps n'est jamais écrasé
                return;
            }
            var before = File.GetAttributes(full);
            File.SetAttributes(full, FileAttributes.Normal);
            try
            {
                File.Move(part, full, true);
            }
            catch
            {
                File.SetAttributes(full, before);
                throw;
            }
        }
        finally
        {
            if (File.Exists(part))
                File.Delete(part);
        }
    }

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
    {
        uint c = (uint)i;
        for (int k = 0; k < 8; k++)
            c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    internal static uint Crc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    // Une jonction ou un lien déjà présent sous la destination ne doit pas détourner l'écriture ailleurs.
    static bool ThroughLink(string root, string full)
    {
        for (string? p = Path.GetDirectoryName(full); p != null && p.Length > root.Length; p = Path.GetDirectoryName(p))
            if (Directory.Exists(p) && Links.Closed(p, File.GetAttributes(p)))
                return true;
        return false;
    }

    static bool BlockedByFile(string root, string dir)
    {
        for (string? p = dir; p != null && p.Length > root.Length; p = Path.GetDirectoryName(p))
            if (File.Exists(p))
                return true;
        return false;
    }

    static void CheckSpace(string root, long needed)
    {
        long free;
        try
        {
            string drive = Path.GetPathRoot(root)!;
            if (drive.StartsWith(@"\\", StringComparison.Ordinal))
                return;
            free = new DriveInfo(drive).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return; }
        if (needed > free)
            throw new ArchiveException(ArchiveError.NoSpace);
    }

    // « nom (2).ext » libre.
    internal static string Unique(string path)
    {
        string dir = Path.GetDirectoryName(path)!, stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        string candidate = path;
        for (int n = 2; File.Exists(candidate) || Directory.Exists(candidate); n++)
            candidate = Path.Combine(dir, $"{stem} ({n}){ext}");
        return candidate;
    }

    // Compression : écrite à côté puis renommée ; une annulation ou une erreur ne laisse rien.
    internal static void Compress(IReadOnlyList<string> sources, string destination, IProgress<ArchiveProgress>? progress = null,
        CancellationToken token = default)
    {
        Links.Demand(destination);
        var files = new List<(string Path, string Name, bool IsDir, long Size)>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
        {
            string src = source.TrimEnd('\\'), name = Path.GetFileName(src), unique = name;
            for (int n = 2; !names.Add(unique); n++)
                unique = $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
            src = Links.Exact(src);
            if (Directory.Exists(src))
                Walk(new DirectoryInfo(src), unique);
            else
                files.Add((src, unique, false, new FileInfo(src).Length));
        }
        void Walk(DirectoryInfo dir, string name)
        {
            token.ThrowIfCancellationRequested();
            files.Add((dir.FullName, name + "/", true, 0));
            if (Links.IsLink(dir))
                return;            // jonctions non suivies (boucles), marques inconnues non plus
            foreach (var sub in dir.GetDirectories())
                Walk(sub, name + "/" + sub.Name);
            foreach (var f in dir.GetFiles())
                files.Add((f.FullName, name + "/" + f.Name, false, f.Length));
        }
        long total = files.Sum(f => f.Size), done = 0, last = 0;
        string part = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using (var stream = new FileStream(part, FileMode.CreateNew))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, false, System.Text.Encoding.UTF8))
            {
                var buffer = new byte[81920];
                foreach (var f in files)
                {
                    token.ThrowIfCancellationRequested();
                    var entry = zip.CreateEntry(f.Name, CompressionLevel.Optimal);
                    var time = File.GetLastWriteTime(f.Path);
                    if (time.Year is >= 1980 and <= 2107)
                        entry.LastWriteTime = time;
                    if (f.IsDir)
                        continue;
                    using var source = new FileStream(f.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var target = entry.Open();
                    for (int n; (n = source.Read(buffer, 0, buffer.Length)) > 0;)
                    {
                        token.ThrowIfCancellationRequested();
                        target.Write(buffer, 0, n);
                        done += n;
                        if (Environment.TickCount64 - last >= 100)
                        {
                            last = Environment.TickCount64;
                            progress?.Report(new ArchiveProgress(done, total, Path.GetFileName(f.Path)));
                        }
                    }
                }
            }
            File.Move(part, destination);
        }
        finally
        {
            if (File.Exists(part))
                File.Delete(part);
        }
    }
}

// Extractions temporaires : un dossier par instance, tenu par un verrou que Windows relâche même après un plantage.
// Celles des instances terminées sont effacées après un jour (le presse-papiers ou une application peut encore s'en servir).
internal static class ArchiveTemp
{
    internal const string LockName = ".lock";
    internal static string Root = Path.Combine(Path.GetTempPath(), "Winlestia.Files", "archive");
    static readonly object Gate = new();
    static string session = "";
    static FileStream? held;
    static int purged;

    internal static string NewFolder()
    {
        PurgeInBackground();
        lock (Gate)
        {
            if (held == null || Path.GetDirectoryName(session) != Root)
            {
                held?.Dispose();
                session = Path.Combine(Root, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(session);
                held = new FileStream(Path.Combine(session, LockName), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            string dir = Path.Combine(session, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    // Relâche le verrou de cette instance : ses dossiers deviennent purgeables.
    internal static void Release()
    {
        lock (Gate)
        {
            held?.Dispose();
            held = null;
        }
    }

    // À appeler au démarrage : une seule purge par processus, hors du fil d'interface, sans jamais lever d'exception.
    internal static void PurgeInBackground()
    {
        if (Interlocked.Exchange(ref purged, 1) == 0)
            Task.Run(() => Clean(TimeSpan.FromDays(1)));
    }

    // Dossier d'une extraction abandonnée ; ne retire rien s'il contient encore quelque chose.
    internal static void Drop(string folder)
    {
        try
        {
            Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // La purge s'en chargera.
        }
    }

    static bool InUse(DirectoryInfo dir)
    {
        try
        {
            using var probe = new FileStream(Path.Combine(dir.FullName, LockName), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (FileNotFoundException) { return false; }        // dossier d'une version précédente, sans verrou
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    internal static void Clean(TimeSpan age)
    {
        DirectoryInfo[] all;
        try
        {
            all = new DirectoryInfo(Root).GetDirectories();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        var inside = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var dir in all)
        {
            try
            {
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0 || InUse(dir))
                    continue;
                var latest = dir.GetDirectories().Select(d => d.CreationTimeUtc).Append(dir.CreationTimeUtc).Max();
                if (DateTime.UtcNow - latest < age)
                    continue;
                foreach (var f in dir.EnumerateFiles("*", inside))
                    f.Attributes = FileAttributes.Normal;
                dir.Delete(true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Fichier encore ouvert : il partira à un prochain démarrage.
            }
        }
    }
}

// Flux NTFS « Zone.Identifier » : recopié de l'archive vers chaque fichier extrait, Windows applique alors ses protections habituelles.
internal static class Zone
{
    const string Stream = ":Zone.Identifier";
    const string Internet = "[ZoneTransfer]\r\nZoneId=3\r\n";
    const int SharingViolation = unchecked((int)0x80070020);

    internal static string? Read(string path)
    {
        try
        {
            return File.ReadAllText(path + Stream);
        }
        // Marque présente mais illisible (fichier occupé, accès refusé) : dans le doute, « Internet ».
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex.HResult == SharingViolation) { return Internet; }
        catch (Exception ex) when (ex is IOException or NotSupportedException) { return null; }
    }

    // Numéro de zone d'une marque ; illisible = Internet (3).
    internal static int Id(string mark)
    {
        foreach (string line in mark.Split('\n'))
            if (line.Trim() is var l && l.StartsWith("ZoneId=", StringComparison.OrdinalIgnoreCase) && int.TryParse(l[7..], out int id)
                && id is >= 0 and <= 4)
                return id;
        return 3;
    }

    internal static void Write(string path, string content)
    {
        try
        {
            File.WriteAllText(path + Stream, content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Volume sans flux nommés (FAT, partage) : comme l'Explorateur, pas de marque possible.
        }
    }
}
