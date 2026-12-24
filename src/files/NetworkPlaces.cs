// Ordinateurs du voisinage réseau et partages d'un serveur.
//
// Branchement :
//   var r = await NetworkPlaces.ServersAsync(jeton)                     ordinateurs que Windows voit, Path = « \\SERVEUR ».
//   var r = await NetworkPlaces.SharesAsync(@"\\SERVEUR", jeton)        dossiers partagés, Path = « \\SERVEUR\Partage » (partages
//                                                                       cachés, imprimantes et files exclus).
//   r.Items toujours utilisable ; r.Error = message à montrer (null = réussi) ; r.TimedOut = délai dépassé.
//   NetworkPlaces.IsServer(chemin)                                      vrai pour « \\SERVEUR » sans partage : à lister ici, pas sur disque.
// Annuler lève OperationCanceledException. Windows ne sait pas interrompre ces appels : le thread abandonné finit seul, et une nouvelle
// demande identique le rejoint au lieu d'en lancer un second.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace WinlestiaFiles;

internal sealed record NetworkPlace(string Path, string Name, string Comment = "");
internal sealed record NetworkResult(IReadOnlyList<NetworkPlace> Items, string? Error = null, bool TimedOut = false);

// Appels bloquants à Windows, sur un thread STA dédié ; remplacé dans les tests. Un échec est une Win32Exception ou une COMException.
internal interface INetworkPort
{
    IReadOnlyList<NetworkPlace> Servers();
    IReadOnlyList<NetworkPlace> Shares(string server);
}

internal static class NetworkPlaces
{
    internal static INetworkPort Port = new WindowsNetworkPort();
    internal static TimeSpan Timeout = TimeSpan.FromSeconds(12);
    static readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<NetworkPlace>>>> running = new(StringComparer.OrdinalIgnoreCase);

    internal static Task<NetworkResult> ServersAsync(CancellationToken cancel = default) => Bounded("", () => Port.Servers(), cancel);

    internal static Task<NetworkResult> SharesAsync(string server, CancellationToken cancel = default) => ServerName(server) is { } name
        ? Bounded(name, () => Port.Shares(name), cancel)
        : Task.FromResult(new NetworkResult(Array.Empty<NetworkPlace>(), ExtrasText.T("net.notfound", server)));

    internal static bool IsServer(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) && ServerName(path) != null;

    // « \\SERVEUR\ » ou « SERVEUR » -> « SERVEUR » ; null pour un partage, un chemin de périphérique ou un nom impossible.
    internal static string? ServerName(string text)
    {
        string name = text.Trim().TrimEnd('\\');
        if (name.StartsWith(@"\\", StringComparison.Ordinal))
            name = name[2..];
        return name.Length is > 0 and <= 255 && name is not ("." or "?") && !name.Any(c => c is '\\' or '/' or '"' or '*' or '?' or '<' or '>' or '|'
            || char.IsControl(c) || char.IsWhiteSpace(c)) ? name : null;
    }

