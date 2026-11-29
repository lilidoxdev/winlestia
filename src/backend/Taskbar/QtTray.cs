// C# 12 / QtTray.cs / Windows 11. Zone de notification exposée à QML : liste d'icônes (PNG en cache) et clics natifs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
    DateTime trayWantedUntil;

    // Les PNG ne sont dessinés qu'avec standardTray, ou tant que la liste des applications en arrière-plan est consultée.
    bool TrayWanted => Store.State.StandardTray || DateTime.UtcNow < trayWantedUntil;
    void TrayWantFor(TimeSpan span) => trayWantedUntil = DateTime.UtcNow + span;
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
            try { name = FileVersionInfo.GetVersionInfo(exe).FileDescription; }
            catch (Exception) { name = null; }
            if (string.IsNullOrWhiteSpace(name))
                name = Path.GetFileNameWithoutExtension(exe);
            trayNames[exe] = name;
        }
        return name;
    }
    // Lecture du cache uniquement : les PNG sont dessinés en tâche de fond. Aucun sondage ni abonnement tant que ni standardTray ni la
    // liste d'arrière-plan n'en ont besoin ; un changement d'icône ne déclenche jamais RefreshDockApps.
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
        if (trayCache != null && !trayStale)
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
                hidden = info.Hidden,
                icon = trayFiles.TryGetValue(info.Key, out var shown) ? shown.File : ""
            });
        }
        return result.ToArray();
    }
    void DropTrayFile(string key)
    {
        string file = trayFiles[key].File;
        trayFiles.Remove(key);
        DeleteUnusedTrayFile(file);
    }
    void DeleteUnusedTrayFile(string file)
    {
        if (!trayFiles.Values.Any(v => v.File == file))
            Safe.Try(() => File.Delete(file));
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
        return TrayHost.Current?.Click(key, kind, x, y) == true ? null : "Cette icône de notification n’est plus disponible.";
    }
}
