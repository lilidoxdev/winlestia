using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace WinlestiaSetup;

sealed class Options
{
    public bool Uninstall, RemoveData, FromShell, DryRun, NoMotion, Relocated;
    public string? Lang, Screenshots, Wallpaper;
    public bool DataChosen;

    public static Options Parse(string[] a)
    {
        var o = new Options();
        for (int i = 0; i < a.Length; i++)
        {
            switch (a[i].ToLowerInvariant())
            {
                case "--uninstall": o.Uninstall = true; break;
                case "--keep-data": o.RemoveData = false; o.DataChosen = true; break;
                case "--remove-data": o.RemoveData = true; o.DataChosen = true; break;
                case "--from-shell": o.FromShell = true; break;
                case "--dry-run": o.DryRun = true; break;
                case "--no-motion": o.NoMotion = true; break;
                case "--relocated": o.Relocated = true; break;
                case "--lang": if (i + 1 < a.Length) o.Lang = a[++i]; break;
                case "--screenshots": if (i + 1 < a.Length) o.Screenshots = a[++i]; break;
                case "--wallpaper": if (i + 1 < a.Length) o.Wallpaper = a[++i]; break;
            }
        }
        return o;
    }
}

static class Log
{
    static readonly object Gate = new();
    public static readonly List<string> Lines = new();
    public static string? File;
    public static void Write(string s)
    {
        var line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + s;
        lock (Gate)
        {
            Lines.Add(line);
            if (File != null) { try { System.IO.File.AppendAllText(File, line + Environment.NewLine); } catch { } }
        }
    }
}

static class Ctx
{
    public static Options O = new();
    public static InstallInfo Info = new();
    public static string Version = "0.0.0";
    public static bool Screenshot;

    public static string DefaultDir => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Winlestia");
    public static string InstallDir => Info.Exists && Info.Dir.Length > 0 ? Info.Dir : DefaultDir;

    public static void LoadVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "0.0.0";
        Version = v.Split('+')[0];
    }
}
