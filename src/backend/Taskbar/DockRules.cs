// language: C# 12, file: DockRules.cs, target: Windows 11 / .NET 8. Règles pures du dock (comportements de la barre Windows) : clé
// d'épingle
// exécutable + arguments, choix du clic gauche, filtre d'événements de fenêtre, repli par nom de fichier, AUMID empaqueté.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PanneauxGlass;

internal static class DockRules
{
    internal enum ClickKind
    {
        Launch, Activate, Minimize
    }
    internal const uint EventForeground = 3, EventMenuStart = 4, EventMenuEnd = 5, EventMinimizeStart = 0x16, EventMinimizeEnd = 0x17,
        EventCreate = 0x8000, EventDestroy = 0x8001,
        EventShow = 0x8002, EventHide = 0x8003, EventNameChange = 0x800C, EventCloaked = 0x8017, EventUncloaked = 0x8018;

    // Clé de regroupement / d'épingle : « chemin » seul, ou « chemin|arguments » (« | » est interdit dans un chemin Windows).
    internal static string GroupKey(string path, string args) => string.IsNullOrEmpty(args) ? path : path + "|" + args;
    internal static (string Path, string Args) SplitKey(string key)
    {
        int cut = key.IndexOf('|');
        return cut < 0 ? (key, "") : (key.Substring(0, cut), key.Substring(cut + 1));
    }
    internal static string PinId(string target, string args) => "dock:" + GroupKey(target, args);
    internal static bool SameLaunch(string targetA, string argsA, string targetB, string argsB)
        => !string.IsNullOrWhiteSpace(targetA) && string.Equals(targetA, targetB, StringComparison.OrdinalIgnoreCase)
            && string.Equals(argsA ?? "", argsB ?? "", StringComparison.OrdinalIgnoreCase);

    // Arguments d'une commande de relance qui distinguent vraiment deux fenêtres du même exécutable (profil de navigateur, PWA) ;
    // tout autre argument (fichier ouvert, option) est ignoré pour ne jamais scinder un groupe à tort.
    static readonly Regex Distinguishing = new(@"(^|\s)(--(app-id|app|profile-directory|user-data-dir)=|-P\s|-profile\s)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static string RelaunchArgs(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return "";
        string text = Environment.ExpandEnvironmentVariables(command.Trim()), rest;
        if (text[0] == '"')
        {
            int end = text.IndexOf('"', 1);
            rest = end > 0 ? text.Substring(end + 1) : "";
        }
        else
        {
            var match = Regex.Match(text, @"^.*?\.exe", RegexOptions.IgnoreCase);
            rest = match.Success ? text.Substring(match.Length) : "";
        }
        rest = rest.Trim();
        return rest.Length > 0 && Distinguishing.IsMatch(" " + rest) ? rest : "";
    }

    // Clic gauche : lancer sans fenêtre ; réduire l'unique fenêtre si elle est au premier plan ; sinon activer (la plus haute dans le
    // z-order) ; avec plusieurs fenêtres dont l'une est au premier plan, passer à la suivante dans un ordre stable (poignées croissantes).
    internal static (ClickKind Kind, long Hwnd) Click(IReadOnlyList<long> zOrder, long foreground,
        bool foregroundMinimized = false)
    {
        if (zOrder.Count == 0)
            return (ClickKind.Launch, 0);
        if (!zOrder.Contains(foreground))
            return (ClickKind.Activate, zOrder[0]);
        // Une fenêtre déjà réduite peut rester « au premier plan » (rien d'autre n'a pris la place) : le clic la rouvre.
        if (zOrder.Count == 1)
            return (foregroundMinimized ? ClickKind.Activate : ClickKind.Minimize, foreground);
        var stable = zOrder.OrderBy(h => h).ToArray();
        return (ClickKind.Activate, stable[(Array.IndexOf(stable, foreground) + 1) % stable.Length]);
    }

    // Repli par nom de fichier : seulement pour une fenêtre sans identité plus fiable (pas d'AUMID, vrai chemin), un nom assez long, un
    // seul épinglage de ce nom, et un exécutable qui n'appartient à aucune autre épingle.
    internal static bool FallbackAllowed(string windowAumid, bool pseudoPath, string windowStem, string pinName, int pinsSharingName,
        bool ownedByOtherPin)
        => windowAumid.Length == 0 && !pseudoPath && pinName.Length >= 3 && windowStem == pinName && pinsSharingName <= 1
            && !ownedByOtherPin;

