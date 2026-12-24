using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace WinlestiaSetup;

sealed partial class InstallEngine
{
    InstallResult Uninstall(InstallOptions o, IProgress<InstallProgress>? progress, CancellationToken cancel) =>
        Exclusive(() => UninstallSteps(o, progress, cancel));

    InstallResult UninstallSteps(InstallOptions o, IProgress<InstallProgress>? progress, CancellationToken cancel)
    {
        var dir = string.IsNullOrWhiteSpace(o.InstallDir) ? DetectCore()?.Path ?? _env.DefaultDir : o.InstallDir;
        if (!Path.IsPathFullyQualified(dir) || !_env.Sys.IsLocalFixed(dir) || !Directory.Exists(dir) || !IsOurs(dir))
            return Result(InstallOutcome.FailedRestored, "err.notours", dir);
        dir = Full(dir);
        var glass = Path.Combine(dir, "Glass-v5");
        var tx = Tx(dir);
        var failed = false;
        void Step(string key, double fraction, Action action)
        {
            progress?.Report(new InstallProgress(key, fraction, false));
            try { _env.Fault?.Invoke("step:" + key); action(); }
            catch (Exception e) when (e is not PowerCutException) { failed |= key == "files"; Warn(key + ": " + e.Message); }
        }
        // Fermeture et verrous d'abord : un refus ne doit rien avoir modifié.
        progress?.Report(new InstallProgress("stop", 0, true));
        if (cancel.IsCancellationRequested) return Result(InstallOutcome.Cancelled, "cancelled");
        try { Recover(tx); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { return Result(InstallOutcome.FailedPartial, "err.partial", e.Message); }

        string? closeError;
        try
        {
            _env.Fault?.Invoke("step:stop");
            closeError = CloseForWork(Path.Combine(dir, "Close-Winlestia.ps1"), dir);
        }
        catch (Exception e) when (e is not PowerCutException) { closeError = e.Message; }
        if (closeError != null) return Result(InstallOutcome.FailedRestored, "err.close", closeError);
        var locked = tx.FirstLocked(Obsolete(dir).Where(r => !Held(r)).ToList());
        if (locked != null) return Result(InstallOutcome.FailedRestored, "err.locked", locked);

        Step("restore", 0.15, () =>
        {
            var backend = new[] { "Winlestia.exe", "Panneaux.Glass.exe" }.Select(n => Path.Combine(glass, n)).FirstOrDefault(File.Exists);
            if (backend != null)
            {
                // Retrait, pas secours : le témoin que cet appel pose ne doit pas survivre dans les données gardées.
                var rescued = File.Exists(RescueFlag);
                _env.Sys.Run(backend, "--restore-taskbar", 15000);
                if (!rescued && File.Exists(RescueFlag)) File.Delete(RescueFlag);
            }
            if (!_env.Sys.EnsureExplorer()) Warn("taskbar did not come back");
        });
        Step("utask", 0.3, () => { DeleteTask(); DeleteRunValue(); });
        Step("undo", 0.45, () => Undo(dir));
        Step("uregistry", 0.6, () => RemoveRegistry(dir, o.RemoveData));
        Step("ushortcuts", 0.7, () => RemoveLinks(dir));
        Step("files", 0.8, () =>
        {
            RemoveProgram(dir);
            if (o.RemoveData) RemoveData(dir);
            tx.Sweep();
            Transaction.RemoveIfEmpty(dir);
            // Il reste des fichiers : ce témoin permet de réinstaller au même endroit.
            if (Directory.Exists(dir)
                && Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any(f => !Held(Path.GetRelativePath(dir, f))))
                File.WriteAllText(Path.Combine(dir, LeftoverName), "Fichiers conservés après la désinstallation de Winlestia.");
        });
        Step("verify", 0.95, () => { if (!_env.Sys.EnsureExplorer()) Warn("taskbar did not come back"); });
        progress?.Report(new InstallProgress("verify", 1, false));
        return failed ? Result(InstallOutcome.FailedPartial, "err.partial") : Result(InstallOutcome.Succeeded, "ok", dir);
    }

    void Undo(string dir)
    {
        var glass = Path.Combine(dir, "Glass-v5");
        var files = Path.Combine(glass, "Winlestia.Files.exe");
        if (File.Exists(files)) _env.Sys.Run(files, "--restore", 30000);
        var cleaner = Path.Combine(dir, "Restore-FolderHandler.ps1");
        if (File.Exists(cleaner))
            _env.Sys.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + cleaner + "\" -Exe \"" + files + "\"", 30000);
        ApplyTerminal(dir, false);
        RemoveSensors();
    }

