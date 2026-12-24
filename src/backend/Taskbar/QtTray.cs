// C# 12 / QtTray.cs / Windows 11. Zone de notification exposée à QML : liste d'icônes (PNG en cache) et clics natifs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace PanneauxGlass;

internal sealed partial class QtShellBridge
{
    // Clé d'icône -> (révision dessinée, fichier PNG). Touché uniquement par le thread UI. Les fichiers sont nommés par contenu :
    // plusieurs clés peuvent en partager un.
    readonly Dictionary<string, (int Rev, string File)> trayFiles = new();
    readonly HashSet<string> trayRendering = new();
    readonly Dictionary<string, string> trayNames = new(StringComparer.OrdinalIgnoreCase);
    TrayHost? trayWatched;
    object[]? trayCache;
    bool trayStale = true;
    int trayPending;

    // Les PNG sont toujours dessinés : la zone de notification standard est permanente.
    bool TrayWanted => true;
    string TrayDirectory => Path.Combine(cache, "icons");
    // Changement d'icône : au plus 2 mises à jour par seconde (coup unique de fin). Ne touche jamais au relevé du dock.
    void TrayChanged()
    {
        if (disposed || !TrayWanted)
        {
            trayStale = true;
            return;
        }
        if (System.Threading.Interlocked.Exchange(ref trayPending, 1) != 0)
            return;
        _ = System.Threading.Tasks.Task.Delay(500).ContinueWith(_ => dispatcher.BeginInvoke((Action)(() =>
        {
            trayPending = 0;
            trayStale = true;
        })));
    }
    string TrayName(string exe, string tip)
    {
        if (exe.Length == 0)
            return tip;
        if (!trayNames.TryGetValue(exe, out string? name))
        {
            try
            {
                name = FileVersionInfo.GetVersionInfo(exe).FileDescription;
            }
            catch (Exception) { name = null; }
            if (string.IsNullOrWhiteSpace(name))
                name = Path.GetFileNameWithoutExtension(exe);
            trayNames[exe] = name;
        }
        return name;
    }
    // Lecture du cache uniquement : les PNG sont dessinés en tâche de fond. Aucun sondage ; un changement d'icône ne déclenche jamais
    // RefreshDockApps.
    object[] TrayState()
    {
        var host = TrayHost.Current;
        if (!ReferenceEquals(trayWatched, host))
        {
            trayWatched = host;
            trayStale = true;
            if (host == null)
            {
                trayFiles.Clear();
                trayCache = Array.Empty<object>();
            }
        }
        if (host == null)
            return trayCache ??= Array.Empty<object>();
        if (!TrayWanted)
            return trayCache ?? Array.Empty<object>();
        if (trayCache != null && !trayStale && !host.PruneDead())
            return trayCache;
        if (!trayWiredHosts.Contains(host))
        {
            trayWiredHosts.Add(host);
            host.Changed += () => dispatcher.BeginInvoke((Action)TrayChanged);
        }
        trayStale = false;
        return trayCache = BuildTrayState(host);
    }
    readonly HashSet<TrayHost> trayWiredHosts = new();
    object[] BuildTrayState(TrayHost host)
    {
        var list = host.Snapshot();
        var live = new HashSet<string>(list.Select(i => i.Key));
        foreach (string gone in trayFiles.Keys.Where(k => !live.Contains(k)).ToArray())
            DropTrayFile(gone);
        var result = new List<object>();
        HashSet<int>? shellPids = null;
        var owners = new HashSet<(uint, string)>(list.Select(i => (i.Pid, i.Exe)));
        foreach (var gone in trayKillable.Keys.Where(k => !owners.Contains(k)).ToArray())
            trayKillable.Remove(gone);
        foreach (var info in list)
        {
            bool fresh = trayFiles.TryGetValue(info.Key, out var done) && done.Rev == info.IconRev;
            if (info.HasIcon && !fresh && trayRendering.Add(info.Key))
            {
                var captured = info;
                _ = System.Threading.Tasks.Task.Run(() =>
                {
                    string? file = null;
                    try
                    {
                        Directory.CreateDirectory(TrayDirectory);
                        file = host.RenderIcon(captured.Key, captured.IconRev, TrayDirectory);
                    }
                    catch (Exception ex) { Store.Log("Icône de notification : " + ex.Message); }
                    dispatcher.BeginInvoke((Action)(() =>
                    {
                        trayRendering.Remove(captured.Key);
                        if (disposed || file == null)
                            return;
                        // Fichier supprimé entre-temps (icône partagée libérée par une autre clé) : ne pas publier, nouveau rendu.
                        if (!File.Exists(file))
                        {
                            trayStale = true;
                            return;
                        }
                        string? previous = trayFiles.TryGetValue(captured.Key, out var old) ? old.File : null;
                        trayFiles[captured.Key] = (captured.IconRev, file);
                        if (previous != null && previous != file)
                            DeleteUnusedTrayFile(previous);
                        // Nouvelle image : relevé des icônes seulement (pas du dock).
                        trayStale = true;
                    }));
                });
            }
            result.Add(new
            {
                key = info.Key,
                tip = info.Tip,
                name = TrayName(info.Exe, info.Tip),
                path = info.Exe,
                canKill = trayKillable.TryGetValue((info.Pid, info.Exe), out bool ck) ? ck
                    : trayKillable[(info.Pid, info.Exe)] = TrayCanKill(info.Pid, info.Exe, ref shellPids),
                hidden = info.Hidden,
                icon = trayFiles.TryGetValue(info.Key, out var shown) ? shown.File : ""
            });
        }
        return result.ToArray();
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(uint pid, out uint session);
    // Session lue une seule fois : Process.SessionId relève tous les processus du système à chaque appel.
    static readonly uint OwnSession = (uint)Process.GetCurrentProcess().SessionId;
    // Réponse gardée tant que le processus a une icône (affichage seul : TrayKill revérifie toujours avant d'arrêter).
    readonly Dictionary<(uint Pid, string Exe), bool> trayKillable = new();
    // Droit d'arrêt : règle pure DockRules.TrayKillAllowed ; session identique et ouverture avec PROCESS_TERMINATE vérifiées ici.
    bool TrayCanKill(uint pid, string exe, ref HashSet<int>? shellPids)
    {
        if (pid == 0 || exe.Length == 0)
            return false;
        bool sameSession = ProcessIdToSessionId(pid, out uint session) && session == OwnSession;
        IntPtr handle = sameSession ? OpenProcess(0x1001, false, pid) : IntPtr.Zero;
        bool openable = handle != IntPtr.Zero;
        if (openable)
            CloseHandle(handle);
        shellPids ??= ProcessUsageSampler.ProtectedPids(ShellRoots());
        return DockRules.TrayKillAllowed(exe, (int)pid, shellPids, sameSession, openable);
    }
    // Arrêt du processus propriétaire d'une icône : la fenêtre donne le PID, les droits sont revérifiés ici. Puis purge des icônes mortes
    // (attente unique, hors thread UI) pour que l'entrée disparaisse tout de suite.
    string? TrayKill(JsonElement args)
    {
        var host = TrayHost.Current;
        if (host == null || !host.Owner(Text(args, "key"), out uint pid, out long started))
            return "Cette icône de notification n’est plus disponible.";
        HashSet<int>? shellPids = null;
        string exe = TaskbarNative.ProcessImagePath(pid);
        if (!TrayCanKill(pid, exe, ref shellPids))
            return "Arrêt refusé pour ce processus.";
        // La poignée garde le PID réservé jusqu'à l'arrêt ; l'heure de création écarte un PID déjà réutilisé.
        IntPtr pin = TrayHost.Pin(pid, started);
        if (pin == IntPtr.Zero)
            return "Cette icône de notification n’est plus disponible.";
        try
        {
            var process = Process.GetProcessById((int)pid);
            process.Kill(false);
            Store.Log("Icône de notification : arrêt de " + Path.GetFileName(exe) + " (PID " + pid + ").");
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    process.WaitForExit(2000);
                }
                catch (Exception) { /* Déjà terminé. */ }
                finally { process.Dispose(); }
            }).ContinueWith(_ => host.Refresh());
        }
        catch (Exception ex)
        {
            Store.Log("Icône de notification : arrêt impossible (PID " + pid + ") : " + ex.Message);
            return "Impossible d’arrêter ce processus.";
        }
        finally { TrayHost.Unpin(pin); }
        return null;
    }
    void DropTrayFile(string key)
    {
        string file = trayFiles[key].File;
        trayFiles.Remove(key);
        DeleteUnusedTrayFile(file);
    }
    // Suppression différée (coup unique, pas de minuterie permanente) : le frontend peut encore afficher ou recharger l'ancienne URL
    // tant qu'il n'a pas relu le relevé ; le fichier n'est supprimé que s'il n'est plus référencé à l'échéance.
    void DeleteUnusedTrayFile(string file)
    {
        if (trayFiles.Values.Any(v => v.File == file))
            return;
        _ = System.Threading.Tasks.Task.Delay(30000).ContinueWith(_ => dispatcher.BeginInvoke((Action)(() =>
        {
            if (!trayFiles.Values.Any(v => v.File == file))
                Safe.Try(() => File.Delete(file));
        })));
    }
    // Clic natif sur une icône. L'ancre vient de QML (x, y en pixels écran) ; à défaut, du curseur, qui est l'origine du clic.
    string? TrayAction(JsonElement args)
    {
        string key = Text(args, "key"), kind = Text(args, "kind");
        int x, y;
        if (args.TryGetProperty("x", out _) && args.TryGetProperty("y", out _))
        {
            x = (int)Number(args, "x");
            y = (int)Number(args, "y");
        }
        else if (Native.GetCursorPos(out var cursor))
        {
            x = cursor.X;
            y = cursor.Y;
        }
        else
            return "Position du curseur indisponible.";
        if (kind == "right")
        {
            trayMenuActive = false;
            trayMenuWatching = true;
        }
        return TrayHost.Current?.Click(key, kind, x, y) == true ? null : "Cette icône de notification n’est plus disponible.";
    }
}
