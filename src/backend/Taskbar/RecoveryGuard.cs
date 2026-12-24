// C# 12 / RecoveryGuard.cs / gardien unique partagé par la barre et le cadre : il attend la fin du processus, sans sondage.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
namespace PanneauxGlass;

// Témoins relus par RETABLIR_BARRE_WINDOWS.exe dans le dossier de données (mêmes noms dans TaskbarRescue.cpp).
internal static class RecoveryMarkers
{
    // Arrêt voulu : pas de relance. Posé à la sortie (et par Close-Winlestia.ps1), retiré au démarrage.
    internal static string Stop => Path.Combine(Store.DataDir, "arret-voulu");
    // Les icônes du Bureau sont cachées par Winlestia : lui seul les rétablit.
    internal static string Icons => Path.Combine(Store.DataDir, "icones-masquees");
    internal static void Set(string path, bool present)
    {
        try
        {
            if (present)
                File.WriteAllText(path, "");
            else
                File.Delete(path);
        }
        catch (Exception ex) { Store.Log("Témoin " + Path.GetFileName(path) + " : " + ex.Message); }
    }
}

internal sealed class RecoveryGuard
{
    internal interface IProcess
    {
        bool Exited
        {
            get;
        }
        // Signale la fin du processus (événement, sans sondage).
        void Watch(Action exited);
        // Libère le gardien (fin normale) et attend sa sortie.
        void Stop();
    }
    static readonly string Suffix = Environment.ProcessId + "-" + Guid.NewGuid().ToString("N");
    internal static readonly string ReadyName = "Local\\PanneauxGuardReady-" + Suffix,
        ReleaseName = "Local\\PanneauxGuardRelease-" + Suffix;
    internal static readonly RecoveryGuard Shared = new(Start);

    // Relances automatiques par minute : au-delà, un gardien qui meurt aussitôt n'est plus relancé avant une demande explicite.
    const int MaxRelaunches = 3;
    readonly Func<IProcess?> start; readonly Func<long> clock; readonly HashSet<string> holders = new(); IProcess? process;
    readonly Queue<long> relaunches = new(); readonly object gate = new();
    internal RecoveryGuard(Func<IProcess?> start, Func<long>? clock = null)
    {
        this.start = start;
        this.clock = clock ?? (() => Environment.TickCount64);
    }

    // Un seul gardien pour tous les demandeurs ; relancé s'il a été tué.
    internal bool Acquire(string holder)
    {
        lock (gate)
        {
            holders.Add(holder);
            if (process is { Exited: false })
                return true;
            Drop();
            if (Launch())
                return true;
            holders.Remove(holder);
            return false;
        }
    }
    // Fin de session : le gardien en place n'est plus ni libéré ni remplacé, rien ne retarde la fermeture de Windows.
    bool sealedForExit;
    internal void Seal()
    {
        lock (gate)
            sealedForExit = true;
    }
    internal void Release(string holder)
    {
        lock (gate)
        {
            if (!holders.Remove(holder) || sealedForExit)
                return;
            if (holders.Count == 0)
                Drop();
            // Seul « shell » (la relance) reste : le gardien libéré rend ce qu'il doit, comme sans lui, et un neuf prend la suite.
            else if (holders.Count == 1 && holders.Contains("shell"))
            {
                Drop();
                Launch();
            }
        }
    }
    // Oublié avant l'arrêt : sa fin, voulue, ne déclenche alors aucune relance.
    void Drop()
    {
        var old = process;
        process = null;
        old?.Stop();
    }
    bool Launch()
    {
        var started = process = start();
        started?.Watch(() => Exited(started));
        return started != null;
    }
    // Gardien mort alors qu'on le demande encore (la barre peut être masquée sans autre évènement pour le relancer).
    void Exited(IProcess who)
    {
        lock (gate)
        {
            if (!ReferenceEquals(who, process) || holders.Count == 0 || Environment.HasShutdownStarted)
                return;
            Safe.Try(Drop);
            long now = clock();
            while (relaunches.Count > 0 && now - relaunches.Peek() >= 60000)
                relaunches.Dequeue();
            if (relaunches.Count >= MaxRelaunches)
            {
                Store.Log("Gardien de secours arrêté à répétition : plus de relance");
                return;
            }
            relaunches.Enqueue(now);
            if (!Launch())
                Store.Log("Gardien de secours non relancé");
        }
    }

    sealed class Running : IProcess
    {
        internal required Process Process; internal required EventWaitHandle Ready, Release;
        public bool Exited => Process.HasExited;
        public void Watch(Action exited)
        {
            Process.Exited += (_, _) => exited();
            Process.EnableRaisingEvents = true;
        }
        public void Stop()
        {
            Release.Set();
            Safe.Try(() => Process.WaitForExit(2200));
            Process.Dispose();
            Ready.Dispose();
            Release.Dispose();
        }
    }
    static IProcess? Start()
    {
        try
        {
            string nativeGuard = Path.Combine(Store.Root, "RETABLIR_BARRE_WINDOWS.exe");
            bool native = File.Exists(nativeGuard);
            // Repli managé : il lit le bail, donc seulement si la barre vient de l'écrire avec ces événements.
            if (!native && TaskbarLeasePolicy.Read(TaskbarNative.LeasePath)?.Ready != ReadyName)
                return null;
            var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyName);
            var release = new EventWaitHandle(false, EventResetMode.ManualReset, ReleaseName);
            ready.Reset();
            release.Reset();
            var info = new ProcessStartInfo(native ? nativeGuard
                : Environment.ProcessPath!)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            info.ArgumentList.Add(native ? "--watch-parent" : "--taskbar-guard");
            info.ArgumentList.Add(Environment.ProcessId.ToString());
            if (native)
            {
                info.ArgumentList.Add(ReadyName);
                info.ArgumentList.Add(ReleaseName);
            }
            else
                info.ArgumentList.Add(TaskbarNative.LeasePath);
            var started = Process.Start(info);
            if (started != null && ready.WaitOne(4000))
                return new Running { Process = started, Ready = ready, Release = release };
            release.Set();
            started?.Dispose();
            ready.Dispose();
            release.Dispose();
        }
        catch (Exception ex)
        {
            Store.Log("Gardien de secours : " + ex.Message);
        }
        return null;
    }
}
