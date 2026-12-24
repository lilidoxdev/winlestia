// Modèle d'élément, collection à notification unique et tri en mémoire (ne réénumère jamais le disque).
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace WinlestiaFiles;

// Éléments cachés (Ctrl+H) et fichiers protégés du système (cachés ET système), ces derniers derrière leur propre réglage.
internal static class HiddenRule
{
    internal static bool System;

    internal static FileAttributes Skip(bool hidden) => hidden ? 0 : FileAttributes.Hidden | FileAttributes.System;

    internal static bool Off(FileAttributes a, bool hidden) => (a & Skip(hidden)) != 0
        || (!System && (a & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System));
}

internal enum SortColumn
{
    // Les quatre premières sont les clés de départ des réglages ; ordre partagé avec FilesSettings.Keys.
    Name, Modified, Type, Size, Extension, Created, Dimensions, Duration, Artist, Album, DateTaken, Cloud
}
// Les dossiers restent groupés avant les fichiers, dans les deux sens ; Mixed les mélange, chacun selon sa propre valeur. Par défaut :
// date de modification, la plus récente d'abord.
internal sealed record SortSpec(SortColumn Column, bool Ascending, bool Mixed = false)
{
    internal static readonly SortSpec Default = new(SortColumn.Modified, false);
}

public sealed class FileItem : INotifyPropertyChanged
{
    // Chemins actuellement coupés vers le presse-papiers (thread UI seulement) : lus quand un conteneur se lie, levés par élément via
    // RaiseCut().
    internal static HashSet<string> CutPaths = new(StringComparer.OrdinalIgnoreCase);
    public event PropertyChangedEventHandler? PropertyChanged;
    public double CutOpacity => CutPaths.Count > 0 && CutPaths.Contains(FullPath) ? 0.5 : 1.0;
    internal void RaiseCut() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CutOpacity)));
    // Surbrillance de survol du glisser (une ligne / tuile de dossier qui recevrait le dépôt).
    public bool DropHot
    {
        get; private set;
    }
    internal void SetDrop(bool on)
    {
        if (DropHot == on)
            return;
        DropHot = on;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DropHot)));
    }
    // Posé une fois par la fenêtre : points de code Material Symbols quand la police est livrée, Segoe Fluent sinon.
    internal static bool UseMaterial;
    internal FileItem(string name, string fullPath, bool isDir, long size, DateTime modified, string type)
    {
        Name = name;
        FullPath = fullPath;
        IsDir = isDir;
        Size = size;
        Modified = modified;
        TypeLabel = type;
    }
    public string Name
    {
        get;
    }
    // Nom affiché dans la liste : sans extension quand l'option le demande ; Name reste le nom réel (tri, renommage, chemins).
    internal static bool HideExtensions;
    public string DisplayName => PaneActions.DisplayName(Name, IsDir, HideExtensions);
    public string FullPath
    {
        get;
    }
    public bool IsDir
    {
        get;
    }
    public long Size
    {
        get;
    }
    public DateTime Modified
    {
        get;
    }
    public string TypeLabel
    {
        get;
    }
    // Recherche profonde seulement : dossier du résultat relatif au dossier recherché ("" = le dossier lui-même).
    public string Where { get; internal set; } = "";
    public string Icon => IsDir ? (UseMaterial ? "" : "") : (UseMaterial ? "" : "");
    // Clé de tri lue sur le disque (colonne paresseuse) : posée par le dernier tri, null si elle n'a pas été lue ou manque.
    internal SortColumn LazyFor;
    internal IComparable? LazyKey;
    public string ModifiedText => L.DateTime(Modified);
    public string SizeText => IsDir ? "" : L.Bytes(Size);

    // Lit les informations d'un chemin (thread de travail, une lecture find-data) ; null s'il a disparu.
    internal static FileItem? Probe(string path, Dictionary<string, string> types)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            return info.Exists ? From(info, types) : null;
        }
        catch { return null; }
    }

    // Appelé sur le thread d'énumération : un FileSystemInfo issu d'une énumération porte déjà les find-data (pas d'E/S
    // supplémentaire).
    internal static FileItem From(ref System.IO.Enumeration.FileSystemEntry e, Dictionary<string, string> types)
    {
        string name = e.FileName.ToString(), full = e.ToFullPath();
        if (e.IsDirectory)
            return new FileItem(name, full, true, 0, e.LastWriteTimeUtc.LocalDateTime, L.T("type.folder"));
        string ext = Path.GetExtension(name);
        if (!types.TryGetValue(ext, out var type))
            types[ext] = type = ext.Length > 1 ? L.T("type.fileext", ext.Substring(1).ToUpperInvariant()) : L.T("type.file");
        return new FileItem(name, full, false, e.Length, e.LastWriteTimeUtc.LocalDateTime, type);
    }

    internal static FileItem From(FileSystemInfo info, Dictionary<string, string> types)
    {
        bool dir = (info.Attributes & FileAttributes.Directory) != 0;
        if (dir)
            return new FileItem(info.Name, info.FullName, true, 0, info.LastWriteTime, L.T("type.folder"));
        string ext = Path.GetExtension(info.Name);
        if (!types.TryGetValue(ext, out var type))
            types[ext] = type = ext.Length > 1 ? L.T("type.fileext", ext.Substring(1).ToUpperInvariant()) : L.T("type.file");
        return new FileItem(info.Name, info.FullName, false, info is FileInfo f ? f.Length : 0, info.LastWriteTime, type);
    }
}

