// Garde de plantage du gestionnaire de dossiers : décisions pures et petits utilitaires de fichiers (le dossier est toujours passé en
// paramètre, donc les tests utilisent un dossier temporaire). Partagée par Winlestia.Files, le backend et tests/FilesHandler.
// Winlestia.Files consigne chaque plantage au démarrage (horodatages dans startup-crashes.txt). Trois en 60 s : il restaure lui-même le
// gestionnaire de dossiers et dépose handler-tripped.flag ;
// le backend voit le drapeau (démarrage + FileSystemWatcher), désactive la préférence et affiche un toast.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Winlestia.Shared;

internal enum HandlerStartup
{
    Nothing, Ensure, RestoreAndDisable, TrippedDisable, RescuedDisable
}

internal static class FilesHandlerGuard
{
    internal const int Limit = 3, WindowMs = 60000;
    internal const string StampsFile = "startup-crashes.txt", FlagFile = "handler-tripped.flag";
    // Posé par une restauration demandée (secours natif, --restore-taskbar) ; consommé comme le drapeau de plantage.
    internal const string RescuedFile = "handler-rescued.flag";
    // Code de sortie de Fichiers mort au démarrage après avoir déjà confié le dossier à l'Explorateur.
    internal const int ExplorerShownExitCode = 76;
    const string FallbackFile = "explorer-fallback.txt";
    const int LoopMs = 10_000;

    // Borne anti-boucle : si explorer.exe suivait notre verbe par défaut, le même dossier reviendrait aussitôt. Une seule fois
    // par dossier et par fenêtre de 10 s, tous processus confondus.
    internal static bool ClaimExplorer(string dir, string? arg, long nowMs)
    {
        try
        {
            string key = (arg ?? "").Trim().Trim('"').TrimEnd('\\').ToUpperInvariant();
            string file = Path.Combine(dir, FallbackFile);
            var last = File.Exists(file) ? File.ReadAllLines(file) : Array.Empty<string>();
            if (last.Length == 2 && last[1] == key && long.TryParse(last[0], out var at) && nowMs - at >= 0 && nowMs - at < LoopMs)
                return false;
            Directory.CreateDirectory(dir);
            File.WriteAllLines(file, new[] { nowMs.ToString(), key });
        }
        catch (Exception)
        {
            // Au mieux : sans fichier, le repli reste prioritaire.
        }
        return true;
    }

