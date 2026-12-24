// C# 12 / AudioProcessCache.cs / Nom et chemin des processus audio, gardés par PID et heure de démarrage (un PID est réutilisé),
// avec attente de la fin de chaque processus suivi : aucun sondage.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;
namespace PanneauxGlass;

internal sealed class AudioProcessCache(Action exited) : IDisposable
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);
    [DllImport("kernel32.dll")]
    static extern bool GetProcessTimes(IntPtr process, out long created, out long exit, out long kernel,
        out long user);
    readonly Dictionary<(int Pid, long Start), (string Name, string Path)> described = new();
    readonly Dictionary<(int Pid, long Start), (ManualResetEvent Handle, RegisteredWaitHandle Wait)> watched = new();
    readonly HashSet<(int, long)> seen = new();

    internal (string Name, string Path) Describe(int pid, Func<int, (string Name, string Path)> read)
    {
        // SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION. Refusé (processus protégé) : ni cache ni surveillance.
        IntPtr process = OpenProcess(0x00101000, false, pid);
        if (process == IntPtr.Zero)
            return read(pid);
        var handle = new ManualResetEvent(false);
        Adopt(handle, new SafeWaitHandle(process, true));
        if (!GetProcessTimes(process, out long start, out _, out _, out _))
        {
            handle.Dispose();
            return read(pid);
        }
        var key = (pid, start);
        seen.Add(key);
        if (!described.TryGetValue(key, out var value))
            described[key] = value = read(pid);
        if (watched.ContainsKey(key))
            handle.Dispose();
        else
            watched[key] = (handle, ThreadPool.RegisterWaitForSingleObject(handle, (_, _) => exited(), null, Timeout.Infinite, true));
        return value;
    }
    // L'évènement créé par le constructeur est fermé avant d'attendre sur le handle du processus à sa place.
    internal static void Adopt(WaitHandle target, SafeWaitHandle handle)
    {
        target.SafeWaitHandle.Dispose();
        target.SafeWaitHandle = handle;
    }
    // En vie ? Un processus qu'on n'a pas le droit d'ouvrir existe ; un PID inconnu est refusé comme paramètre invalide (87).
    internal static bool Alive(int pid)
    {
        using var process = new SafeWaitHandle(OpenProcess(0x00100000, false, pid), true); // SYNCHRONIZE
        if (process.IsInvalid)
            return Marshal.GetLastWin32Error() != 87;
        return WaitForSingleObject(process, 0) != 0; // 0 : terminé
    }
    internal void BeginScan() => seen.Clear();
    internal void EndScan()
    {
        foreach (var key in watched.Keys.Where(k => !seen.Contains(k)).ToArray())
            Release(key);
        foreach (var key in described.Keys.Where(k => !seen.Contains(k)).ToArray())
            described.Remove(key);
    }
    void Release((int, long) key)
    {
        var (handle, wait) = watched[key];
        wait.Unregister(null);
        handle.Dispose();
        watched.Remove(key);
    }
    // Arrête les attentes ; les noms restent en cache pour la prochaine ouverture.
    public void Dispose()
    {
        foreach (var key in watched.Keys.ToArray())
            Release(key);
    }
}
