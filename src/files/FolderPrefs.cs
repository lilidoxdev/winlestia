// Affichage mémorisé par dossier : vue, tri, groupement, taille d'icône et, au besoin, colonnes.
//
// Branchement :
//   static readonly FolderPrefs prefs = new(Path.Combine(FilesSettings.Dir, "folders.json"));
//   var vue = prefs.Get(dossier, parDefaut)      préférence du dossier, sinon celle posée par SetDefault, sinon parDefaut (les réglages
//                                                généraux de FilesSettings).
//   prefs.Set(dossier, vue)                      mémorise ; prefs.Reset(dossier) oublie ; prefs.ResetAll() oublie tous les dossiers.
//   prefs.SetDefault(vue)                        « Appliquer à tous les dossiers » : nouvelle valeur par défaut, dossiers oubliés.
//   prefs.Has(dossier)                           vrai si le dossier a sa propre préférence.
// Columns = null : les colonnes restent gérées par ColumnStore (columns.json). Ne remplir Columns que pour abandonner ce fichier.
// Même mécanisme que Settings.cs : fichier illisible mis de côté en .bak, écriture atomique, relecture du disque sous mutex avant
// d'écrire (deux instances ne s'effacent pas). Un fichier verrouillé garde le changement en mémoire et le réécrit au suivant.
// Fil d'interface seulement.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Winlestia.Shared;

namespace WinlestiaFiles;

// View : "details", "list", "medium" ou "large", comme dans Settings. IconSize en pixels logiques, 0 = taille de la vue.
internal sealed record FolderView(string View, SortSpec Sort, GroupSpec Group, int IconSize = 0, ColumnSet? Columns = null)
{
    internal const int MinIcon = 16, MaxIcon = 256;
    internal static readonly string[] Views = { "details", "list", "medium", "large", "huge", "small", "tiles", "content" };
    internal static FolderView Default => new("details", SortSpec.Default, GroupSpec.None);
}

internal sealed class FolderPrefs
{
    internal const int MaxFolders = 1000, MaxBytes = 1024 * 1024;

    sealed class Column
    {
        public string Id { get; set; } = "";
        public double Width
        {
            get; set;
        }
    }
    sealed class Entry
    {
        public string? Path
        {
            get; set;
        }
        public string? View
        {
            get; set;
        }
        public string? Sort
        {
            get; set;
        }
        public bool Ascending { get; set; } = true;
        public bool MixFolders
        {
            get; set;
        }   // absent (ancien fichier) = dossiers à part
        public string? Group
        {
            get; set;
        }
        public bool GroupAscending { get; set; } = true;
        public int IconSize
        {
            get; set;
        }
        public List<Column>? Columns
        {
            get; set;
        }
    }
    sealed class Data
    {
        public Entry? Default
        {
            get; set;
        }
        // Du plus ancien au plus récent : les premiers sont oubliés quand le fichier est plein.
        public List<Entry?>? Folders
        {
            get; set;
        }
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Extra
        {
            get; set;
        }
    }

    static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    readonly string file;
    readonly List<Action<Data>> pending = new();
    Data? data;

    internal FolderPrefs(string file) => this.file = file;

    static string Norm(string folder) => System.IO.Path.TrimEndingDirectorySeparator(folder);
    static bool Is(Entry? e, string folder) => string.Equals(e?.Path, folder, StringComparison.OrdinalIgnoreCase);

    internal bool Has(string folder) => Current().Folders!.Any(e => Is(e, Norm(folder)));

    internal FolderView Get(string folder, FolderView? fallback = null)
    {
        var d = Current();
        var basis = d.Default != null ? ToView(d.Default, fallback ?? FolderView.Default) : fallback ?? FolderView.Default;
        return d.Folders!.FindLast(e => Is(e, Norm(folder))) is { } hit ? ToView(hit, basis) : basis;
    }

    internal void Set(string folder, FolderView view)
    {
        string path = Norm(folder);
        if (path.Length == 0)
            return;
        var entry = ToEntry(view);
        entry.Path = path;
        Change(d =>
        {
            d.Folders!.RemoveAll(e => Is(e, path));
            d.Folders.Add(entry);
        });
    }

    internal void Reset(string folder)
    {
        string path = Norm(folder);
        if (Has(path))
            Change(d => d.Folders!.RemoveAll(e => Is(e, path)));
    }

