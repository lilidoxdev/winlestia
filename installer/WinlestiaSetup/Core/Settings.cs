// Réglages : chaque option écrit la clé que l'application lit, et seulement si la valeur change.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace WinlestiaSetup;

sealed partial class InstallEngine
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    string LanguagePath => Path.Combine(_env.DataDir, "Caelestia", "language.json");
    string ProfilePath => Path.Combine(_env.DataDir, "profil.json");
    string TerminalState => Path.Combine(_env.LocalAppData, "Winlestia", "terminal-backup", "state.json");
    string RescueFlag => Path.Combine(_env.LocalAppData, @"Winlestia\Files\handler-rescued.flag");
    string StartLink => Path.Combine(_env.StartMenuPrograms, "Winlestia.lnk");
    string DesktopLink => Path.Combine(_env.Desktop, "Winlestia.lnk");

    static JsonObject? ReadJson(string path)
    {
        if (!File.Exists(path)) return new JsonObject();
        try
        {
            var options = new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
            return JsonNode.Parse(File.ReadAllText(path), null, options) as JsonObject;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    static void WriteAtomic(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".setup-tmp";
        var bytes = new UTF8Encoding(false).GetBytes(text);
        using (var f = new FileStream(tmp, FileMode.Create)) { f.Write(bytes); f.Flush(true); }
        File.Move(tmp, path, true);
    }

    static T Get<T>(JsonObject? json, string key, T fallback)
    {
        try { return json?[key] is JsonNode n ? n.GetValue<T>() : fallback; }
        catch (Exception e) when (e is InvalidOperationException or FormatException) { return fallback; }
    }

    bool TaskExists() => _env.Sys.Run("schtasks.exe", "/query /tn " + _env.TaskName, 30000).Code == 0;
    static bool SamePathEntry(string entry, string dir) => Environment.ExpandEnvironmentVariables(entry).TrimEnd('\\')
        .Equals(dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    string UserPath()
    {
        using var k = _env.Hkcu.OpenSubKey("Environment");
        return k?.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
    }

    InstallOptions ReadOptionsCore()
    {
        var found = DetectCore();
        var dir = found?.Path ?? Full(_env.DefaultDir);
        var prefs = ReadJson(_env.PrefsPath);
        var style = Get(prefs, "GlassStyle", "");
        var theme = Get(prefs, "Theme", "nuit");
        var name = Get(ReadJson(ProfilePath), "displayName", "");
        if (name.Length == 0) name = RegString(@"Software\Winlestia", "DisplayName") ?? _env.UserName;
        var language = Get(ReadJson(LanguagePath), "language", "auto");
        var o = new InstallOptions
        {
            InstallDir = dir,
            UserName = name,
            GlassStyle = InstallOptions.GlassStyles.Contains(style) ? style : "profond",
            Theme = InstallOptions.Themes.Contains(theme) ? theme : "nuit",
            Language = InstallOptions.Languages.Contains(language) ? language : "auto",
            FilesReplacesExplorer = Get(prefs, "FilesDefaultHandler", true),
            ReplaceTaskbar = Get(prefs, "ReplaceTaskbar", true),
            Dock = Get(prefs, "DockVisible", true),
            Pill = Get(prefs, "Pill", true),
            SocialRail = Get(prefs, "SocialRailVisible", true),
            BookmarksRail = Get(prefs, "BookmarksRailVisible", true),
            IntegrateTerminal = File.Exists(TerminalState),
            AutoTheme = Get(prefs, "AutoTheme", false),
        };
        if (found == null) return o;
        using var run = _env.Hkcu.OpenSubKey(RunKey);
        using var own = _env.Hkcu.OpenSubKey(OwnKey);
        o.StartWithWindows = run?.GetValue("Panneaux") != null || TaskExists();
        o.DesktopShortcut = own?.GetValue("DesktopShortcut") is int d ? d != 0 : File.Exists(DesktopLink);
        o.StartMenuShortcut = File.Exists(StartLink);
        var cli = Path.Combine(dir, @"Glass-v5\cli");
        o.AddCliToPath = UserPath().Split(';').Any(p => SamePathEntry(p, cli) || SamePathEntry(p, Path.Combine(dir, "Glass-v5")));
        return o;
    }

    void ApplySettings(string dir, InstallOptions o)
    {
        ApplyPreferences(o);
        // Choix explicite de Fichiers : sinon l'application le désactiverait au démarrage à cause d'un ancien secours.
        if (o.FilesChosen && o.FilesReplacesExplorer && File.Exists(RescueFlag)) File.Delete(RescueFlag);
        ApplyFolderHandler(dir, o.FilesReplacesExplorer);
        if (o.Language != Get(ReadJson(LanguagePath), "language", "auto") && InstallOptions.Languages.Contains(o.Language))
            WriteAtomic(LanguagePath, new JsonObject { ["language"] = o.Language }.ToJsonString());
        var name = o.UserName.Trim();
        if (name.Length == 0) return;
        var profile = ReadJson(ProfilePath) ?? new JsonObject();
        profile["displayName"] = name;
        profile["version"] = _env.Version;
        if (profile["installedAt"] == null) profile["installedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        WriteAtomic(ProfilePath, profile.ToJsonString());
        using var k = _env.Hkcu.CreateSubKey(@"Software\Winlestia");
        k.SetValue("DisplayName", name);
    }

    void ApplyPreferences(InstallOptions o)
    {
        var prefs = ReadJson(_env.PrefsPath);
        if (prefs == null) { Warn("preferences-glass.json is unreadable: left untouched"); return; }
        var changed = false;
        void Set<T>(string key, T value, T fallback)
        {
            if (EqualityComparer<T>.Default.Equals(Get(prefs, key, fallback), value)) return;
            prefs![key] = JsonValue.Create(value);
            changed = true;
        }
        Set("ReplaceTaskbar", o.ReplaceTaskbar, true);
        Set("DockVisible", o.Dock, true);
        Set("Pill", o.Pill, true);
        Set("SocialRailVisible", o.SocialRail, true);
        Set("BookmarksRailVisible", o.BookmarksRail, true);
        Set("FilesDefaultHandler", o.FilesReplacesExplorer, true);
        // Sans ce drapeau, l'application réactiverait le remplacement de l'Explorateur à son premier démarrage.
        if (!o.FilesReplacesExplorer) Set("FilesDefaultsMigrated", true, false);
        var style = Get(prefs, "GlassStyle", "");
        if (InstallOptions.GlassStyles.Contains(o.GlassStyle) && o.GlassStyle != (style.Length == 0 ? "profond" : style))
            Set("GlassStyle", o.GlassStyle, "");
        if (InstallOptions.Themes.Contains(o.Theme) && o.Theme != Get(prefs, "Theme", "nuit"))
            Set("Theme", o.Theme, "nuit");
        Set("AutoTheme", o.AutoTheme, false);
        if (!changed) return;
        var backup = _env.PrefsPath + ".setup-backup";
        if (File.Exists(_env.PrefsPath) && !File.Exists(backup)) File.Copy(_env.PrefsPath, backup);
        WriteAtomic(_env.PrefsPath, prefs.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    void ApplyFolderHandler(string dir, bool on)
    {
        var files = Path.Combine(dir, @"Glass-v5\Winlestia.Files.exe");
        if (!File.Exists(files)) return;
        var (code, output) = _env.Sys.Run(files, on ? "--register \"" + files + "\"" : "--restore", 30000);
        if (code != 0) Warn("Winlestia.Files: " + output);
    }

    void ApplyTerminal(string dir, bool on)
    {
        if (!on && !File.Exists(TerminalState)) return;
        var python = Path.Combine(dir, @"Caelestia-Windows\.venv\Scripts\python.exe");
        var script = Path.Combine(dir, @"Winlestia-Terminal\install.py");
        if (!File.Exists(python) || !File.Exists(script)) { Warn("terminal integration files missing"); return; }
        var (code, output) = _env.Sys.Run(python, "\"" + script + "\"" + (on ? "" : " --restore"), 120000);
        if (code != 0) Warn("install.py: " + output);
    }

    void RemoveLinks(string dir)
    {
        foreach (var folder in new[] { _env.StartMenuPrograms, _env.Desktop })
            if (Directory.Exists(folder))
                foreach (var lnk in Directory.GetFiles(folder, "*.lnk"))
                {
                    var target = _env.Sys.ShortcutTarget(lnk);
                    if (target.Length > 0 && Path.IsPathFullyQualified(target) && Under(target, dir)) File.Delete(lnk);
                }
    }

    void ApplyShortcuts(string dir, InstallOptions o)
    {
        RemoveLinks(dir);
        var glass = Path.Combine(dir, "Glass-v5");
        var exe = Path.Combine(glass, "Winlestia.exe");
        if (o.DesktopShortcut) _env.Sys.Shortcut(DesktopLink, exe, "--qt-shell --show", glass);
        if (!o.StartMenuShortcut) return;
        Directory.CreateDirectory(_env.StartMenuPrograms);
        _env.Sys.Shortcut(StartLink, exe, "--qt-shell --show", glass);
        var rescue = Path.Combine(glass, "RETABLIR_BARRE_WINDOWS.exe");
        if (File.Exists(rescue))
            _env.Sys.Shortcut(Path.Combine(_env.StartMenuPrograms, _env.Label("sc.restore") + ".lnk"), rescue, "", glass);
        _env.Sys.Shortcut(Path.Combine(_env.StartMenuPrograms, _env.Label("sc.uninstall") + ".lnk"),
            Path.Combine(dir, @"Setup\WinlestiaSetup.exe"), "--uninstall", Path.Combine(dir, "Setup"));
    }

    void SetCliPath(string dir, bool on)
    {
        var current = UserPath();
        var cli = Path.Combine(dir, @"Glass-v5\cli");
        var legacy = Path.Combine(dir, "Glass-v5");
        var parts = current.Split(';').ToList();
        var kept = parts.Where(p => !SamePathEntry(p, legacy) && (on || !SamePathEntry(p, cli))).ToList();
        if (on && !kept.Any(p => SamePathEntry(p, cli)))
        {
            if (kept.Count > 0 && kept[^1].Length == 0) kept.RemoveAt(kept.Count - 1);
            kept.Add(cli);
        }
        var next = string.Join(";", kept);
        if (next == current) return;
        using var k = _env.Hkcu.CreateSubKey("Environment");
        var kind = k.GetValueNames().Contains("Path", StringComparer.OrdinalIgnoreCase)
            ? k.GetValueKind("Path") : RegistryValueKind.ExpandString;
        k.SetValue("Path", next, kind);
        _env.Sys.EnvironmentChanged();
    }

    void ApplyRegistry(string dir, InstallOptions o, DetectedInstall? previous)
    {
        if (previous != null && !Same(previous.Path, dir)) SetCliPath(previous.Path, false);
        SetCliPath(dir, o.AddCliToPath);
        using (var k = _env.Hkcu.CreateSubKey(OwnKey))
        {
            var setup = Path.Combine(dir, @"Setup\WinlestiaSetup.exe");
            k.SetValue("DisplayName", "Winlestia");
            k.SetValue("DisplayVersion", _env.Version);
            k.SetValue("Publisher", "dj");
            k.SetValue("InstallLocation", dir);
            k.SetValue("DisplayIcon", Path.Combine(dir, @"Glass-v5\Winlestia.exe"));
            k.SetValue("UninstallString", "\"" + setup + "\" --uninstall");
            k.SetValue("QuietUninstallString", "\"" + setup + "\" --uninstall --silent");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("DesktopShortcut", o.DesktopShortcut ? 1 : 0, RegistryValueKind.DWord);
        }
        _env.Hkcu.DeleteSubKeyTree(InnoKey, false);
    }

    void DeleteRunValue()
    {
        using var run = _env.Hkcu.OpenSubKey(RunKey, true);
        run?.DeleteValue("Panneaux", false);
    }

    void DeleteTask()
    {
        if (!TaskExists()) return;
        var (code, output) = _env.Sys.Run("schtasks.exe", "/delete /tn " + _env.TaskName + " /f", 30000);
        if (code != 0) Warn("schtasks: " + output);
    }

    void ApplyStartup(string dir, bool on)
    {
        if (!on) { DeleteTask(); DeleteRunValue(); return; }
        var exe = Path.Combine(dir, @"Glass-v5\Winlestia.exe");
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        var xml = TaskXml(user, exe);
        Directory.CreateDirectory(_env.Temp);
        var tmp = Path.Combine(_env.Temp, "winlestia-task-" + Guid.NewGuid().ToString("N") + ".xml");
        File.WriteAllText(tmp, xml, Encoding.Unicode);
        try
        {
            var (code, output) = _env.Sys.Run("schtasks.exe", "/create /tn " + _env.TaskName + " /xml \"" + tmp + "\" /f", 30000);
            if (code != 0) { Warn("schtasks: " + output); return; }
        }
        finally { File.Delete(tmp); }
        DeleteRunValue();
    }

    static string TaskXml(string user, string exe)
    {
        static string E(string s) => SecurityElement.Escape(s) ?? "";
        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n"
            + "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n"
            + "<RegistrationInfo><Description>WinlestiaShell</Description></RegistrationInfo>\n"
            + "<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + E(user) + "</UserId></LogonTrigger></Triggers>\n"
            + "<Principals><Principal id=\"Author\"><UserId>" + E(user) + "</UserId><LogonType>InteractiveToken</LogonType>"
            + "<RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\n"
            + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>"
            + "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>"
            + "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowHardTerminate>true</AllowHardTerminate>"
            + "<StartWhenAvailable>false</StartWhenAvailable><RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>"
            + "<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden>"
            + "<RunOnlyIfIdle>false</RunOnlyIfIdle><WakeToRun>false</WakeToRun><ExecutionTimeLimit>PT0S</ExecutionTimeLimit>"
            + "<Priority>4</Priority></Settings>\n"
            + "<Actions Context=\"Author\"><Exec><Command>" + E("\"" + exe + "\"") + "</Command><Arguments>--qt-shell</Arguments>"
            + "<WorkingDirectory>" + E(Path.GetDirectoryName(exe)!) + "</WorkingDirectory></Exec></Actions>\n</Task>\n";
    }

    void Stamp(string dir)
    {
        var path = Path.Combine(dir, "install-stamp.txt");
        if (!File.Exists(path)) File.WriteAllText(path, $"{Guid.NewGuid()} {DateTime.UtcNow:yyyy-MM-dd'T'HH:mm:ss'Z'}\n");
    }
}
