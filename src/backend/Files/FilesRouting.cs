// Passage par Winlestia Fichiers de ce qui ouvrait l'Explorateur, quand l'option « Fichiers par défaut » est active.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Winlestia.Shared;

namespace PanneauxGlass;

internal static class FilesRouting
{
    const int ConfirmMs = 10_000, CacheMs = 2000;
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

    // L'option a changé : le pont pose les hooks qu'il faut.
    internal static event Action? Changed;
    internal static void NotifyChanged() => Changed?.Invoke();

    // Option active, exe présent, pas de plantage récent. Lit le disque : jamais depuis le rappel d'un hook clavier.
    // Usable et Send sont remplaçables : les tests ne doivent jamais lancer le vrai Fichiers.
    internal static Func<bool> Usable = () => Store.State.FilesDefaultHandler && ExeHealthy();
    internal static Func<string, bool, bool> Send = SendToFiles;
    static bool ExeHealthy() => File.Exists(FilesDefaultHandler.ExePath) && !FilesHandlerGuard.HasPendingCrash(FilesHandler.DataDir);

    // Pour le hook clavier : valeur en cache, relue en arrière-plan.
    static volatile bool healthy; static long checkedAt; static int refreshing;
    internal static bool UsableCached()
    {
        if (!Store.State.FilesDefaultHandler)
            return false;
        long stamp = Interlocked.Read(ref checkedAt);
        if (stamp == 0 || Environment.TickCount64 - stamp >= CacheMs)
            Refresh();
        return healthy;
    }
    internal static void Refresh()
    {
        if (Interlocked.CompareExchange(ref refreshing, 1, 0) != 0)
            return;
        _ = Task.Run(() =>
        {
            try
            {
                healthy = ExeHealthy();
            }
            catch (Exception) { healthy = false; }
            Interlocked.Exchange(ref checkedAt, Math.Max(1, Environment.TickCount64));
            Volatile.Write(ref refreshing, 0);
        });
    }

    // Touche neutre injectée : donne à ce processus le droit de mettre Fichiers au premier plan.
    internal static void NeutralKey()
    {
        keybd_event(0xE8, 0, 0, UIntPtr.Zero);
        keybd_event(0xE8, 0, 2, UIntPtr.Zero);
    }

    // Option inactive : `explorer` tout de suite. Sinon Fichiers en arrière-plan, et `explorer` s'il ne prend pas la demande.
    internal static void OpenOrElse(string path, bool select, Action explorer)
    {
        if (!Usable())
        {
            explorer();
            return;
        }
        _ = Task.Run(() =>
        {
            try
            {
                if (Send(path, select))
                    return;
                ExplorerPass.Allow();
                explorer();
            }
            catch (Exception ex) { Store.Log("FilesRouting: " + ex.Message); }
        });
    }

    // Bloquant (hors thread d'interface). Vrai seulement quand Fichiers a affiché la demande : accusé du tube, ou code 0 d'un
    // exe lancé parce que personne n'écoutait.
    static bool SendToFiles(string path, bool select)
    {
        try
        {
            NeutralKey();
            string[] args = select ? new[] { "--select", path } : new[] { path };
            string json = FilesPipe.Build(args, "", null);
            var reply = FilesPipe.Request(json, 300);
            if (reply != PipeReply.NoServer)
                return reply == PipeReply.Accepted;   // jamais de second processus : la demande refusée ne doit pas s'ouvrir plus tard
            var start = new ProcessStartInfo(FilesDefaultHandler.ExePath) { UseShellExecute = false };
            foreach (var a in args)
                start.ArgumentList.Add(a);
            using var process = Process.Start(start);
            if (process == null)
                return false;
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ConfirmMs)
            {
                if (process.WaitForExit(100))
                    return process.ExitCode is 0 or FilesHandlerGuard.ExplorerShownExitCode;
                // La nouvelle instance écoute après avoir affiché sa fenêtre : la même demande, redite, la confirme.
                reply = FilesPipe.Request(json, 100);
                if (reply == PipeReply.Accepted)
                    return true;
                if (reply == PipeReply.Refused)
                    break;
            }
            if (!process.HasExited)
                process.Kill();   // demande abandonnée : sa fenêtre ne doit pas surgir après le repli
        }
        catch (Exception ex) { Store.Log("FilesRouting: " + ex.Message); }
        return false;
    }
}
