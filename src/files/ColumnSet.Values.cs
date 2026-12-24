// Valeurs de colonnes : textes immédiats, état OneDrive (attributs seuls) et lecture paresseuse annulable des propriétés shell.
// Un fichier « en ligne seulement » n'est jamais ouvert : aucune lecture ne peut donc le télécharger.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace WinlestiaFiles;

internal enum CloudState
{
    None, OnlineOnly, Available, AlwaysKept
}

internal static class CloudStatus
{
    const int RecallOnOpen = 0x40000, Pinned = 0x80000, Unpinned = 0x100000, RecallOnData = 0x400000;

    internal static bool WouldRecall(FileAttributes a) => ((int)a & (RecallOnOpen | RecallOnData)) != 0
        || (a & FileAttributes.Offline) != 0;

    internal static CloudState From(FileAttributes a, bool inSyncRoot)
    {
        bool pinned = ((int)a & Pinned) != 0;
        if (!inSyncRoot && !pinned && ((int)a & (Unpinned | RecallOnOpen | RecallOnData)) == 0)
            return CloudState.None;
        if (pinned)
            return CloudState.AlwaysKept;
        return WouldRecall(a) ? CloudState.OnlineOnly : CloudState.Available;
    }

    static readonly string[] Roots = new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }
        .Select(Environment.GetEnvironmentVariable).Where(v => !string.IsNullOrEmpty(v)).Select(v =>
        Path.TrimEndingDirectorySeparator(v!) + "\\")
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal static bool InSyncRoot(string path) => Roots.Any(r => (path + "\\").StartsWith(r, StringComparison.OrdinalIgnoreCase));

    internal static string Text(CloudState s) => s switch
    {
        CloudState.OnlineOnly => Words.Of("Online only", "En ligne seulement", "Solo en línea", "Только в сети"),
        CloudState.Available => Words.Of("Available", "Disponible", "Disponible", "Доступно"),
        CloudState.AlwaysKept => Words.Of("Always kept", "Toujours conservé", "Siempre conservado", "Всегда на устройстве"),
        _ => ""
    };
}

internal static class ColumnText
{
    // Colonnes sans accès disque ; "" pour les colonnes paresseuses.
    internal static string Immediate(FileItem item, ColumnId id) => id switch
    {
        ColumnId.Name => item.Name,
        ColumnId.Modified => item.ModifiedText,
        ColumnId.Type => item.TypeLabel,
        ColumnId.Size => item.SizeText,
        ColumnId.Extension => item.IsDir ? "" : Path.GetExtension(item.Name).TrimStart('.').ToLowerInvariant(),
        _ => ""
    };