    // Premier AUMID de paquet (« Famille!App ») parmi les candidats : fenêtre cadre, fenêtre enfant, processus réel.
    internal static string PackagedAumid(IEnumerable<string?> candidates) => candidates.FirstOrDefault(a => a != null && a.Contains('!'))
        ?? "";

    // Un programme lancé par un chemin de fichier peut être élevé ; une cible shell (AppsFolder) ou un pseudo-chemin ne le peut pas.
    internal static bool CanElevate(string path, bool fileExists) => fileExists
        && !path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
        && !CatalogueWatchRules.IsPseudoPath(path);

    // Dernière fenêtre d'application au premier plan : une fenêtre du shell (dock, panneaux) ne remplace jamais la mémorisée.
    internal static long TrackForeground(long previous, long window, bool ownProcess) => ownProcess || window == 0 ? previous : window;
    // Premier plan vu par le dock : si le premier plan réel est une fenêtre du shell (le dock a pris le focus au clic), l'application
    // mémorisée.
    internal static long EffectiveForeground(long current, bool currentIsOwn, long lastApp) => currentIsOwn
        && lastApp != 0 ? lastApp : current;
    // Événement de fenêtre utile au dock : fenêtre (idObject 0, idChild 0) pour les événements d'objet, tout événement système suivi.
    internal static bool EventRelevant(uint kind, int idObject, int idChild) => kind switch
    {
        EventForeground or EventMinimizeStart or EventMinimizeEnd => true,
        EventCreate or EventDestroy or EventShow or EventHide or EventNameChange or EventCloaked or EventUncloaked => idObject == 0
            && idChild == 0,
        _ => false
    };
    // Suivi d'un menu natif lancé par un clic droit sur une icône de notification (voir QtTray.TrayAction) : seulement tant qu'on
    // l'attend (watching). MENUSTART l'active ; MENUEND le termine (ended = vrai une seule fois) et désarme la surveillance.
    internal static (bool Watching, bool Active, bool Ended) MenuStep(bool watching, bool active, uint kind)
    {
        if (!watching)
            return (false, false, false);
        if (kind == EventMenuStart)
            return (true, true, false);
        if (kind == EventMenuEnd && active)
            return (false, false, true);
        return (true, active, false);
    }
    // Les changements de titre sont fréquents (terminaux, lecteurs) : délai plus long que pour une fenêtre qui apparaît ou disparaît.
    internal static TimeSpan Delay(uint kind) => TimeSpan.FromMilliseconds(kind == EventNameChange ? 400 : 120);
    // Échéance unique regroupant une rafale : la plus proche gagne, jamais repoussée (un flot de titres ne bloque pas le rafraîchissement).
    internal static DateTime NextDue(DateTime? current, DateTime nowUtc, uint kind)
    {
        var wanted = nowUtc + Delay(kind);
        return current is DateTime due && due <= wanted ? due : wanted;
    }

    // Icône de notification : le processus propriétaire peut-il être arrêté depuis la croix du panneau ? Refus pour le shell et ses
    // processus liés (Winlestia, Python du frontal, surveillance), les hôtes système (explorateur : volume, réseau, USB, Bluetooth,
    // alimentation), une autre session ou un processus qu'on ne peut pas ouvrir.
    static readonly HashSet<string> TrayKillDenied = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "svchost", "csrss", "winlogon", "services", "lsass", "smss", "wininit", "dwm", "SecurityHealthSystray",
        "SecurityHealthService", "sihost", "ctfmon", "fontdrvhost", "RuntimeBroker", "ShellExperienceHost", "StartMenuExperienceHost",
        "SearchHost", "audiodg", "MsMpEng", "System", "Idle", "python", "pythonw", "py", "pyw", "Panneaux.Glass", "Winlestia"
    };
    internal static bool TrayKillAllowed(string exePath, int pid, ISet<int> shellPids, bool sameSession, bool openable)
    {
        if (string.IsNullOrWhiteSpace(exePath) || pid <= 0 || shellPids.Contains(pid) || !sameSession || !openable)
            return false;
        string stem = System.IO.Path.GetFileNameWithoutExtension(exePath);
        return stem.Length > 0 && !TrayKillDenied.Contains(stem) && !stem.Contains("watchdog", StringComparison.OrdinalIgnoreCase)
            && !stem.StartsWith("Winlestia", StringComparison.OrdinalIgnoreCase)
                && !stem.StartsWith("Panneaux", StringComparison.OrdinalIgnoreCase);
    }
}