// Les changements groupés lèvent un seul Reset (la vue de collection de liste de WPF rejette les notifications Add multi-éléments).
internal sealed class RangeObservableCollection<T> : ObservableCollection<T>
{
    internal void AddRange(IEnumerable<T> items)
    {
        CheckReentrancy();
        ((List<T>)Items).AddRange(items);
        Notify();
    }
    // diagnostic : nombre de réécritures complètes de la liste (l'auto-test de rafraîchissement n'en attend aucune pour de petits
    // changements)
    internal static int Resets;
    internal void Reset(IEnumerable<T>? items)
    {
        CheckReentrancy();
        Resets++;
        var list = (List<T>)Items;
        list.Clear();
        if (items != null)
            list.AddRange(items);
        Notify();
    }
    void Notify()
    {
        OnPropertyChanged(new PropertyChangedEventArgs("Count"));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}

internal static class FileSort
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);

    // Ordre naturel des noms en départage ; dossiers groupés d'abord, sauf si le spec les mélange.
    internal static Comparison<FileItem> Comparer(SortSpec spec) => Comparer(spec, i => i.LazyFor == spec.Column ? i.LazyKey : null);

    // Colonnes dont la valeur demande une lecture du fichier : jamais sur le fil de l'interface.
    internal static bool Lazy(SortColumn column) => column >= SortColumn.Created;

    static Comparison<FileItem> Comparer(SortSpec spec, Func<FileItem, IComparable?> key)
    {
        int sign = spec.Ascending ? 1 : -1;
        return (a, b) =>
        {
            if (!spec.Mixed && a.IsDir != b.IsDir)
                return a.IsDir ? -1 : 1;
            int c = spec.Column switch
            {
                SortColumn.Modified => a.Modified.CompareTo(b.Modified),
                SortColumn.Type => string.Compare(a.TypeLabel, b.TypeLabel, StringComparison.OrdinalIgnoreCase),
                SortColumn.Size => a.Size.CompareTo(b.Size),
                SortColumn.Extension => string.Compare(ColumnText.Immediate(a, ColumnId.Extension),
                    ColumnText.Immediate(b, ColumnId.Extension),
                    StringComparison.OrdinalIgnoreCase),
                SortColumn.Name => StrCmpLogicalW(a.Name, b.Name),
                _ => Compare(key(a), key(b))
            };
            return c != 0 ? c * sign : StrCmpLogicalW(a.Name, b.Name);
        };
    }

    static int Compare(IComparable? a, IComparable? b) => a is string x && b is string y
        ? string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase)
        : a == null ? (b == null ? 0 : -1) : b == null ? 1 : a.CompareTo(b);

    // Tri avec lecture des clés paresseuses (fil de travail) ; `stop` abandonne la lecture.
    // Les éléments ne reçoivent leur clé qu'à la fin :
    // deux tris concurrents ne se gênent pas.
    internal static List<FileItem> Read(IReadOnlyList<FileItem> source, SortSpec spec, Func<bool> stop)
    {
        if (!Lazy(spec.Column))
            return Sorted(source, spec);
        var id = Enum.Parse<ColumnId>(spec.Column.ToString());
        var keys = new Dictionary<FileItem, IComparable?>(source.Count);
        var reader = new System.Threading.Thread(() =>
        {
            foreach (var item in source)
            {
                if (stop())
                    return;
                keys[item] = ColumnText.ReadKey(item.FullPath, id);
            }
        })
        {
            IsBackground = true,
            Name = "sort-keys"
        };
        reader.SetApartmentState(System.Threading.ApartmentState.STA);
        reader.Start();
        reader.Join();
        var list = new List<FileItem>(source);
        if (stop())
            return list;
        list.Sort(Comparer(spec, i => keys.GetValueOrDefault(i)));
        foreach (var (item, key) in keys)
            (item.LazyFor, item.LazyKey) = (spec.Column, key);
        return list;
    }

    // Tri immédiat : une colonne paresseuse se contente des clés déjà lues, le nom départage.
    internal static List<FileItem> Sorted(IEnumerable<FileItem> source, SortSpec spec)
    {
        var list = new List<FileItem>(source);
        list.Sort(Comparer(spec));
        return list;
    }
}