    internal void ResetAll() => Change(d => (d.Default, d.Folders) = (null, new()));

    internal void SetDefault(FolderView view)
    {
        var entry = ToEntry(view);
        Change(d => (d.Default, d.Folders) = (entry, new()));
    }

    // ---- conversion ------------------------------------------------------------------------------------------------

    static Entry ToEntry(FolderView v) => new()
    {
        View = v.View,
        Sort = v.Sort.Column.ToString(),
        Ascending = v.Sort.Ascending,
        MixFolders = v.Sort.Mixed,
        Group = v.Group.By.ToString(),
        GroupAscending = v.Group.Ascending,
        IconSize = v.IconSize,
        Columns = v.Columns?.Columns.Select(c => new Column { Id = c.Id.ToString(), Width = c.Width }).ToList()
    };

    // Toute valeur inconnue (fichier modifié à la main ou version plus récente) reprend celle de basis.
    static FolderView ToView(Entry e, FolderView basis) => new(
        FolderView.Views.Contains(e.View) ? e.View! : basis.View,
        Parse<SortColumn>(e.Sort) is { } sort ? new SortSpec(sort, e.Ascending, e.MixFolders) : basis.Sort,
        Parse<GroupBy>(e.Group) is { } group ? new GroupSpec(group, e.GroupAscending) : basis.Group,
        e.IconSize <= 0 ? 0 : Math.Clamp(e.IconSize, FolderView.MinIcon, FolderView.MaxIcon),
        e.Columns == null ? basis.Columns : new ColumnSet(e.Columns.Where(c => Parse<ColumnId>(c?.Id) != null)
            .Select(c => new ColumnState(Parse<ColumnId>(c.Id)!.Value, c.Width))));

    static T? Parse<T>(string? text) where T : struct, Enum =>
        Enum.TryParse<T>(text, true, out var value) && Enum.IsDefined(value) ? value : null;

    // ---- fichier ---------------------------------------------------------------------------------------------------

    Data Current()
    {
        if (data == null && !TryRead(out data))
            data = null;
        return data ?? new Data { Folders = new() };
    }

    // Faux si le fichier existe mais ne peut pas être lu pour l'instant : ne surtout pas l'écraser.
    bool TryRead(out Data? read)
    {
        read = new Data { Folders = new() };
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists)
                return true;
            // Marge au-dessus de la taille écrite ; au-delà, le fichier n'est pas de nous.
            if (info.Length > MaxBytes * 4L)
                throw new JsonException("size");
            read = JsonSerializer.Deserialize<Data>(File.ReadAllText(file)) ?? throw new JsonException("null");
            read.Folders ??= new();
            read.Folders.RemoveAll(e => string.IsNullOrEmpty(e?.Path));
            return true;
        }
        catch (JsonException)
        {
            read = new Data { Folders = new() };
            try
            {
                File.Move(file, System.IO.Path.ChangeExtension(file, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".bak"), true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { read = null; return false; }
    }

    void Change(Action<Data> change)
    {
        var memory = Current();
        change(memory);
        data = memory;
        pending.Add(change);
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(file)
            .ToUpperInvariant())))[..24];
        using var mutex = new Mutex(false, "Winlestia.Files.FolderPrefs." + key);
        bool held = false;
        try
        {
            try
            {
                held = mutex.WaitOne(2000);
            }
            catch (AbandonedMutexException) { held = true; }
            if (!held || !TryRead(out var disk))
                return;
            // Les changements non encore écrits sont rejoués sur la version du disque.
            foreach (var p in pending)
                p(disk!);
            string json = Bound(disk!);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(file))!);
            AtomicFile.WriteAllText(file, json);
            data = disk;
            pending.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Perf.Log("folder prefs: " + ex.Message); }
        finally
        {
            if (held)
                mutex.ReleaseMutex();
            if (pending.Count > MaxFolders)
                pending.RemoveRange(0, pending.Count - MaxFolders);
        }
    }

    static string Bound(Data d)
    {
        var list = d.Folders!;
        if (list.Count > MaxFolders)
            list.RemoveRange(0, list.Count - MaxFolders);
        while (true)
        {
            string json = JsonSerializer.Serialize(d, Options);
            if (Encoding.UTF8.GetByteCount(json) <= MaxBytes || list.Count == 0)
                return json;
            list.RemoveRange(0, Math.Max(1, list.Count / 4));
        }
    }
}