    internal static string Duration(ulong ticks)
    {
        var t = TimeSpan.FromTicks((long)Math.Min(ticks, (ulong)TimeSpan.MaxValue.Ticks));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    // Lecture bloquante (thread de travail STA). Seuls les attributs sont lus pour un fichier non présent sur le disque.
    internal static string Read(string path, ColumnId id)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if (id == ColumnId.Cloud)
                return CloudStatus.Text(CloudStatus.From(attributes, CloudStatus.InSyncRoot(path)));
            if (id == ColumnId.Created)
                return L.DateTime(File.GetCreationTime(path));
            if ((attributes & FileAttributes.Directory) != 0 || CloudStatus.WouldRecall(attributes))
                return "";
            return Shell(path, id);
        }
        catch { return ""; }
    }

    // Clé de tri d'une colonne paresseuse (mêmes règles de lecture) : nombre, texte, surface et largeur, ou null si
    // la valeur manque.
    internal static IComparable? ReadKey(string path, ColumnId id)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if (id == ColumnId.Cloud)
                return (long)CloudStatus.From(attributes, CloudStatus.InSyncRoot(path));
            if (id == ColumnId.Created)
                return File.GetCreationTimeUtc(path).Ticks;
            if ((attributes & FileAttributes.Directory) != 0 || CloudStatus.WouldRecall(attributes))
                return null;
            return ShellValue(path, id);
        }
        catch { return null; }
    }

    static string Shell(string path, ColumnId id) => ShellValue(path, id) switch
    {
        null => "",
        string s => s,
        long v when id == ColumnId.Duration => Duration((ulong)v),
        long v when id == ColumnId.DateTaken => L.DateTime(DateTime.FromFileTimeUtc(v).ToLocalTime()),
        ValueTuple<long, uint> d => $"{d.Item2} × {d.Item1 / d.Item2}",
        _ => ""
    };

    static IComparable? ShellValue(string path, ColumnId id)
    {
        var iid = typeof(IShellItem2).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var item) != 0)
            return null;
        try
        {
            switch (id)
            {
                case ColumnId.Artist:
                    return Str(item, "System.Music.Artist");
                case ColumnId.Album:
                    return Str(item, "System.Music.AlbumTitle");
                case ColumnId.Duration:
                    return Key("System.Media.Duration", out var d)
                    && item.GetUInt64(ref d, out var ticks) == 0 ? (long)Math.Min(ticks, long.MaxValue) : null;
                case ColumnId.DateTaken:
                    return Key("System.Photo.DateTaken", out var t) && item.GetFileTime(ref t, out var ft) == 0 && ft > 0
                        ? ft : null;
                case ColumnId.Dimensions:
                    foreach (var (w, h) in new[] { ("System.Image.HorizontalSize", "System.Image.VerticalSize"),
                        ("System.Video.FrameWidth", "System.Video.FrameHeight") })
                        if (Key(w, out var kw) && Key(h, out var kh) && item.GetUInt32(ref kw, out var x) == 0
                            && item.GetUInt32(ref kh, out var y) == 0 && x > 0 && y > 0)
                            return ((long)x * y, x);
                    return null;
                default:
                    return null;
            }
        }
        finally { Marshal.ReleaseComObject(item); }
    }

    static string? Str(IShellItem2 item, string name)
    {
        if (!Key(name, out var key) || item.GetString(ref key, out var p) != 0)
            return null;
        try
        {
            return Marshal.PtrToStringUni(p) is { Length: > 0 } text ? text : null;
        }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    static bool Key(string name, out PropertyKey key) => PSGetPropertyKeyFromName(name, out key) == 0;

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr bind, ref Guid iid, out IShellItem2 item);
    [DllImport("propsys.dll", CharSet = CharSet.Unicode)] static extern int PSGetPropertyKeyFromName(string name, out PropertyKey key);

    // Ordre de la vtable : IShellItem (5 méthodes) puis IShellItem2.
    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem2
    {
        void BindToHandler(); void GetParent(); void GetDisplayName(); void GetAttributes(); void Compare();
        void GetPropertyStore(); void GetPropertyStoreWithCreateObject(); void GetPropertyStoreForKeys(); void GetPropertyDescriptionList();
        void Update(); void GetProperty(); void GetCLSID();
        [PreserveSig] int GetFileTime(ref PropertyKey key, out long value);
        [PreserveSig] int GetInt32(ref PropertyKey key, out int value);
        [PreserveSig] int GetString(ref PropertyKey key, out IntPtr value);
        [PreserveSig] int GetUInt32(ref PropertyKey key, out uint value);
        [PreserveSig] int GetUInt64(ref PropertyKey key, out ulong value);
    }
}

// File d'attente sur un thread STA créé à la demande et terminé dès qu'elle est vide (rien au repos). Dernière demande servie
// d'abord (les lignes à l'écran). Une demande annulée n'est ni lue ni rappelée.
internal sealed class ColumnLoader
{
    readonly Stack<(string Path, ColumnId Id, CancellationToken Token, Action<string> Done)> queue = new();
    readonly Dictionary<(string, ColumnId, long), string> cache = new();
    readonly Func<string, ColumnId, string> read;
    bool running;

    internal ColumnLoader(Func<string, ColumnId, string>? read = null) => this.read = read ?? ColumnText.Read;

    internal bool Idle
    {
        get
        {
            lock (queue)
                return !running;
        }
    }

    // `done` est appelé sur le thread de travail (ou immédiatement si la valeur est en cache) : à reposter sur l'interface.
    internal void Request(string path, ColumnId id, DateTime modified, CancellationToken token, Action<string> done)
    {
        string? known;
        lock (queue)
        {
            var cacheKey = (path, id, modified.Ticks);
            // L'état OneDrive change sans toucher la date : jamais mis en cache.
            if (id == ColumnId.Cloud || !cache.TryGetValue(cacheKey, out known))
            {
                queue.Push((path, id, token, value =>
                {
                    lock (queue)
                    {
                        if (cache.Count > 5000)
                            cache.Clear();
                        cache[cacheKey] = value;
                    }
                    done(value);
                }
                ));
                if (running)
                    return;
                running = true;
                var thread = new Thread(Run) { IsBackground = true, Name = "columns", Priority = ThreadPriority.BelowNormal };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                return;
            }
        }
        if (!token.IsCancellationRequested)
            done(known);
    }

    void Run()
    {
        while (true)
        {
            (string Path, ColumnId Id, CancellationToken Token, Action<string> Done) job;
            lock (queue)
            {
                if (queue.Count == 0)
                {
                    running = false;
                    return;
                }
                job = queue.Pop();
            }
            if (job.Token.IsCancellationRequested)
                continue;
            try
            {
                string value = read(job.Path, job.Id);
                if (!job.Token.IsCancellationRequested)
                    job.Done(value);
            }
            catch (Exception) { /* valeur illisible : la cellule reste vide */ }
        }
    }
}
