// language: C# 12, file: DisplayNames.cs, target: Windows 11 / .NET 8, nom lisible d'une entrée (affichage seulement, jamais enregistré)
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace PanneauxGlass;

internal static class DisplayNames
{
    // null = en cours de calcul, ou rien de mieux que le nom actuel. Une seule lecture par entrée et par cible.
    static readonly ConcurrentDictionary<(string Id, string Target, string Name), string?> Cache = new();
    static readonly Lazy<BlockingCollection<(string, string, string, string)>> Queue = new(StartWorker);

    // Un renommage de l'utilisateur passe toujours devant. Au premier appel, renvoie le nom actuel sans toucher au disque.
    internal static string Label(Entry e)
    {
        if (Store.State.Names.ContainsKey(e.Id))
            return e.Name;
        var key = (e.Id, e.Target, e.Name);
        if (Cache.TryGetValue(key, out var found))
            return found ?? e.Name;
        if (Cache.TryAdd(key, null))
            Queue.Value.Add((e.Id, e.Target, e.Name, e.Arguments));
        return e.Name;
    }

    static BlockingCollection<(string, string, string, string)> StartWorker()
    {
        var queue = new BlockingCollection<(string, string, string, string)>();
        var worker = new Thread(() =>
        {
            foreach (var (id, target, name, arguments) in queue.GetConsumingEnumerable())
                try
                {
                    Cache[(id, target, name)] = Resolve(target, name, arguments, ShellName, Description);
                }
                catch (Exception ex) { Store.Log("DisplayNames : " + ex.GetType().Name); }
        })
        {
            IsBackground = true,
            Name = "DisplayNames"
        };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return queue;
    }

    // Seul un nom tiré du fichier est remplacé : un nom choisi ou nettoyé à l'inventaire reste. Des arguments (PWA, profil)
    // désignent autre chose que l'exe lui-même.
    internal static string? Resolve(string target, string name, string arguments, Func<string, string?> shellName,
        Func<string, string?> description)
    {
        if (string.IsNullOrWhiteSpace(target) || target.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathRooted(target))
            return null;
        string extension = Path.GetExtension(target).ToLowerInvariant();
        if (extension is not (".lnk" or ".exe"))
            return null;
        string stem = Path.GetFileNameWithoutExtension(target);
        if (!name.Equals(stem, StringComparison.OrdinalIgnoreCase)
            && !name.Equals(CatalogueWatchRules.CleanName(stem), StringComparison.OrdinalIgnoreCase))
            return null;
        if (extension == ".lnk")
        {
            string? shown = shellName(target)?.Trim();
            if (shown != null && shown.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                shown = shown[..^4];
            // Identique au nom du fichier : aucune traduction du shell, on garde le nom nettoyé.
            return string.IsNullOrEmpty(shown) || shown.Equals(stem, StringComparison.OrdinalIgnoreCase) ? null : shown;
        }
        if (arguments.Length > 0)
            return null;
        string? text = description(target)?.Trim();
        return IsSensible(text) ? CatalogueWatchRules.CleanName(text!) : null;
    }

    static readonly Regex Generic = new(@"^(application|app|launcher|setup|program|electron|bootstrapper|stub)$|\.(exe|dll)$|[\\/\r\n]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static bool IsSensible(string? text)
        => text is { Length: >= 2 and <= 60 } && Regex.IsMatch(text, @"\p{L}{2}") && !Generic.IsMatch(text);

    static string? Description(string path) => File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).FileDescription : null;

    static string? ShellName(string path)
    {
        if (!File.Exists(path))
            return null;
        var info = new ShFileInfo();
        return SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), 0x200) == IntPtr.Zero ? null : info.DisplayName;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ShFileInfo
    {
        public IntPtr Icon; public int IconIndex; public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);
}
