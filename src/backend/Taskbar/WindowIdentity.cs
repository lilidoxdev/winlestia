// language: C# 12, file: WindowIdentity.cs, target: Windows 11 / .NET 8. Identité réelle d'une fenêtre : programme de relance déclaré
// par la fenêtre, sinon premier ancêtre non auxiliaire (steamwebhelper → steam.exe). Mise en cache par fenêtre.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace PanneauxGlass;

internal static class WindowIdentity
{
    sealed record Cached(uint Pid, string Source, string Path, string Aumid, string Name, long Expires, bool Final, string Args = "");
    static readonly object gate = new();
    static readonly Dictionary<IntPtr, Cached> cache = new();
    // Lanceurs génériques : une commande de relance qui les vise n'identifie pas l'application.
    static readonly HashSet<string> Launchers = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "rundll32.exe", "wscript.exe", "cscript.exe", "conhost.exe", "explorer.exe", "mshta.exe"
    };
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int SHLoadIndirectString(string source, StringBuilder buffer, uint size, IntPtr reserved);

    // « "C:\a b\x.exe" /arg » ou « C:\a b\x.exe /arg » → chemin de l'exécutable ; vide si la commande ne vise pas un .exe absolu.
    internal static string RelaunchExe(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return "";
        string text = Environment.ExpandEnvironmentVariables(command.Trim()), exe;
        if (text[0] == '"')
        {
            int end = text.IndexOf('"', 1);
            exe = end > 1 ? text.Substring(1, end - 1) : "";
        }
        else
        {
            var match = System.Text.RegularExpressions.Regex.Match(text, @"^(.*?\.exe)(?=\s|$)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            exe = match.Success ? match.Groups[1].Value : "";
        }
        exe = exe.Trim();
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !System.IO.Path.IsPathRooted(exe)
            || Launchers.Contains(System.IO.Path.GetFileName(exe)))
            return "";
        return exe;
    }

    // Processus auxiliaires connus : jamais l'identité d'une application affichée dans le dock.
    internal static bool IsHelper(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        string name = System.IO.Path.GetFileName(path);
        return name.Equals("steamwebhelper.exe", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("webhelper.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("crashpad_handler.exe", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\cef\", StringComparison.OrdinalIgnoreCase);
    }

    // L'ancêtre appartient à la même arborescence d'application : son dossier contient (ou est) le dossier de l'auxiliaire.
    internal static bool SameAppTree(string helper, string ancestor)
    {
        string? folder = System.IO.Path.GetDirectoryName(ancestor);
        if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(helper))
            return false;
        folder = folder.TrimEnd('\\') + "\\";
        return helper.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
    }

    internal static string DisplayName(string? resource)
    {
        if (string.IsNullOrWhiteSpace(resource))
            return "";
        if (resource[0] != '@')
            return resource.Trim();
        return LoadIndirect(resource);
    }

    internal static string LoadIndirect(string resource)
    {
        try
        {
            var buffer = new StringBuilder(260);
            return SHLoadIndirectString(resource, buffer, (uint)buffer.Capacity, IntPtr.Zero) == 0 ? buffer.ToString() : "";
        }
        catch { return ""; }
    }

    internal static string AncestorExe(uint pid, string helperPath) => AncestorOf(pid, helperPath);
    static string AncestorOf(uint pid, string helperPath)
    {
        var snapshot = ProcessSnapshot.Capture();
        int current = (int)pid;
        for (int i = 0; i < 8; i++)
        {
            current = snapshot.ParentOf(current);
            if (current <= 0)
                break;
            string path = TaskbarNative.ProcessImagePath((uint)current);
            if (path.Length == 0 || IsHelper(path))
                continue;
            if (SameAppTree(helperPath, path))
                return path;
        }
        return "";
    }

    static string ProductName(string path)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(path).ProductName?.Trim() ?? "";
        }
        catch { return ""; }
    }

    // Chemin, AppUserModelID, nom d'affichage et arguments distinctifs de relance effectifs de la fenêtre ; le chemin d'origine reste
    // inchangé sans information.
    internal static (string Path, string Aumid, string Name, string Args) Resolve(IntPtr window, uint pid, string path)
    {
        long now = Environment.TickCount64;
        lock (gate)
            if (cache.TryGetValue(window, out var hit) && hit.Pid == pid && hit.Source == path && (hit.Final || now < hit.Expires))
                return (hit.Path, hit.Aumid, hit.Name, hit.Args);
        bool again;
        lock (gate)
            again = cache.TryGetValue(window, out var old) && old.Pid == pid && old.Source == path;
        var props = TaskbarNative.WindowRelaunchProps(window);
        string resolved = path, name = "", args = "";
        string relaunch = RelaunchExe(props.Command);
        if (relaunch.Length > 0 && File.Exists(relaunch))
        {
            resolved = relaunch;
            name = DisplayName(props.Name);
            args = DockRules.RelaunchArgs(props.Command);
        }
        else if (IsHelper(path))
        {
            string ancestor = AncestorOf(pid, path);
            if (ancestor.Length > 0)
                resolved = ancestor;
        }
        if (name.Length == 0 && !string.Equals(resolved, path, StringComparison.OrdinalIgnoreCase))
            name = ProductName(resolved);
        bool informative = props.Aumid.Length > 0 || !string.Equals(resolved, path, StringComparison.OrdinalIgnoreCase);
        // Une fenêtre sans information est relue une fois après 10 s (certaines applications déclarent leurs propriétés après coup).
        var entry = new Cached(pid, path, resolved, props.Aumid, name, now + 10000, informative || again, args);
        lock (gate)
            cache[window] = entry;
        return (resolved, props.Aumid, name, args);
    }

    internal static void Prune(IEnumerable<IntPtr> live)
    {
        var set = new HashSet<IntPtr>(live);
        lock (gate)
            foreach (var key in cache.Keys.Where(k => !set.Contains(k)).ToArray())
                cache.Remove(key);
    }
}