    static async Task<NetworkResult> Bounded(string server, Func<IReadOnlyList<NetworkPlace>> read, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        string shown = server.Length > 0 ? @"\\" + server : "";
        var mine = new Lazy<Task<IReadOnlyList<NetworkPlace>>>(() => ShellSta.Run("Network", read));
        var entry = running.GetOrAdd(server, mine);
        var task = entry.Value;
        if (ReferenceEquals(entry, mine))
        {
            // Retiré dès la fin, quel que soit le sort des demandeurs ; l'exception éventuelle est ainsi toujours observée.
            _ = task.ContinueWith(t =>
            {
                _ = t.Exception;
                running.TryRemove(new(server, mine));
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        try
        {
            var items = await task.WaitAsync(Timeout, cancel);
            return new NetworkResult(items.DistinctBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
                .OrderBy(i => i.Name, StringComparer.Create(L.Culture, true)).ToList());
        }
        catch (TimeoutException) { return new(Array.Empty<NetworkPlace>(), ExtrasText.T("net.timeout"), true); }
        catch (Win32Exception ex) { return new(Array.Empty<NetworkPlace>(), Message(ex.NativeErrorCode, shown)); }
        catch (COMException ex) { return new(Array.Empty<NetworkPlace>(), ExtrasText.T("net.failed", ex.HResult.ToString("X8"))); }
    }

    static string Message(int code, string server) => code switch
    {
        // Refus et échecs d'ouverture de session.
        5 or 86 or 1219 or 1326 or 1327 or 1331 => ExtrasText.T("net.denied", server),
        51 or 53 or 1231 or 1702 or 1722 or 2351 => ExtrasText.T("net.notfound", server),
        121 or 1460 => ExtrasText.T("net.timeout"),
        _ => ExtrasText.T("net.failed", code)
    };
}

internal sealed class WindowsNetworkPort : INetworkPort
{
    const int NetworkFolder = 0x12; // ssfNETWORK
    const uint STYPE_MASK = 0xFF, STYPE_DISKTREE = 0, STYPE_SPECIAL = 0x80000000;
    const int ErrorMoreData = 234;

    // Dossier « Réseau » du shell : seule source qui voit les machines annoncées par WS-Discovery. Les appareils multimédias et routeurs
    // n'ont pas de chemin UNC et sont écartés.
    public IReadOnlyList<NetworkPlace> Servers()
    {
        var held = new List<object>();
        try
        {
            object Hold(object o)
            {
                held.Add(o);
                return o;
            }
            dynamic shell = Hold(Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!);
            object? space = shell.NameSpace(NetworkFolder);
            if (space == null)
                return Array.Empty<NetworkPlace>();
            dynamic folder = Hold(space);
            dynamic items = Hold((object)folder.Items());
            var list = new List<NetworkPlace>();
            int count = items.Count;
            for (int i = 0; i < count; i++)
            {
                object? raw = items.Item(i);
                if (raw == null)
                    continue;
                dynamic item = Hold(raw);
                string path = item.Path ?? "";
                if (NetworkPlaces.IsServer(path))
                    list.Add(new NetworkPlace(path.TrimEnd('\\'), (string)(item.Name ?? path)));
            }
            return list;
        }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException ex) { throw new COMException(ex.Message); }
        finally
        {
            for (int i = held.Count - 1; i >= 0; i--)
                Marshal.FinalReleaseComObject(held[i]);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ShareInfo1
    {
        public IntPtr Name; public uint Type; public IntPtr Remark;
    }
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    static extern int NetShareEnum(string server, int level, out IntPtr buffer, int max, out int read, out int total, ref int resume);
    [DllImport("netapi32.dll")] static extern int NetApiBufferFree(IntPtr buffer);

    public IReadOnlyList<NetworkPlace> Shares(string server)
    {
        var list = new List<NetworkPlace>();
        int resume = 0, code;
        do
        {
            code = NetShareEnum(@"\\" + server, 1, out var buffer, -1, out int read, out _, ref resume);
            try
            {
                if (code != 0 && code != ErrorMoreData)
                    throw new Win32Exception(code);
                for (int i = 0; i < read; i++)
                {
                    var s = Marshal.PtrToStructure<ShareInfo1>(buffer + i * Marshal.SizeOf<ShareInfo1>());
                    string name = Marshal.PtrToStringUni(s.Name) ?? "";
                    if ((s.Type & STYPE_MASK) == STYPE_DISKTREE && (s.Type & STYPE_SPECIAL) == 0 && name.Length > 0 && !name.EndsWith('$'))
                        list.Add(new NetworkPlace($@"\\{server}\{name}", name, Marshal.PtrToStringUni(s.Remark) ?? ""));
                }
                if (read == 0)
                    break;
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                    NetApiBufferFree(buffer);
            }
        } while (code == ErrorMoreData);
        return list;
    }
}
