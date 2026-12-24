// language: C# 12, file: DockDrop.cs, target: Windows 11 / .NET 8. Fichiers déposés sur une icône du dock : validation des chemins,
// ligne de lancement sans concaténation, activation d'une application empaquetée.
// L'objet déposé n'est jamais exécuté, seulement passé en argument.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PanneauxGlass;

internal static class DockDrop
{
    internal const int MaxPaths = 32;
    // Longueur maximale d'une ligne de commande Windows (32 767), avec de la marge pour le programme et ses arguments.
    const int MaxTotalLength = 30000;

    // Interpréteurs et hôtes qui exécuteraient ou importeraient le fichier reçu en argument.
    static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd", "powershell", "powershell_ise", "pwsh", "wscript", "cscript", "mshta", "rundll32", "regsvr32", "regedit", "msiexec",
        "explorer", "conhost", "wt", "wsl", "bash", "sh", "python", "pythonw", "py", "pyw", "node", "ruby", "perl", "java", "javaw"
    };

    internal static string[] Raw(JsonElement args) => args.TryGetProperty("paths", out var list) && list.ValueKind == JsonValueKind.Array
        ? list.EnumerateArray().Take(MaxPaths + 1).Select(p => p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "").ToArray()
        : Array.Empty<string>();

    // Tout ou rien : des chemins locaux ou réseau absolus, existants, en nombre borné. null sinon.
    internal static string[]? Validate(string[] paths)
    {
        if (paths.Length == 0 || paths.Length > MaxPaths || paths.Sum(p => p.Length + 3) > MaxTotalLength)
            return null;
        foreach (string p in paths)
            if (p.Length == 0 || p.IndexOfAny(new[] { '"', '\0', '\r', '\n' }) >= 0 || !Path.IsPathFullyQualified(p)
                || p.Replace('/', '\\').StartsWith(@"\\?\", StringComparison.Ordinal)
                || p.Replace('/', '\\').StartsWith(@"\\.\", StringComparison.Ordinal)
                || !(File.Exists(p) || Directory.Exists(p)))
                return null;
        return paths;
    }

    internal static bool CanReceive(string exe) => exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(exe)
        && !Hosts.Contains(Path.GetFileNameWithoutExtension(exe));

    // Arguments écrits dans un raccourci .lnk : ils précèdent ceux de l'épingle, comme au lancement normal.
    internal static string LinkArguments(string path)
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return "";
        object? shell = null, link = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell")!;
            shell = Activator.CreateInstance(type)!;
            link = type.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { path })!;
            return Convert.ToString(link.GetType().InvokeMember("Arguments", System.Reflection.BindingFlags.GetProperty, null, link, null))
                ?? "";
        }
        finally
        {
            if (link != null && Marshal.IsComObject(link))
                Marshal.ReleaseComObject(link);
            if (shell != null && Marshal.IsComObject(shell))
                Marshal.ReleaseComObject(shell);
        }
    }

    // Lanceurs qui ignorent un fichier ajouté : mise à jour Squirrel (Discord, Slack…) et applications web des navigateurs.
    internal static bool DropsFiles(string exe, string arguments)
        => Path.GetFileName(exe).Equals("update.exe", StringComparison.OrdinalIgnoreCase)
            || SplitArguments(arguments).Any(a => a.StartsWith("--processStart", StringComparison.OrdinalIgnoreCase)
                || a.StartsWith("--app-id=", StringComparison.OrdinalIgnoreCase)
                || a.StartsWith("--app=", StringComparison.OrdinalIgnoreCase));

    internal static ProcessStartInfo StartInfo(string exe, string arguments, string[] paths)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" };
        foreach (string argument in SplitArguments(arguments))
            info.ArgumentList.Add(argument);
        foreach (string path in paths)
            info.ArgumentList.Add(path);
        return info;
    }

    // Arguments de l'épingle découpés comme Windows le ferait (le premier élément tient lieu de nom de programme).
    internal static string[] SplitArguments(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
            return Array.Empty<string>();
        IntPtr argv = CommandLineToArgvW("x " + arguments, out int count);
        if (argv == IntPtr.Zero)
            return Array.Empty<string>();
        try
        {
            return Enumerable.Range(1, count - 1).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))
                ?? "").ToArray();
        }
        finally { LocalFree(argv); }
    }

    // false : l'application refuse l'ouverture de fichiers (ou Windows ne sait pas les lui remettre).
    internal static bool ActivateForFile(string aumid, string[] paths)
    {
        IntPtr items = ItemArray(paths);
        if (items == IntPtr.Zero)
            return false;
        object? manager = null;
        try
        {
            manager = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"))!);
            return manager is IApplicationActivationManager activation && activation.ActivateForFile(aumid, items, "open", out _) >= 0;
        }
        catch (Exception ex)
        {
            Store.Log("Ouverture par paquet : " + ex.Message);
            return false;
        }
        finally
        {
            Marshal.Release(items);
            if (manager != null)
                Marshal.ReleaseComObject(manager);
        }
    }

    // IShellItemArray des chemins (à libérer par l'appelant) ; zéro si l'un d'eux est refusé par le shell.
    internal static IntPtr ItemArray(string[] paths)
    {
        var ids = new List<IntPtr>();
        try
        {
            foreach (string path in paths)
            {
                if (SHParseDisplayName(path, IntPtr.Zero, out IntPtr id, 0, out _) < 0)
                    return IntPtr.Zero;
                ids.Add(id);
            }
            return SHCreateShellItemArrayFromIDLists((uint)ids.Count, ids.ToArray(), out IntPtr array) < 0 ? IntPtr.Zero : array;
        }
        finally
        {
            foreach (var id in ids)
                Marshal.FreeCoTaskMem(id);
        }
    }

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationActivationManager
    {
        [PreserveSig]
        int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
            [MarshalAs(UnmanagedType.LPWStr)] string? arguments, int options, out uint processId);
        [PreserveSig]
        int ActivateForFile([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, IntPtr itemArray,
            [MarshalAs(UnmanagedType.LPWStr)] string? verb, out uint processId);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string line, out int count);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr id, uint attributes, out uint found);
    [DllImport("shell32.dll")] static extern int SHCreateShellItemArrayFromIDLists(uint count, IntPtr[] ids, out IntPtr array);
}
