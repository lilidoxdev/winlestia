// Menu « Nouveau » : modèles lus dans HKCR\.ext\ShellNew et HKCR\.ext\<ProgID>\ShellNew.
//
// Branchement :
//   await NewItems.LoadAsync()                    lit le registre hors du fil d'interface (une fois ; LoadAsync(true) relit).
//   NewItems.Cached                               dernière liste connue, triée, raccourci en tête (vide avant le premier chargement).
//   modele.Name / modele.Icon                     texte du menu et image 16 px figée (null si Windows n'en donne pas).
//   var r = await NewItems.CreateAsync(hwnd, dossier, modele, watch)
//                                                 crée par IFileOperation avec un nom libre ; passer r à journal.Record et ApplyResult.
//   NewItems.CreatedPath(r)                       chemin créé, à renommer aussitôt (null = échec, voir r.Error). Pas de renommage quand
//                                                 modele.Kind == NewItemKind.Shortcut : l'assistant de Windows prend la suite.
// NullFile, Data et FileName sont pris en charge ; Command et Handler sont ignorés, sauf pour .lnk (assistant de raccourci de Windows,
// jamais la commande du registre).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace WinlestiaFiles;

internal enum NewItemKind
{
    Empty, Data, Template, Shortcut
}

// BaseName : nom proposé, sans extension.
internal sealed record NewItemTemplate(string Extension, string Name, string BaseName, NewItemKind Kind, byte[]? Data = null,
    string? TemplatePath = null, ImageSource? Icon = null);

// Ce que le moteur lit dans Windows ; remplacé dans les tests.
internal interface INewItemSource
{
    IEnumerable<string> Extensions();
    // Valeur sous HKCR (« .txt\ShellNew », "NullFile") ; null si la clé ou la valeur manque.
    object? Value(string key, string name);
    bool HasKey(string key);
    string? TypeName(string extension);
    // « @fichier.dll,-123 » -> texte traduit ; les autres textes sont rendus tels quels.
    string? Localize(string text);
    ImageSource? Icon(string extension, string? iconPath);
    IReadOnlyList<string> TemplateFolders();
    bool FileExists(string path);
}

internal static class NewItems
{
    const int MaxData = 4 * 1024 * 1024;

    internal static INewItemSource Source = new WindowsNewItemSource();
    // Lance l'assistant de raccourci sur un .lnk vide ; remplacé dans les tests.
    internal static Func<string, bool> ShortcutWizard = StartWizard;

    static readonly object gate = new();
    static Task<IReadOnlyList<NewItemTemplate>>? loading;
    static volatile IReadOnlyList<NewItemTemplate> cached = Array.Empty<NewItemTemplate>();
    internal static IReadOnlyList<NewItemTemplate> Cached => cached;

    internal static Task<IReadOnlyList<NewItemTemplate>> LoadAsync(bool reload = false)
    {
        lock (gate)
        {
            // Un chargement en cours sert à tous les demandeurs ; un échec n'est pas mémorisé.
            if (loading is { IsCompleted: false } || (!reload && loading is { IsCompletedSuccessfully: true }))
                return loading;
            var source = Source;
            return loading = ShellSta.Run("NewItems", () => cached = Read(source));
        }
    }

