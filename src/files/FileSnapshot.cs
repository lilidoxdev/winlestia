// Ce qu'une opération a laissé sur le disque, pour ne jamais annuler autre chose : identité (volume et numéro de fichier) et, pour une
// copie, le contenu d'un dossier résumé (noms, tailles, dates), borné. Sans UI ; toujours appelé hors du fil d'interface.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace WinlestiaFiles;

internal enum SnapMatch
{
    Same, Modified, Other, Unsure
}

internal sealed record FileSnapshot(bool Exists, bool IsDir, (ulong Volume, ulong Low, ulong High)? Id, long Size, DateTime Written,
    DateTime Created, int Count, ulong Hash, bool Complete, bool Deep = false)
{
    // Au-delà, le contenu n'est pas garanti : l'annulation demande confirmation.
    internal static int MaxEntries = 20000;

    static readonly FileSnapshot Missing = new(false, false, null, 0, default, default, 0, 0, true);

    internal static FileSnapshot Take(string path, bool deep)
    {
        try
        {
            path = Links.Exact(path);
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!info.Exists)
                return Missing;
            bool dir = info is DirectoryInfo;
            var tree = deep && dir ? Tree((DirectoryInfo)info) : (Count: 0, Size: 0L, Hash: 0UL, Complete: true);
            return new FileSnapshot(true, dir, IdOf(path), info is FileInfo f ? f.Length : tree.Size, info.LastWriteTimeUtc,
                info.CreationTimeUtc, tree.Count, tree.Hash, tree.Complete);
        }
        catch (Exception)
        {
            return Missing with
            {
                Complete = false
            };   // illisible : dans le doute, on demandera
        }
    }

    // `now` : l'état présent au même chemin. `content` : le contenu compte aussi (annuler une copie), pas seulement l'identité.
    internal SnapMatch Compare(FileSnapshot now, bool content)
    {
        bool ids = Id != null && now.Id != null;
        if (ids && Id != now.Id)
            return SnapMatch.Other;
        if (!Complete || !now.Complete)
            return SnapMatch.Unsure;
        if (!Exists || !now.Exists)
            return now.Exists ? SnapMatch.Other : SnapMatch.Same;   // disparu : l'opération le dira elle-même
        if (IsDir != now.IsDir)
            return SnapMatch.Other;
        bool same = Size == now.Size && Count == now.Count && Hash == now.Hash && (IsDir || Written == now.Written);
        if (content && !same)
            return SnapMatch.Modified;
        if (!ids && !(IsDir ? Created == now.Created : Size == now.Size && Written == now.Written))
            return SnapMatch.Unsure;
        return SnapMatch.Same;
    }

    // La photo d'un élément laissé par une opération. `early` : celle prise par l'opération même. Si elle ne dit rien du contenu d'un
    // dossier, il se lit plus tard ; s'il n'est déjà plus là, ou n'est plus le même, seule l'identité compte et l'annulation demandera.
    internal static FileSnapshot After(string path, bool deep, FileSnapshot? early)
    {
        if (early is { Deep: true } || early is { Complete: true } && (!deep || !early.IsDir))
            return early;
        var late = Take(path, deep);
        if (early == null)
            return late.Exists ? late : late with
            {
                Complete = false
            };
        return late.Exists && early.Compare(late, false) == SnapMatch.Same ? late : early with
        {
            Complete = false
        };
    }

    // Les liens et points de jonction comptent comme une entrée, sans être suivis. Les dossiers de OneDrive le sont.
    static (int Count, long Size, ulong Hash, bool Complete) Tree(DirectoryInfo root)
    {
        int count = 0;
        long size = 0;
        ulong hash = 0;
        var todo = new Stack<(DirectoryInfo Dir, string Prefix)>();
        todo.Push((root, ""));
        try
        {
            while (todo.Count > 0)
            {
                var (dir, prefix) = todo.Pop();
                foreach (var e in dir.EnumerateFileSystemInfos("*",
                    new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                {
                    if (++count > MaxEntries)
                        return (count, size, hash, false);
                    string name = prefix + e.Name;
                    bool folder = (e.Attributes & FileAttributes.Directory) != 0;
                    long length = e is FileInfo f ? f.Length : -1;
                    size += Math.Max(0, length);
                    // somme : l'ordre d'énumération n'a pas d'importance
                    hash += Mix(name, length, folder ? 0 : e.LastWriteTimeUtc.Ticks);
                    if (folder && !Links.IsLink(e))
                        todo.Push(((DirectoryInfo)e, name + "\\"));
                }
            }
        }
        catch (Exception)
        {
            return (count, size, hash, false);
        }
        return (count, size, hash, true);
    }

    internal static ulong Mix(string name, long length, long ticks)
    {
        ulong h = 14695981039346656037;
        foreach (char c in name)
            h = (h ^ c) * 1099511628211;
        h = (h ^ (ulong)length) * 1099511628211;
        h = (h ^ (ulong)ticks) * 1099511628211;
        return h ^ (h >> 29);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileIdInfo
    {
        public ulong Volume, Low, High;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags,
        IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out FileIdInfo info, int size);

    // Accès 0 : n'ouvre pas le contenu, ne gêne personne. Null quand le système de fichiers n'a pas d'identifiant (certains partages).
    static (ulong, ulong, ulong)? IdOf(string path)
    {
        using var file = CreateFileW(path, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open,
            0x02000000 | 0x00200000 /* BACKUP_SEMANTICS | OPEN_REPARSE_POINT */, IntPtr.Zero);
        if (file.IsInvalid || !GetFileInformationByHandleEx(file, 18 /* FileIdInfo */, out var info, Marshal.SizeOf<FileIdInfo>())
            || (info.Low | info.High) == 0)
            return null;
        return (info.Volume, info.Low, info.High);
    }
}

// Le contenu d'un dossier au fur et à mesure que le shell le pose, résumé comme FileSnapshot.Tree : aucun parcours, et ce qu'un autre
// programme y ajoute n'est pas pris pour une partie de la copie.
internal sealed class FolderContent
{
    // Seule l'annulation d'une copie regarde le contenu ; un dossier déplacé n'a besoin que de son identité.
    internal readonly bool Copied;
    readonly int prefix;
    int count;
    long size;
    ulong hash;
    bool complete = true;

    internal FolderContent(string root, bool copied) => (prefix, Copied) = (root.Length + 1, copied);

    // Vrai pour un dossier.
    internal bool Add(string path)
    {
        try
        {
            var info = new FileInfo(path);
            bool folder = (info.Attributes & FileAttributes.Directory) != 0;
            if (!Copied || !complete || ++count > FileSnapshot.MaxEntries)
            {
                complete = false;
                return folder;
            }
            long length = folder ? -1 : info.Length;
            size += Math.Max(0, length);
            hash += FileSnapshot.Mix(path[prefix..], length, folder ? 0 : info.LastWriteTimeUtc.Ticks);
            return folder;
        }
        catch (Exception)
        {
            return complete = false;   // illisible : dans le doute, on demandera
        }
    }

    internal FileSnapshot Of(FileSnapshot root) => root with
    {
        Count = count,
        Size = size,
        Hash = hash,
        Complete = root.Complete && complete,
        Deep = true
    };
}

// Les éléments qu'une entrée du journal annulera : l'identité vient de l'opération, le contenu des dossiers d'une photo en arrière-plan.
internal sealed class SnapshotSet
{
#if WINLESTIA_SELFTEST || WINLESTIA_TESTS
    internal static Task? Hold;   // tests : retient la photo prise en arrière-plan
#endif
    readonly bool deep;
    readonly Dictionary<string, FileSnapshot> asked = new(StringComparer.OrdinalIgnoreCase);   // l'état vu au dernier contrôle
    Task<Dictionary<string, FileSnapshot>> taken = null!;

    internal SnapshotSet(IEnumerable<string> paths, bool deep, IReadOnlyDictionary<string, FileSnapshot>? early = null)
    {
        this.deep = deep;
        Retake(paths, early);
    }

    internal void Retake(IEnumerable<string> paths, IReadOnlyDictionary<string, FileSnapshot>? early)
    {
        var list = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        taken = Task.Run(() =>
        {
#if WINLESTIA_SELFTEST || WINLESTIA_TESTS
            Hold?.Wait();
#endif
            return list.ToDictionary(p => p, p => FileSnapshot.After(p, deep, early?.GetValueOrDefault(p)),
                StringComparer.OrdinalIgnoreCase);
        });
    }

    // Attend la photo si elle n'est pas finie, puis compare. Rend le premier élément qui n'est plus sûrement le même.
    // `again` : après la question posée à l'utilisateur, compare aussi avec ce qui était là quand on l'a posée.
    internal Task<(SnapMatch Match, string Path)> CheckAsync(bool again = false)
    {
        var pending = taken;
        return Task.Run(async () =>
        {
            (SnapMatch Match, string Path) worst = (SnapMatch.Same, "");
            foreach (var (path, before) in await pending.ConfigureAwait(false))
            {
                var now = FileSnapshot.Take(path, deep);
                var match = before.Compare(now, deep);
                if (again && match == SnapMatch.Unsure && asked.TryGetValue(path, out var then))
                    match = then.Compare(now, deep) is var since and not SnapMatch.Same ? since : match;
                asked[path] = now;
                if (match is SnapMatch.Other or SnapMatch.Modified)
                    return (match, path);
                if (match == SnapMatch.Unsure && worst.Match == SnapMatch.Same)
                    worst = (match, path);
            }
            return worst;
        });
    }
}
