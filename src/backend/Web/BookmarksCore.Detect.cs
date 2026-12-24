// C# 12 / .NET 8 / Windows 11. Favoris des navigateurs : détection des navigateurs installés
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
namespace PanneauxGlass;

internal static partial class BookmarksCore
{
    // ---- Détection ---------------------------------------------------------------------------------------------
    static string FromAppPaths(string exe)
    {
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                    if (key?.GetValue(null) is string path)
                    {
                        path = path.Trim('"');
                        if (File.Exists(path))
                            return path;
                    }
                }
                catch (Exception)
                {
                    // Clé App Paths absente : ce navigateur n'est pas installé.
                }
            }
        return "";
    }

    static string First(params string[] paths) => paths.FirstOrDefault(p => p.Length > 0 && File.Exists(p)) ?? "";

    // Extrait l'exécutable d'une commande de registre : "C:\x\chrome.exe" --flag  ou  C:\x\chrome.exe --flag.
    internal static string ExeFromCommand(string command)
    {
        command = (command ?? "").Trim();
        if (command.Length == 0)
            return "";
        if (command[0] == '"')
        {
            int end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : command.Trim('"');
        }
        int exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? command[..(exe + 4)] : command;
    }

    // SOFTWARE\Clients\StartMenuInternet (HKCU puis HKLM) : cherche l'entrée dont la commande pointe vers exeName.
    static string FromStartMenuInternet(string exeName)
    {
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var clients = baseKey.OpenSubKey(@"SOFTWARE\Clients\StartMenuInternet");
                    if (clients == null)
                        continue;
                    foreach (string name in clients.GetSubKeyNames())
                    {
                        using var cmd = clients.OpenSubKey(name + @"\shell\open\command");
                        string path = ExeFromCommand(cmd?.GetValue(null) as string ?? "");
                        if (path.Length > 0 && string.Equals(Path.GetFileName(path), exeName, StringComparison.OrdinalIgnoreCase)
                            && File.Exists(path))
                            return path;
                    }
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
                {
                    Store.Log("BookmarksCore.FromStartMenuInternet : " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        return "";
    }

    // Navigateur par défaut (ProgId choisi par l'utilisateur) : sa commande d'ouverture donne l'exécutable.
    static string FromDefaultProgId(string exeName)
    {
        try
        {
            string prog = DefaultProgId();
            if (prog.Length == 0)
                return "";
            using var cmd = Registry.ClassesRoot.OpenSubKey(prog + @"\shell\open\command");
            string path = ExeFromCommand(cmd?.GetValue(null) as string ?? "");
            if (string.Equals(Path.GetFileName(path), exeName, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                return path;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            Store.Log("BookmarksCore.FromDefaultProgId : " + ex.GetType().Name + ": " + ex.Message);
        }
        return "";
    }

    // Installation par utilisateur (%LOCALAPPDATA%) ou machine (Program Files, Program Files (x86)), puis registre.
    static string ExeFor(string exeName, string relative)
    {
        string w6432 = Environment.GetEnvironmentVariable("ProgramW6432") ?? "";
        string found = First(Path.Combine(Local, relative), Path.Combine(Programs, relative), Path.Combine(ProgramsX86, relative),
            w6432.Length > 0 ? Path.Combine(w6432, relative) : "");
        if (found.Length > 0)
            return found;
        found = FromAppPaths(exeName);
        if (found.Length == 0)
            found = FromStartMenuInternet(exeName);
        return found.Length > 0 ? found : FromDefaultProgId(exeName);
    }

    static readonly HashSet<string> loggedUndetected = new();

    // Une seule ligne par navigateur et par session : Detect() est rappelé à chaque rescan.
    static void LogUndetected(BrowserInfo b)
    {
        lock (loggedUndetected)
            if (!loggedUndetected.Add(b.Id))
                return;
        Store.Log("BookmarksCore.Detect : " + b.Id + " non détecté (exe=" + (b.Exe.Length > 0 ? "oui" : "non") + ", dossier profil="
            + (b.UserData.Length > 0 ? b.UserData : b.ProfileDir) + ")");
    }

    static bool SafeName(string? name) => !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(new[] { '\\', '/' }) < 0
        && !name.Contains("..");

    // Profil Chromium à lire : dernier profil utilisé (Local State), puis profils actifs, info_cache, Default, « Profile N », tout
    // dossier avec un Bookmarks. Premier qui a un fichier Bookmarks ; sinon le dernier utilisé (ou Default) même sans fichier.
    internal static string ResolveChromiumProfile(string userData)
    {
        var candidates = new List<string>();
        string? last = null;
        try
        {
            string state = Path.Combine(userData, "Local State");
            if (File.Exists(state))
            {
                using var doc = JsonDocument.Parse(ReadShared(state));
                if (doc.RootElement.TryGetProperty("profile", out var p))
                {
                    if (p.TryGetProperty("last_used", out var lu) && lu.ValueKind == JsonValueKind.String && SafeName(lu.GetString()))
                        candidates.Add(last = lu.GetString()!);
                    if (p.TryGetProperty("last_active_profiles", out var act) && act.ValueKind == JsonValueKind.Array)
                        foreach (var x in act.EnumerateArray())
                            if (x.ValueKind == JsonValueKind.String && SafeName(x.GetString()))
                                candidates.Add(x.GetString()!);
                    if (p.TryGetProperty("info_cache", out var info) && info.ValueKind == JsonValueKind.Object)
                        candidates.AddRange(info.EnumerateObject().Select(x => x.Name).Where(n => SafeName(n)));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Store.Log("BookmarksCore.ResolveChromiumProfile : " + ex.GetType().Name + ": " + ex.Message);
        }
        candidates.Add("Default");
        try
        {
            if (Directory.Exists(userData))
            {
                candidates.AddRange(Directory.EnumerateDirectories(userData, "Profile *").Select(d => Path.GetFileName(d))
                    .OrderBy(n => int.TryParse(n[8..], out int i) ? i : int.MaxValue).ThenBy(n => n, StringComparer.OrdinalIgnoreCase));
                candidates.AddRange(Directory.EnumerateDirectories(userData).Select(d => Path.GetFileName(d))
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Store.Log("BookmarksCore.ResolveChromiumProfile : " + ex.GetType().Name + ": " + ex.Message);
        }
        foreach (string name in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            if (File.Exists(Path.Combine(userData, name, "Bookmarks")))
                return Path.Combine(userData, name);
        return Path.Combine(userData, last ?? "Default");
    }

    public static List<BrowserInfo> Detect()
    {
        var list = new List<BrowserInfo>();
        void Add(string id, string name, string exe, bool chromium, string userData, params string[] procs)
        {
            var b = new BrowserInfo { Id = id, Name = name, Exe = exe, Chromium = chromium, UserData = userData, Processes = procs };
            try
            {
                if (exe.Length > 0)
                    b.InstallDir = Path.GetDirectoryName(exe) ?? "";
                if (chromium && Directory.Exists(userData))
                {
                    b.ProfileDir = id is not ("opera" or "operagx") ? ResolveChromiumProfile(userData) : userData;
                    b.Installed = exe.Length > 0 || File.Exists(b.BookmarksFile);
                }
                else if (!chromium)
                {
                    b.ProfileDir = FirefoxProfile();
                    b.Installed = b.ProfileDir.Length > 0;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Store.Log("BookmarksCore.Add : " + ex.GetType().Name + ": " + ex.Message);
            }
            if (!b.Installed)
                LogUndetected(b);
            list.Add(b);
        }
        Add("edge", "Microsoft Edge", ExeFor("msedge.exe", @"Microsoft\Edge\Application\msedge.exe"), true,
            Path.Combine(Local, @"Microsoft\Edge\User Data"),
            "msedge");
        Add("chrome", "Google Chrome", ExeFor("chrome.exe", @"Google\Chrome\Application\chrome.exe"), true,
            Path.Combine(Local, @"Google\Chrome\User Data"), "chrome");
        Add("brave", "Brave", ExeFor("brave.exe", @"BraveSoftware\Brave-Browser\Application\brave.exe"), true, Path.Combine(Local,
            @"BraveSoftware\Brave-Browser\User Data"), "brave");
        Add("opera", "Opera", First(Path.Combine(Local, @"Programs\Opera\opera.exe"), Path.Combine(Programs, @"Opera\opera.exe"),
            Path.Combine(Local, @"Programs\Opera\launcher.exe")), true, Path.Combine(Roaming, @"Opera Software\Opera Stable"), "opera");
        Add("operagx", "Opera GX", First(Path.Combine(Local, @"Programs\Opera GX\opera.exe"), Path.Combine(Programs,
            @"Opera GX\opera.exe"),
            Path.Combine(Local, @"Programs\Opera GX\launcher.exe")), true, Path.Combine(Roaming, @"Opera Software\Opera GX Stable"),
            "opera");
        Add("vivaldi", "Vivaldi", ExeFor("vivaldi.exe", @"Vivaldi\Application\vivaldi.exe"), true,
            Path.Combine(Local, @"Vivaldi\User Data"), "vivaldi");
        Add("firefox", "Mozilla Firefox", ExeFor("firefox.exe", @"Mozilla Firefox\firefox.exe"), false, "", "firefox");
        string def = DefaultBrowserId();
        foreach (var b in list)
            b.IsDefault = b.Id == def;
        return list;
    }

    internal static string BrowserIdFromProgId(string prog)
    {
        // OperaGX avant Opera : « OperaGX » contient aussi « Opera ».
        foreach (var (needle, id) in new[] { ("MSEdge", "edge"), ("Chrome", "chrome"), ("Brave", "brave"), ("Firefox", "firefox"),
            ("Vivaldi", "vivaldi"), ("OperaGX", "operagx"), ("Opera", "opera") })
            if (prog.Contains(needle, StringComparison.OrdinalIgnoreCase))
                return id;
        return "";
    }

    static string DefaultProgId()
    {
        foreach (string scheme in new[] { "https", "http" })
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\" + scheme + @"\UserChoice");
            if (key?.GetValue("ProgId") is string prog && prog.Length > 0)
                return prog;
        }
        return "";
    }

    static string DefaultBrowserId()
    {
        try
        {
            return BrowserIdFromProgId(DefaultProgId());
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            Store.Log("BookmarksCore.DefaultBrowserId : " + ex.GetType().Name + ": " + ex.Message);
        }
        return "";
    }

    static string FirefoxProfile() => FirefoxProfileIn(Path.Combine(Roaming, @"Mozilla\Firefox"));

    // Racine passée en paramètre : profiles.ini se teste sur un dossier temporaire sans toucher au vrai profil Firefox.
    internal static string FirefoxProfileIn(string root)
    {
        try
        {
            string ini = Path.Combine(root, "profiles.ini");
            if (!File.Exists(ini))
                return "";
            var sections = new List<(string name, Dictionary<string, string> values)>();
            foreach (string raw in File.ReadAllLines(ini))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';')
                    continue;
                if (line[0] == '[' && line[^1] == ']')
                {
                    sections.Add((line[1..^1], new(StringComparer.OrdinalIgnoreCase)));
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq > 0 && sections.Count > 0)
                    sections[^1].values[line[..eq].Trim()] = line[(eq + 1)..].Trim();
            }
            string Resolve(string path, bool relative) => relative ? Path.GetFullPath(Path.Combine(root, path.Replace('/', '\\')))
                : path.Replace('/', '\\');
            foreach (var s in sections.Where(s => s.name.StartsWith("Install", StringComparison.OrdinalIgnoreCase)))
                if (s.values.TryGetValue("Default", out var d) && d.Length > 0)
                {
                    string dir = Resolve(d, !Path.IsPathRooted(d));
                    if (Directory.Exists(dir))
                        return dir;
                }
            foreach (var s in sections.Where(s => s.name.StartsWith("Profile", StringComparison.OrdinalIgnoreCase)
                && s.values.GetValueOrDefault("Default") == "1"))
                if (s.values.TryGetValue("Path", out var p))
                {
                    string dir = Resolve(p, s.values.GetValueOrDefault("IsRelative", "1") != "0");
                    if (Directory.Exists(dir))
                        return dir;
                }
            foreach (var s in sections.Where(s => s.name.StartsWith("Profile", StringComparison.OrdinalIgnoreCase)))
                if (s.values.TryGetValue("Path", out var p))
                {
                    string dir = Resolve(p, s.values.GetValueOrDefault("IsRelative", "1") != "0");
                    if (File.Exists(Path.Combine(dir, "places.sqlite")))
                        return dir;
                }
            string profiles = Path.Combine(root, "Profiles");
            if (Directory.Exists(profiles))
                foreach (string dir in Directory.EnumerateDirectories(profiles)
                    .OrderByDescending(d => d.Contains("default-release", StringComparison.OrdinalIgnoreCase)))
                    if (File.Exists(Path.Combine(dir, "places.sqlite")))
                        return dir;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Store.Log("BookmarksCore.FirefoxProfile : " + ex.GetType().Name + ": " + ex.Message);
        }
        return "";
    }

    internal static bool IsRunning(BrowserInfo b)
    {
        foreach (string name in b.Processes)
        {
            Process[] found;
            try
            {
                found = Process.GetProcessesByName(name);
            }
            catch { return true; }
            foreach (var p in found)
            {
                try
                {
                    string? file = p.MainModule?.FileName;
                    if (file == null || b.InstallDir.Length == 0 || file.StartsWith(b.InstallDir, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch { return true; } // illisible : par prudence on considère que le navigateur tourne
                finally { p.Dispose(); }
            }
        }
        try
        {
            string lockfile = Path.Combine(b.UserData, "lockfile");
            if (File.Exists(lockfile))
            {
                using var fs = new FileStream(lockfile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
        }
        catch { return true; } // verrouillé (ou illisible) : le navigateur tourne
        return false;
    }
}