    internal static IReadOnlyList<NewItemTemplate> Read(INewItemSource source)
    {
        var list = new List<NewItemTemplate>();
        var folders = source.TemplateFolders();
        foreach (var ext in source.Extensions().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (ReadOne(source, ext, folders) is { } t)
                    list.Add(t);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
                or ArgumentException)
            {
                Perf.Log("shellnew " + ext + ": " + ex.Message);
            }
        }
        // Le Bloc-notes du Store déclare son document autrement que par ShellNew : le texte vide reste toujours proposé.
        if (list.Count > 0 && !list.Any(t => t.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)))
        {
            string name = source.TypeName(".txt") is { Length: > 0 } type ? type : ExtrasText.T("new.type", "TXT");
            list.Add(new NewItemTemplate(".txt", name, Staging.CleanName(ExtrasText.T("new.base", name)), NewItemKind.Empty,
                Icon: source.Icon(".txt", null)));
        }
        return list.OrderBy(t => t.Kind != NewItemKind.Shortcut).ThenBy(t => t.Name, StringComparer.Create(L.Culture, true))
            .ThenBy(t => t.Extension, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static NewItemTemplate? ReadOne(INewItemSource source, string ext, IReadOnlyList<string> folders)
    {
        if (ext.Length < 2 || ext[0] != '.' || ext.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return null;
        var keys = new List<string> { ext + @"\ShellNew" };
        if (source.Value(ext, "") is string { Length: > 0 } progId)
            keys.Add(ext + "\\" + progId + @"\ShellNew");
        foreach (var key in keys.Where(source.HasKey))
        {
            NewItemKind kind;
            byte[]? data = null;
            string? template = null;
            if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                kind = NewItemKind.Shortcut;
            else if (source.Value(key, "FileName") is string file && FindTemplate(source, file, folders) is { } found)
                (kind, template) = (NewItemKind.Template, found);
            else if (Bytes(source.Value(key, "Data")) is { } bytes)
                (kind, data) = (NewItemKind.Data, bytes);
            else if (source.Value(key, "NullFile") != null)
                kind = NewItemKind.Empty;
            else
                continue;
            string name = kind == NewItemKind.Shortcut ? ExtrasText.T("new.shortcut")
                : source.TypeName(ext) is { Length: > 0 } type ? type : ExtrasText.T("new.type", ext[1..].ToUpperInvariant());
            // ItemName est le nom complet proposé par le type (« Nouveau document texte »).
            string own = source.Value(key, "ItemName") is string item ? Path.ChangeExtension(source.Localize(item) ?? "", null) ?? "" : "";
            string baseName = Staging.CleanName(own.StartsWith('@') ? "" : own);
            if (baseName.Length == 0)
                baseName = Staging.CleanName(ExtrasText.T("new.base", name));
            string? icon = source.Value(key, "IconPath") as string;
            return new NewItemTemplate(ext, name, baseName, kind, data, template, source.Icon(ext, icon));
        }
        return null;
    }

    static byte[]? Bytes(object? value) => value switch
    {
        byte[] { Length: <= MaxData } b => b,
        string { Length: <= MaxData } s => Encoding.Latin1.GetBytes(s),
        _ => null
    };

    // Chemin complet, ou nom cherché dans les dossiers de modèles. Un modèle réseau n'est jamais sondé.
    static string? FindTemplate(INewItemSource source, string file, IReadOnlyList<string> folders)
    {
        file = Environment.ExpandEnvironmentVariables(file).Trim().Trim('"');
        if (file.Length == 0 || VirtualFolders.IsUnc(file))
            return null;
        if (Path.IsPathFullyQualified(file))
            return source.FileExists(file) ? file : null;
        return Path.IsPathRooted(file) || file.Split('\\', '/').Contains("..") ? null
            : folders.Select(f => Path.Combine(f, file)).FirstOrDefault(source.FileExists);
    }

    // ---- création --------------------------------------------------------------------------------------------------

    internal static async Task<OpResult> CreateAsync(IntPtr owner, string folder, NewItemTemplate template, HashSet<string> watch)
    {
        if (folder.Length == 0 || folder.StartsWith("::", StringComparison.Ordinal) || ArchivePath.IsInside(folder)
            || ArchivePath.TrySplit(folder, out _, out _))
            return new OpResult { Error = ExtrasText.T("new.badfolder"), Aborted = true };
        string from, to;
        try
        {
            (from, to) = await Task.Run(() =>
            {
                string staged = Path.Combine(Staging.NewDir(), "model" + template.Extension);
                // Contenu réécrit (et non copié) : date du jour, ni attributs ni marque de provenance du modèle.
                File.WriteAllBytes(staged, template.Kind switch
                {
                    NewItemKind.Template => File.ReadAllBytes(template.TemplatePath!),
                    NewItemKind.Data => template.Data!,
                    _ => Array.Empty<byte>()
                });
                return (staged, Staging.Unique(folder, template.BaseName + template.Extension));
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Perf.Log("new item: " + ex.Message);
            return new OpResult { Error = ExtrasText.T("new.gone") };
        }
        var result = await FileOps.Transfer(owner, new[] { (from, to) }, false, watch);
        if (template.Kind != NewItemKind.Shortcut || CreatedPath(result) is not { } link)
            return result;
        if (await Task.Run(() => ShortcutWizard(link)))
            return result;
        Safe.Try(() => { if (new FileInfo(link) is { Exists: true, Length: 0 } empty) empty.Delete(); });
        return new OpResult { Error = ExtrasText.T("new.wizard") };
    }

    internal static string? CreatedPath(OpResult result) => result.Log.FirstOrDefault(d => d.Kind == DoneKind.Copy)?.Dst;

    // Même assistant que l'Explorateur : il complète le .lnk vide, ou le supprime si l'on annule.
    static bool StartWizard(string link)
    {
        try
        {
            string system = Environment.SystemDirectory;
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(system, "rundll32.exe"),
                "\"" + Path.Combine(system, "appwiz.cpl") + "\",NewLinkHere " + link)
            {
                UseShellExecute = false
            });
            return p != null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            Perf.Log("wizard: " + ex.Message);
            return false;
        }
    }
}

internal sealed class WindowsNewItemSource : INewItemSource
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileInfoW
    {
        public IntPtr Icon; public int Index; public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }
    const uint SHGFI_ICON = 0x100, SHGFI_SMALLICON = 0x1, SHGFI_TYPENAME = 0x400, SHGFI_USEFILEATTRIBUTES = 0x10, NORMAL = 0x80;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref FileInfoW info, uint size, uint flags);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int SHLoadIndirectString(string source, StringBuilder text, int length, IntPtr reserved);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHDefExtractIconW(string file, int index, uint flags, out IntPtr large, out IntPtr small, uint size);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

    public IEnumerable<string> Extensions() => Registry.ClassesRoot.GetSubKeyNames().Where(n => n.StartsWith('.'));

    public bool HasKey(string key)
    {
        using var k = Registry.ClassesRoot.OpenSubKey(key);
        return k != null;
    }

    public object? Value(string key, string name)
    {
        using var k = Registry.ClassesRoot.OpenSubKey(key);
        return k?.GetValue(name);
    }

    public string? TypeName(string extension)
    {
        var info = new FileInfoW();
        return SHGetFileInfoW("x" + extension, NORMAL, ref info, (uint)Marshal.SizeOf<FileInfoW>(),
            SHGFI_TYPENAME | SHGFI_USEFILEATTRIBUTES)
            == IntPtr.Zero ? null : info.TypeName;
    }

    public string? Localize(string text)
    {
        if (!text.StartsWith('@'))
            return text;
        var buffer = new StringBuilder(512);
        return SHLoadIndirectString(text, buffer, buffer.Capacity, IntPtr.Zero) == 0 ? buffer.ToString() : null;
    }

    public ImageSource? Icon(string extension, string? iconPath)
    {
        IntPtr small = IntPtr.Zero;
        if (iconPath is { Length: > 0 })
        {
            iconPath = Environment.ExpandEnvironmentVariables(iconPath);
            int comma = iconPath.LastIndexOf(','), index = 0;
            if (comma > 0 && int.TryParse(iconPath[(comma + 1)..], out index))
                iconPath = iconPath[..comma];
            if (!VirtualFolders.IsUnc(iconPath) && SHDefExtractIconW(iconPath.Trim('"'), index, 0, out var large, out small,
                32 | 16 << 16) == 0
                && large != IntPtr.Zero)
                DestroyIcon(large);
        }
        if (small == IntPtr.Zero)
        {
            var info = new FileInfoW();
            SHGetFileInfoW("x" + extension, NORMAL, ref info, (uint)Marshal.SizeOf<FileInfoW>(), SHGFI_ICON | SHGFI_SMALLICON
                | SHGFI_USEFILEATTRIBUTES);
            small = info.Icon;
        }
        if (small == IntPtr.Zero)
            return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(small, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException) { return null; }
        finally { DestroyIcon(small); }
    }

    public IReadOnlyList<string> TemplateFolders() => new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.Templates),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonTemplates),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ShellNew")
    }.Where(f => f.Length > 0).ToList();

    public bool FileExists(string path) => File.Exists(path);
}
