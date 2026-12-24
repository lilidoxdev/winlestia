// Emplacements virtuels (Corbeille, Ce PC, dossiers connus « shell: ») et point d'appel UNIQUE vers l'Explorateur.
// Logique pure (aucun WPF, aucune traduction) : liée telle quelle dans le projet de tests.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace WinlestiaFiles;

internal enum VirtualKind
{
    None, Archive, Recycle
}

internal static class VirtualFolders
{
    internal const string ThisPcId = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
    internal const string HomeId = "::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}";
    internal const string NetworkId = "::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}";
    internal const string LibrariesId = "::{031E4825-7B94-4DC3-B131-E946B44C8DD5}";
    internal const string RecycleId = "::{645FF040-5081-101B-9F08-00AA002F954E}";

    internal static bool IsRecycle(string? path) => path != null && string.Equals(path.TrimEnd('\\'), RecycleId,
        StringComparison.OrdinalIgnoreCase);

    internal static bool IsUnc(string? path) => path != null && path.StartsWith(@"\\", StringComparison.Ordinal)
        && !path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\.\", StringComparison.Ordinal);

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    static readonly Dictionary<string, string> Known = BuildKnown();

    static Dictionary<string, string> BuildKnown()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string id, params string[] names)
        {
            foreach (var n in names)
                map["shell:" + n] = id;
            map["::{" + id + "}"] = id;
        }
        Add("374DE290-123F-4565-9164-39C4925E467B", "Downloads");
        Add("B4BFCC3A-DB2C-424C-B029-7FE99A87C641", "Desktop");
        Add("FDD39AD0-238F-46AF-ADB4-6C85480369C7", "Personal", "Documents");
        Add("33E28130-4E1E-4676-835A-98395C3BC3BB", "My Pictures", "Pictures");
        Add("4BD8D571-6D19-48D3-BE97-422220080E43", "My Music", "Music");
        Add("18989B1D-99B5-455B-841C-AB7C74E4DDFC", "My Video", "Videos");
        Add("5E6C858F-0E22-4760-9AFE-EA3317B67173", "Profile");
        Add("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D", "AppData");
        Add("F1B32785-6FBA-4FCF-9D55-7B8E7F157091", "Local AppData");
        Add("B97D20BB-F46A-4C97-BA10-5E3608430854", "Startup");
        Add("A77F5D77-2E2B-44C3-A6A2-ABA601054A51", "Programs");
        Add("625B53C3-AB48-4EC1-BA1F-A1EF4146FC19", "Start Menu");
        Add("AE50C081-EBD2-438A-8655-8A092E34987A", "Recent");
        Add("8983036C-27C0-404B-8F08-102D10DCFD74", "SendTo");
        Add("DFDF76A2-C82A-4D63-906A-5644AC457385", "Public");
        Add("905E63B6-C1BF-494E-B29C-65B732D3D21A", "ProgramFiles");
        Add("F38BF404-1D43-42F2-9305-67DE0B28FC23", "Windows");
        Add("A63293E8-664E-48DB-A079-DF759E0509F7", "Templates");
        Add("1777F761-68AD-4D8A-87BD-30B759FA33DD", "Favorites");
        Add("B7BEDE81-DF94-4682-A7D8-57A52620B86F", "Screenshots");
        return map;
    }

    internal static string? KnownFolder(Guid id)
    {
        if (SHGetKnownFolderPath(ref id, 0x4000 /* DONT_VERIFY */, IntPtr.Zero, out var p) != 0)
            return null;
        string path = Marshal.PtrToStringUni(p)!;
        Marshal.FreeCoTaskMem(p);
        return path;
    }

    // « shell:Downloads\sous » ou « ::{guid} » -> chemin disque, Corbeille ou Ce PC ; null = laissé à l'Explorateur
    // (MTP, Panneau de configuration...).
    internal static string? ResolveShell(string value)
    {
        string v = value.Trim().Trim('"').TrimEnd('\\');
        if (v.Equals("shell:RecycleBinFolder", StringComparison.OrdinalIgnoreCase) || IsRecycle(v))
            return RecycleId;
        if (v.Equals("shell:MyComputerFolder", StringComparison.OrdinalIgnoreCase)
            || v.Equals(ThisPcId, StringComparison.OrdinalIgnoreCase))
            return ThisPcId;
        if (v.StartsWith("shell:::{", StringComparison.OrdinalIgnoreCase))
            return ResolveShell(v[6..]);
        if (v.Equals(HomeId, StringComparison.OrdinalIgnoreCase))
            return HomeId;
        if (v.Equals("shell:NetworkPlacesFolder", StringComparison.OrdinalIgnoreCase)
            || v.Equals(NetworkId, StringComparison.OrdinalIgnoreCase))
            return NetworkId;
        if (v.Equals("shell:Libraries", StringComparison.OrdinalIgnoreCase) || v.Equals(LibrariesId, StringComparison.OrdinalIgnoreCase))
            return LibrariesId;
        int cut = v.IndexOf('\\');
        string head = cut < 0 ? v : v[..cut], rest = cut < 0 ? "" : v[(cut + 1)..];
        if (!Known.TryGetValue(head, out var id))
            return null;
        if (KnownFolder(new Guid(id)) is not { } root)
            return null;
        if (rest.Length == 0)
            return root;
        return rest.Split('\\', '/') is var parts && Array.IndexOf(parts, "..") < 0 && !rest.Contains(':')
            ? Path.Combine(root, rest) : null;
    }
}

