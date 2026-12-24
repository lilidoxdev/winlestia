// Colonnes de la vue Détails : catalogue, choix / ordre / largeur, mémorisation par dossier avec valeur par défaut.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Winlestia.Shared;

namespace WinlestiaFiles;

internal enum ColumnId
{
    Name, Modified, Created, Type, Size, Extension, Dimensions, Duration, Artist, Album, DateTaken, Cloud
}

// Lazy : demande un accès disque, lu hors du thread d'interface (ColumnLoader).
internal sealed record ColumnDef(ColumnId Id, double Width, bool Right = false, bool Lazy = false)
{
    internal const double MinWidth = 60, MaxWidth = 900;
    internal string Label => Id switch
    {
        ColumnId.Name => L.T("sort.name"),
        ColumnId.Modified => L.T("sort.modified"),
        ColumnId.Created => Words.Of("Date created", "Date de création", "Fecha de creación", "Дата создания"),
        ColumnId.Type => L.T("sort.type"),
        ColumnId.Size => L.T("sort.size"),
        ColumnId.Extension => Words.Of("Extension", "Extension", "Extensión", "Расширение"),
        ColumnId.Dimensions => Words.Of("Dimensions", "Dimensions", "Dimensiones", "Разрешение"),
        ColumnId.Duration => Words.Of("Length", "Durée", "Duración", "Длительность"),
        ColumnId.Artist => Words.Of("Artist", "Artiste", "Artista", "Исполнитель"),
        ColumnId.Album => "Album",
        ColumnId.DateTaken => Words.Of("Date taken", "Prise de vue", "Fecha de captura", "Дата съёмки"),
        _ => Words.Of("OneDrive status", "État OneDrive", "Estado de OneDrive", "Состояние OneDrive")
    };

    internal static readonly IReadOnlyList<ColumnDef> All = new ColumnDef[]
    {
        new(ColumnId.Name, 320), new(ColumnId.Modified, Metrics.ColModified), new(ColumnId.Created, Metrics.ColModified, Lazy: true),
        new(ColumnId.Type, Metrics.ColType), new(ColumnId.Size, Metrics.ColSize, Right: true), new(ColumnId.Extension, 90),
        new(ColumnId.Dimensions, 120, Lazy: true), new(ColumnId.Duration, 90, Right: true, Lazy: true),
        new(ColumnId.Artist, 160, Lazy: true),
        new(ColumnId.Album, 160, Lazy: true), new(ColumnId.DateTaken, Metrics.ColModified, Lazy: true), new(ColumnId.Cloud, 150, Lazy: true)
    };

    internal static ColumnDef Of(ColumnId id) => All.First(c => c.Id == id);
}

internal sealed record ColumnState(ColumnId Id, double Width);

// Immuable. Le nom est toujours présent et en tête.
internal sealed class ColumnSet
{
    internal IReadOnlyList<ColumnState> Columns
    {
        get;
    }

    internal ColumnSet(IEnumerable<ColumnState> columns)
    {
        var seen = new HashSet<ColumnId>();
        var list = columns.Where(c => Enum.IsDefined(c.Id) && seen.Add(c.Id)).Select(c => c with { Width = Clamp(c.Id, c.Width) }).ToList();
        int name = list.FindIndex(c => c.Id == ColumnId.Name);
        var first = name < 0 ? new ColumnState(ColumnId.Name, ColumnDef.Of(ColumnId.Name).Width) : list[name];
        if (name >= 0)
            list.RemoveAt(name);
        list.Insert(0, first);
        Columns = list;
    }

    internal static ColumnSet Default => new(new[] { ColumnId.Name, ColumnId.Modified, ColumnId.Type, ColumnId.Size }
        .Select(id => new ColumnState(id, ColumnDef.Of(id).Width)));

    static double Clamp(ColumnId id, double width) =>
        double.IsFinite(width) ? Math.Clamp(width, ColumnDef.MinWidth, ColumnDef.MaxWidth) : ColumnDef.Of(id).Width;

    internal bool Has(ColumnId id) => Columns.Any(c => c.Id == id);

    internal ColumnSet Toggle(ColumnId id) => id == ColumnId.Name ? this
        : new(Has(id) ? Columns.Where(c => c.Id != id) : Columns.Append(new ColumnState(id, ColumnDef.Of(id).Width)));

    internal ColumnSet Move(ColumnId id, int index)
    {
        var list = Columns.ToList();
        int from = list.FindIndex(c => c.Id == id);
        if (from <= 0)
            return this;
        var moved = list[from];
        list.RemoveAt(from);
        list.Insert(Math.Clamp(index, 1, list.Count), moved);
        return new(list);
    }

    internal ColumnSet Resize(ColumnId id, double width) => new(Columns.Select(c => c.Id == id ? c with { Width = width } : c));
}

// Fichier JSON propre (à côté de settings.json). Illisible ou absent : valeurs par défaut.
internal sealed class ColumnStore
{
    const int MaxFolders = 500;
    sealed class Entry
    {
        public string Id { get; set; } = "";
        public double Width
        {
            get; set;
        }
    }
    sealed class Folder
    {
        public string Path { get; set; } = "";
        public List<Entry> Columns { get; set; } = new();
    }
    sealed class Data
    {
        public List<Entry>? Default
        {
            get; set;
        }
        public List<Folder> Folders { get; set; } = new();
    }

    readonly string file;
    Data? data;

    internal ColumnStore(string file) => this.file = file;

    Data Load()
    {
        if (data != null)
            return data;
        try
        {
            if (File.Exists(file))
                data = JsonSerializer.Deserialize<Data>(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        data ??= new Data();
        data.Folders ??= new();
        return data;
    }

    static string Norm(string folder) => Path.TrimEndingDirectorySeparator(folder);

    static ColumnSet Read(List<Entry> entries) => new(entries.Where(e => Enum.TryParse<ColumnId>(e?.Id, out _))
        .Select(e => new ColumnState(Enum.Parse<ColumnId>(e.Id), e.Width)));

    static List<Entry> Write(ColumnSet set) => set.Columns.Select(c => new Entry { Id = c.Id.ToString(), Width = c.Width }).ToList();

    internal ColumnSet Get(string folder)
    {
        var d = Load();
        var hit = d.Folders.FirstOrDefault(f => string.Equals(f.Path, Norm(folder), StringComparison.OrdinalIgnoreCase));
        return hit?.Columns != null ? Read(hit.Columns) : d.Default != null ? Read(d.Default) : ColumnSet.Default;
    }

    internal void Set(string folder, ColumnSet set)
    {
        Forget(folder);
        var d = Load();
        d.Folders.Add(new Folder { Path = Norm(folder), Columns = Write(set) });
        if (d.Folders.Count > MaxFolders)
            d.Folders.RemoveRange(0, d.Folders.Count - MaxFolders);
        Save();
    }

    internal void SetDefault(ColumnSet set)
    {
        Load().Default = Write(set);
        Save();
    }

    internal void Reset(string folder)
    {
        Forget(folder);
        Save();
    }

    void Forget(string folder) => Load().Folders.RemoveAll(f => string.Equals(f.Path, Norm(folder), StringComparison.OrdinalIgnoreCase));

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            AtomicFile.WriteAllText(file, JsonSerializer.Serialize(data));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