    // Sonde au démarrage du backend : faux si l'exe ne peut pas démarrer (bloqué, abîmé, runtime absent). Trop lent : on ne
    // conclut pas.
    internal static bool CanStart(string exe, string arguments = "--probe", int timeoutMs = 10_000)
    {
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true };
            start.Environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";   // runtime absent : code d'erreur au lieu d'une boîte
            using var process = System.Diagnostics.Process.Start(start)!;
            if (process.WaitForExit(timeoutMs))
                return process.ExitCode == 0;
            process.Kill();
            return true;
        }
        catch (Exception) { return false; }
    }

    // Pur : plantages dans la fenêtre qui se termine à nowMs (celui qui vient d'être consigné inclus).
    internal static bool ShouldTrip(IEnumerable<long> stampsMs, long nowMs) => stampsMs.Count(s => nowMs - s >= 0
        && nowMs - s <= WindowMs) >= Limit;

    internal static List<long> Prune(IEnumerable<long> stampsMs, long nowMs) => stampsMs.Where(s => nowMs - s >= 0
        && nowMs - s <= WindowMs).OrderBy(s => s).TakeLast(16).ToList();

    // Décision pure au démarrage du backend. tripped = le fichier drapeau a été trouvé.
    // crashPending = un plantage au démarrage de Files n'a pas été effacé par un démarrage sain : on ne ré-enregistre pas le verbe.
    internal static HandlerStartup DecideStartup(bool prefOn, bool exeExists, bool tripped, bool crashPending = false,
        bool rescued = false) =>
        !prefOn ? HandlerStartup.Nothing
        : tripped ? HandlerStartup.TrippedDisable
        : rescued ? HandlerStartup.RescuedDisable
        : !exeExists ? HandlerStartup.RestoreAndDisable
        : crashPending ? HandlerStartup.Nothing
        : HandlerStartup.Ensure;

    // Marqueur persistant : startup-crashes.txt existe et n'est pas vide tant qu'aucun démarrage sain ne l'a effacé.
    internal static bool HasPendingCrash(string dir)
    {
        try
        {
            return Read(dir).Count > 0;
        }
        catch { return false; }
    }

    // Démarrage sain constaté (résident vivant ou répondant au ping) : efface le marqueur.
    internal static void ClearCrashes(string dir)
    {
        try
        {
            string f = Path.Combine(dir, StampsFile);
            if (File.Exists(f))
                File.Delete(f);
        }
        catch (Exception)
        {
            // Au mieux : fichier verrouillé, on réessaiera au prochain démarrage sain.
        }
    }

    // Décision pure de la migration unique « Winlestia Fichiers par défaut » (gestionnaire activé, préchargement activé, épingle
    // du dock). Déjà faite : rien. Garde de plantage déclenchée : on ne force jamais l'activation, mais on enregistre la migration
    // pour ne pas réessayer. Exe absent : on réessaie au prochain démarrage.
    internal static (bool Enable, bool MarkMigrated) DecideDefaults(bool migrated, bool exeExists, bool tripped) =>
        migrated ? (false, false) : tripped ? (false, true) : !exeExists ? (false, false) : (true, true);

    // Pur : seul un vrai plantage compte. Les problèmes propres à un chemin (accès refusé, chemin absent / invalide, E/S) retombent
    // sur explorer.exe et n'alimentent jamais le compteur.
    internal static bool CountsAsCrash(Exception ex) =>
        ex is not (UnauthorizedAccessException or IOException or ArgumentException or NotSupportedException or System.Security
            .SecurityException);

    internal static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    static List<long> Read(string dir)
    {
        try
        {
            string f = Path.Combine(dir, StampsFile);
            return File.Exists(f) ? File.ReadAllLines(f).Select(l => long.TryParse(l.Trim(), out var v) ? v : -1).Where(v
                => v >= 0).ToList() : new List<long>();
        }
        catch { return new List<long>(); }
    }

    // Consigne un plantage au démarrage. Renvoie true quand la limite est atteinte ET qu'il y avait quelque chose à annuler : le
    // gestionnaire a alors été restauré et le drapeau écrit.
    internal static bool RecordStartupCrash(string dir, long nowMs, HandlerOptions? options = null)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var stamps = Prune(Read(dir).Append(nowMs), nowMs);
            string file = Path.Combine(dir, StampsFile);
            if (!ShouldTrip(stamps, nowMs))
            {
                File.WriteAllLines(file, stamps.Select(s => s.ToString()));
                return false;
            }
            try
            {
                File.Delete(file);
            }
            catch (Exception)
            {
                // Nettoyage au mieux : fichier déjà supprimé ou verrouillé.
            }
            var o = options ?? HandlerOptions.FromEnvironment();
            if (!FilesHandler.IsActive(o))
                return false;          // gestionnaire non activé : rien à annuler, pas d'indicateur, pas de notification trompeuse
            var r = FilesHandler.Restore(o);
            FilesHandler.Log("crash guard: 3 startup crashes in 60 s, restore " + (r.Ok ? "ok" : "FAILED: " + r.Message));
            File.WriteAllText(Path.Combine(dir, FlagFile), nowMs.ToString());
            return true;
        }
        catch { return false; }
    }

    // Vrai une seule fois si le drapeau existe (et le supprime).
    internal static bool ConsumeFlag(string dir, string name = FlagFile)
    {
        try
        {
            string f = Path.Combine(dir, name);
            if (!File.Exists(f))
                return false;
            File.Delete(f);
            return true;
        }
        catch { return false; }
    }
}