// Seul endroit du programme qui lance explorer.exe. Avant de le faire, on publie « Local\WinlestiaExplorerPass » (évènement nommé,
// signalé, détruit après PassMs) : tant qu'il existe, le moteur ne doit pas intercepter la fenêtre d'Explorateur qui apparaît.
internal static class ExplorerFallback
{
    internal const string PassName = @"Local\WinlestiaExplorerPass";
    internal const int PassMs = 5000;

    // Crochet de test : aucun processus n'est lancé quand il est remplacé.
    internal static Action<ProcessStartInfo> Start = info => Process.Start(info)?.Dispose();

    static readonly object gate = new();
    static EventWaitHandle? pass;
    static System.Threading.Timer? expiry;
    static long until;

    // target : chemin, « shell:... », « ::{...} » ou « /select,<chemin> ».
    internal static void Open(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
            return;   // jamais d'explorer.exe nu : il ouvrirait une fenêtre non demandée
        var info = new ProcessStartInfo(Path.Combine(Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows", "explorer.exe"))
        {
            UseShellExecute = false
        };
        // Jamais un fichier nu : explorer.exe l'exécuterait.
        if (!target.StartsWith("/select,", StringComparison.OrdinalIgnoreCase) && File.Exists(target.Trim().Trim('"')))
            target = "/select," + target.Trim().Trim('"');
        if (target.StartsWith("/select,", StringComparison.OrdinalIgnoreCase))
            info.Arguments = "/select,\"" + target[8..].Trim('"') + "\"";
        else
            info.ArgumentList.Add(target);
        Announce();
        Start(info);
    }

    internal static void Announce()
    {
        lock (gate)
        {
            pass ??= new EventWaitHandle(true, EventResetMode.ManualReset, PassName);
            pass.Set();
            until = Environment.TickCount64 + PassMs;
            expiry ??= new System.Threading.Timer(_ => Expire());
            expiry.Change(PassMs, Timeout.Infinite);
        }
    }

    static void Expire()
    {
        lock (gate)
        {
            if (Environment.TickCount64 < until)
                return;
            pass?.Dispose();
            pass = null;
        }
    }

    // Un processus qui va quitter doit rester en vie le temps de la fenêtre : l'évènement disparaît avec son dernier détenteur.
    internal static void Linger()
    {
        long left;
        lock (gate)
            left = until - Environment.TickCount64;
        if (left > 0)
            Thread.Sleep((int)Math.Min(left, PassMs));
    }
}
