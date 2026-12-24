// Ce que l'interface demande encore hors du moteur (voir Contract.cs).
using System.Diagnostics;

namespace WinlestiaSetup;

sealed class InstallInfo
{
    public bool Exists;
    public string Version = "";
    public string Dir = "";
    public bool FromInno;

    public static InstallInfo Detect()
    {
        var found = new InstallEngine().Detect();
        return found == null ? new InstallInfo()
            : new InstallInfo { Exists = true, Version = found.Version, Dir = found.Path, FromInno = found.Origin == InstallOrigin.Inno };
    }
}

static class Uninstaller
{
    static string System32(string name) => Path.Combine(Environment.SystemDirectory, name);

    // Nettoyage différé de la copie dans %TEMP% faite par RelocateIfNeeded (uniquement un dossier
    // WinlestiaSetup-xxxxxxxx directement sous
    // %TEMP%).
    public static void CleanTempCopy()
    {
        if (Ctx.O.DryRun || !Ctx.O.Relocated) return;
        var dir = Path.GetDirectoryName(Environment.ProcessPath!)!.TrimEnd('\\');
        if (!Path.GetFileName(dir).StartsWith("WinlestiaSetup-")
            || !Path.GetDirectoryName(dir)!.TrimEnd('\\').Equals(Path.GetTempPath().TrimEnd('\\'),
            StringComparison.OrdinalIgnoreCase)) return;
        try { Process.Start(new ProcessStartInfo(System32("cmd.exe"),
            "/c %SystemRoot%\\System32\\ping.exe -n 4 127.0.0.1 >nul & rmdir /s /q \"" + dir + "\"") {
            CreateNoWindow = true, UseShellExecute = false }); } catch { }
    }

    // Le désinstalleur ne doit pas s'exécuter depuis le dossier qu'il supprime : copie dans %TEMP% puis relance.
    public static bool RelocateIfNeeded(string[] args)
    {
        var exe = Environment.ProcessPath!;
        bool inside = Under(exe, Ctx.InstallDir) || Under(exe, Ctx.DefaultDir);
        if (!inside || Ctx.O.Relocated) return false;
        if (Ctx.O.DryRun) { Log.Write("[dry-run] would copy the setup to %TEMP% and relaunch (running from the install folder)");
            return false; }
        var tmp = Path.Combine(Path.GetTempPath(), "WinlestiaSetup-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(tmp);
        var copy = Path.Combine(tmp, "WinlestiaSetup.exe"); File.Copy(exe, copy, true);
        Process.Start(new ProcessStartInfo(copy, string.Join(" ", args.Select(a => "\"" + a + "\"")) + " --relocated") {
            UseShellExecute = false });
        return true;
    }

    static bool Under(string path, string root) =>
        Path.GetFullPath(path).StartsWith(Path.GetFullPath(root).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}