    // Seule la copie de Program Files, inscriptible par les seuls administrateurs, peut être lancée avec des droits.
    void RemoveSensors()
    {
        const string rel = @"Winlestia\Sensors\Winlestia.Sensors.exe";
        var installed = Path.Combine(_env.ProgramFiles, rel);
        if (!File.Exists(installed)) return;
        var left = "sensors service was not removed: " + installed;
        if (Transaction.ThroughLink(_env.ProgramFiles, rel)) Warn(left + " (link)");
        else if (Unattended && !_env.Sys.IsElevated) Warn(left + " (administrator rights needed)");
        else
            try
            {
                if (_env.Sys.RunElevated(installed, "uninstall") != 0) Warn(left);
            }
            catch (System.ComponentModel.Win32Exception) { Warn(left + " (elevation refused)"); }
    }

    void RemoveRegistry(string dir, bool removeData)
    {
        const string root = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        SetCliPath(dir, false);
        ClearResume();
        _env.Hkcu.DeleteSubKeyTree(OwnKey, false);
        _env.Hkcu.DeleteSubKeyTree(InnoKey, false);
        string[] names;
        using (var all = _env.Hkcu.OpenSubKey(root)) names = all?.GetSubKeyNames() ?? Array.Empty<string>();
        foreach (var name in names)
            if (RegString(root + "\\" + name, "DisplayName") == "Winlestia") _env.Hkcu.DeleteSubKeyTree(root + "\\" + name, false);
        if (removeData) _env.Hkcu.DeleteSubKeyTree(@"Software\Winlestia", false);
    }

    /// <summary>Retire les fichiers du programme, jamais ceux que nous n'avons pas posés.</summary>
    void RemoveProgram(string dir)
    {
        var legacy = ReadManifest(dir) == null;
        var tx = Tx(dir);
        var files = Obsolete(dir);
        files.AddRange(new[] { ManifestName, LeftoverName, "install-stamp.txt", "Close-Winlestia.ps1", "Restore-FolderHandler.ps1" }
            .Where(n => File.Exists(Path.Combine(dir, n))));
        files = files.Distinct(StringComparer.OrdinalIgnoreCase).Where(r => !Held(r)).ToList();
        if (legacy && files.Count > 0) tx.MarkLegacy();
        var folders = files.Select(Path.GetDirectoryName).Concat(ManagedDirs).ToList();
        foreach (var rel in files)
        {
            var path = tx.Target(rel);
            File.SetAttributes(path, FileAttributes.Normal);
            if (!legacy) { File.Delete(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(tx.Old(rel))!);
            File.Move(path, tx.Old(rel));
        }
        Purge(tx, legacy);
        foreach (var folder in folders.Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase))
            RemoveEmptyTree(dir, folder!);
    }

    static void RemoveEmptyTree(string root, string rel)
    {
        if (Transaction.ThroughLink(root, rel)) return;
        var path = Path.Combine(root, rel);
        var inside = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        if (Directory.Exists(path))
            foreach (var sub in Directory.GetDirectories(path, "*", inside).OrderByDescending(d => d.Length))
                Transaction.RemoveIfEmpty(sub);
        for (var at = rel; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
            Transaction.RemoveIfEmpty(Path.Combine(root, at));
    }

    void RemoveData(string dir)
    {
        var runtime = ManagedDirs.SelectMany(d => Walk(dir, d)).Where(Transaction.IsProtected)
            .Select(r => Path.Combine(dir, r)).ToList();
        var data = new[] { "Panneaux", "Winlestia", "Panneaux \u00B7 Caelestia Windows", @"Programs\Winlestia-backups" }
            .Select(n => Path.Combine(_env.LocalAppData, n));
        foreach (var path in runtime.Concat(data))
            if ((File.Exists(path) || Directory.Exists(path)) && !_env.Sys.Recycle(path)) Warn("Recycle Bin refused: " + path);
        foreach (var sub in ManagedDirs) RemoveEmptyTree(dir, sub);
    }
}
