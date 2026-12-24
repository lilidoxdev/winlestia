using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Threading;

namespace WinlestiaSetup;

sealed partial class InstallEngine
{
    const string OwnKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Winlestia";
    const string InnoKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{8E2B7C41-5F1A-4F7B-9C3D-6A2E0D5B7C18}_is1";
    const string ManifestName = "install-manifest.txt";
    const string LeftoverName = "winlestia-restes.txt";
    static readonly string[] ManagedDirs = { "Glass-v5", "Caelestia-Windows", "Winlestia-Terminal", @"Winjets\builtin", "Setup" };

    readonly SystemEnv _env;
    readonly List<string> _journal = new();
    readonly List<string> _warnings = new();

    public InstallEngine() : this(SystemEnv.Real()) { }
    internal InstallEngine(SystemEnv env) => _env = env;
    /// <summary>Mode silencieux : aucune boîte de dialogue, aucune demande UAC.</summary>
    /// <summary>Installateur parent, lancé depuis le dossier, qui attend ce processus : son exe reste jusqu'à sa sortie.</summary>
    internal int ParentPid;
    internal const string SetupRel = @"Setup\WinlestiaSetup.exe";
    bool Held(string rel) => ParentPid > 0 && rel.Equals(SetupRel, StringComparison.OrdinalIgnoreCase);
    internal bool Unattended { get; set; }

    Transaction Tx(string dir) => new(dir)
    {
        Deleting = n => _env.Fault?.Invoke("delete:" + n),
        Kept = KeptOld,
    };

    void LaunchCore(string dir)
    {
        var glass = Path.Combine(dir, "Glass-v5");
        _env.Sys.Start(Path.Combine(glass, "Winlestia.exe"), "--qt-shell --show", glass);
    }

    void KeptOld(string folder)
    {
        var bytes = new DirectoryInfo(folder)
            .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Sum(f => f.Length);
        Warn(string.Format(_env.Label("warn.kept"), folder, Math.Max(1, (long)Math.Ceiling(bytes / 1048576.0))));
    }

    void Note(string text) => _journal.Add($"{DateTime.Now:HH:mm:ss} {text}");
    void Warn(string text) { _warnings.Add(text); Note("warning: " + text); }
    InstallResult Result(InstallOutcome outcome, string code, string detail = "") =>
        new(outcome, code, Messages.Get(code), detail, _warnings.ToArray(), _journal.ToArray());

    static string Full(string dir) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
    static bool Same(string a, string b) => string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);
    static bool Under(string path, string root) =>
        (Full(path) + "\\").StartsWith(Full(root) + "\\", StringComparison.OrdinalIgnoreCase);

    string? RegString(string key, string name)
    {
        using var k = _env.Hkcu.OpenSubKey(key);
        return k?.GetValue(name) as string;
    }

    static bool HasShell(string dir) => File.Exists(Path.Combine(dir, @"Glass-v5\Winlestia.exe"))
        || File.Exists(Path.Combine(dir, @"Glass-v5\Panneaux.Glass.exe"));

    bool IsOurs(string dir)
    {
        if (HasShell(dir) || File.Exists(Path.Combine(dir, ManifestName))
            || File.Exists(Path.Combine(dir, "deploy-manifest.txt")) || File.Exists(Path.Combine(dir, LeftoverName))
            || new Transaction(dir).Exists || Directory.Exists(dir) && (Directory.GetDirectories(dir, Transaction.PurgePrefix + "*")
            .Concat(Directory.GetDirectories(dir, Transaction.AsidePrefix + "*")).Any())) return true;
        var registered = RegString(OwnKey, "InstallLocation") ?? RegString(InnoKey, "Inno Setup: App Path");
        return !string.IsNullOrWhiteSpace(registered) && Same(registered, dir) && Directory.Exists(Path.Combine(dir, "Glass-v5"));
    }

    static Version? Parse(string text)
    {
        var m = Regex.Match(text, @"^\d+(\.\d+){1,3}");
        return m.Success && Version.TryParse(m.Value, out var v)
            ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0)) : null;
    }

    DetectedInstall? DetectCore()
    {
        foreach (var (key, origin, value) in new[] { (OwnKey, InstallOrigin.Wpf, "InstallLocation"),
            (InnoKey, InstallOrigin.Inno, "Inno Setup: App Path"), (InnoKey, InstallOrigin.Inno, "InstallLocation") })
        {
            var dir = RegString(key, value)?.Trim('"');
            // Sans Winlestia.exe mais avec Glass-v5 : installation abîmée, à réparer au même endroit.
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(Path.Combine(dir, "Glass-v5")))
                return Describe(Full(dir), origin, RegString(key, "DisplayVersion"));
        }
        return HasShell(_env.DefaultDir) ? Describe(Full(_env.DefaultDir), InstallOrigin.DeployLocal, null) : null;
    }

    DetectedInstall Describe(string dir, InstallOrigin origin, string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            var exe = Path.Combine(dir, @"Glass-v5\Winlestia.exe");
            version = File.Exists(exe)
                ? System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion?.Split('+')[0] ?? "" : "";
        }
        var (have, mine) = (Parse(version), Parse(_env.Version));
        var relation = have == null || mine == null ? VersionRelation.Unknown
            : have < mine ? VersionRelation.Older : have > mine ? VersionRelation.Newer : VersionRelation.Same;
        return new DetectedInstall(version, dir, origin, relation);
    }

    FolderCheck ValidateFolderCore(string dir)
    {
        FolderCheck Bad(FolderProblem p, string fr, string en) => new(p,
            System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr" ? fr : en);
        if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathFullyQualified(dir) || dir.IndexOfAny(new[] { '"', ';', '%' }) >= 0)
            return Bad(FolderProblem.Invalid, "Chemin non valide.", "Invalid path.");
        string full;
        try { full = Full(dir); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        { return Bad(FolderProblem.Invalid, "Chemin non valide.", "Invalid path."); }
        if (!_env.Sys.IsLocalFixed(full))
            return Bad(FolderProblem.NotLocalFixed, "Choisissez un disque interne de ce PC.", "Choose an internal drive of this PC.");
        if (full.Length > 110) return Bad(FolderProblem.TooLong, "Chemin trop long.", "Path too long.");
        if (Path.GetDirectoryName(full) == null || Same(full, Path.GetPathRoot(full)!))
            return Bad(FolderProblem.TooShallow, "Choisissez un sous-dossier, pas la racine du disque.", "Choose a subfolder.");
        var shared = new[] { _env.LocalAppData, _env.Desktop, _env.StartMenuPrograms, _env.Temp, _env.DataDir,
            Path.Combine(_env.LocalAppData, "Programs") };
        if (_env.ForbiddenRoots.Any(r => r.Length > 0 && Under(full, r)) || Under(full, _env.DataDir)
            || shared.Concat(_env.PersonalFolders).Any(s => s.Length > 0 && Same(full, s)))
            return Bad(FolderProblem.ProtectedLocation, "Ce dossier est réservé.", "This folder is reserved.");
        if (File.Exists(full)) return Bad(FolderProblem.Invalid, "Un fichier porte ce nom.", "A file has this name.");
        try
        {
            if (Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any() && !IsOurs(full))
                return Bad(FolderProblem.NotEmpty, "Ce dossier contient d'autres fichiers. Choisissez un dossier vide.",
                    "This folder holds other files. Choose an empty folder.");
            var existing = full;
            while (!Directory.Exists(existing)) existing = Path.GetDirectoryName(existing)!;
            var probe = Path.Combine(existing, ".winlestia-probe-" + Guid.NewGuid().ToString("N"));
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { return Bad(FolderProblem.NotWritable, "Écriture impossible dans ce dossier.", "This folder is not writable."); }
        return new FolderCheck(FolderProblem.None, "");
    }

    internal const long TempNeeded = 100L * 1024 * 1024;

    DiskSpace DiskSpaceCore(string dir)
    {
        long required = 0;
        using (var payload = _env.Payload())
            if (payload != null)
                using (var zip = new ZipArchive(payload, ZipArchiveMode.Read))
                    required = zip.Entries.Sum(e => e.Length) + 100L * 1024 * 1024;
        // Dans %TEMP% : bibliothèques natives du fichier unique (environ 9 Mo) puis copie de désinstallation (environ 70 Mo).
        if (_env.Sys.FreeSpace(_env.Temp) is { } temp && temp < TempNeeded) return new DiskSpace(TempNeeded, temp);
        return new DiskSpace(required, _env.Sys.FreeSpace(dir));
    }

    static readonly string[] Steps = { "copy", "close", "backup", "config", "terminal", "shortcuts", "registry", "task", "stamp" };

    InstallResult Install(InstallOptions o, IProgress<InstallProgress>? progress, CancellationToken cancel, bool repair) =>
        Exclusive(() => InstallSteps(o, progress, cancel, repair));

    /// <summary>Un seul installateur à la fois ; ensuite, quoi qu'il arrive, relance ce qui tournait.</summary>
    InstallResult Exclusive(Func<InstallResult> work)
    {
        _journal.Clear();
        _warnings.Clear();
        _closed.Clear();
        using var mutex = new Mutex(false, _env.LockName);
        bool held;
        try { held = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { held = true; }
        if (!held) return Result(InstallOutcome.FailedRestored, "err.busy");
        try
        {
            var result = work();
            Resume(result);
            return result with { Warnings = _warnings.ToArray(), Journal = _journal.ToArray() };
        }
        finally { mutex.ReleaseMutex(); }
    }

    readonly List<string> _closed = new();
    bool _wasRunning, _wasStopped;
    string StopMark => Path.Combine(_env.DataDir, "arret-voulu");

    /// <summary>Ferme Winlestia dans ces dossiers. Null si tout est fermé.</summary>
    string? CloseForWork(string script, params string[] dirs)
    {
        _wasStopped = File.Exists(StopMark);
        _wasRunning = false;
        foreach (var dir in dirs)
        {
            _closed.Add(dir);
            _wasRunning |= _env.Sys.IsRunning(dir);
            var error = CloseApp(File.Exists(script) ? script : Path.Combine(dir, "Close-Winlestia.ps1"), dir);
            if (error != null) return error;
        }
        return null;
    }

    /// <summary>Rend à l'utilisateur l'état d'avant. Jamais --restore-taskbar ici : il retire Fichiers et pose un témoin
    /// qui désactive durablement le remplacement de l'Explorateur.</summary>
    void Resume(InstallResult result)
    {
        if (_closed.Count == 0) return;
        var broken = result.Outcome == InstallOutcome.FailedPartial;
        try
        {
            var exe = InClosed("Winlestia.exe", "Panneaux.Glass.exe");
            // Le témoin posé par la fermeture empêcherait le gardien de veiller ; un arrêt voulu antérieur reste.
            if (_wasRunning || !_wasStopped) File.Delete(StopMark);
            var running = _closed.Any(_env.Sys.IsRunning);
            if (_wasRunning && !running && exe != null)
                try
                {
                    _env.Sys.Start(exe, "--qt-shell", Path.GetDirectoryName(exe)!);
                    running = true;
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { Warn("restart: " + e.Message); }
            if (result.Ok) return;
            // Personne pour reprendre la barre : le secours natif la rend, sans toucher à Fichiers.
            var rescue = InClosed("RETABLIR_BARRE_WINDOWS.exe");
            if (_wasRunning && (broken || !running) && rescue != null) _env.Sys.Run(rescue, "", 20000);
            if (!_env.Sys.EnsureExplorer()) Warn("taskbar did not come back");
            // Fichiers abîmés ou absents : les dossiers reviennent à l'Explorateur.
            if (broken || InClosed("Winlestia.Files.exe") == null) RestoreFolders();
        }
        catch (Exception e) when (e is not PowerCutException) { Warn("restart: " + e.Message); }
    }

    string? InClosed(params string[] names) =>
        _closed.SelectMany(d => names.Select(n => Path.Combine(d, "Glass-v5", n))).FirstOrDefault(File.Exists);

    void RestoreFolders()
    {
        foreach (var dir in _closed)
        {
            var files = Path.Combine(dir, @"Glass-v5\Winlestia.Files.exe");
            var script = new[] { "", @".winlestia-tx\old", @".winlestia-tx\new" }
                .Select(at => Path.Combine(dir, at, "Restore-FolderHandler.ps1")).FirstOrDefault(File.Exists);
            if (script != null)
                _env.Sys.Run("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -Exe \"" + files + "\"", 30000);
        }
    }

    InstallResult InstallSteps(InstallOptions o, IProgress<InstallProgress>? progress, CancellationToken cancel, bool repair)
    {
        // Avant toute écriture. La désinstallation, elle, reste possible partout.
        if (!SystemSupported) return Result(InstallOutcome.FailedRestored, "err.os", $"{_env.OsVersion} {_env.OsArchitecture}");
        var previous = DetectCore();
        var dir = string.IsNullOrWhiteSpace(o.InstallDir) ? previous?.Path ?? _env.DefaultDir : o.InstallDir;
        var check = ValidateFolderCore(dir);
        if (!check.Ok) return Result(InstallOutcome.FailedRestored, "err.folder", check.Reason);
        dir = Full(dir);
        if (!HasPayload()) return Result(InstallOutcome.FailedRestored, "err.nopayload");
        Note($"{(repair ? "repair" : "install")} {_env.Version} -> {dir}");
        var tx = Tx(dir);
        var created = !Directory.Exists(dir);
        void Step(string key, double fraction, bool canCancel = false)
        {
            progress?.Report(new InstallProgress(key, fraction, canCancel));
            _env.Fault?.Invoke("step:" + key);
            if (canCancel) cancel.ThrowIfCancellationRequested();
        }
        var applying = false;
        var committed = false;
        try
        {
            Recover(tx);
            var space = DiskSpaceCore(dir);
            if (!space.Enough) return Result(InstallOutcome.FailedRestored, "err.space", $"{space.Required} > {space.Free}");
            Step("copy", 0, true);
            var files = Extract(tx, dir, progress, cancel);
            File.WriteAllLines(tx.New(ManifestName), _shipped);
            var add = files.Keys.Append(ManifestName).ToList();

            Step("close", 0.7, true);
            var apps = new[] { previous?.Path, dir }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(d => Directory.Exists(Path.Combine(d, "Glass-v5"))).ToArray();
            var error = CloseForWork(tx.New("Close-Winlestia.ps1"), apps);
            if (error != null) { Abandon(tx, created, dir); return Result(InstallOutcome.FailedRestored, "err.close", error); }

            Step("backup", 0.75, true);
            var legacy = ReadManifest(dir) == null;
            var retire = Obsolete(dir).Where(r => !files.ContainsKey(r))
                .Concat(add.Where(r => File.Exists(tx.Target(r)) || Directory.Exists(tx.Target(r))))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var locked = tx.FirstLocked(retire);
            if (locked != null) { Abandon(tx, created, dir); return Result(InstallOutcome.FailedRestored, "err.locked", locked); }
            applying = true;
            if (legacy && retire.Count > 0) tx.MarkLegacy();
            SetResume(dir);
            tx.Apply(retire, add, n =>
            {
                _env.Fault?.Invoke("swap:" + n);
                cancel.ThrowIfCancellationRequested();
            });
            Verify(dir, files);
            cancel.ThrowIfCancellationRequested();
            // Dernier point d'annulation passé : l'interface retire son bouton avant la validation.
            progress?.Report(new InstallProgress("backup", 0.8, false));
            tx.Commit();
            committed = true;
            applying = false;
            ClearResume();
            Purge(tx, legacy);
        }
        catch (Exception e) when (e is not PowerCutException)
        {
            Note(e.ToString());
            var cancelled = e is OperationCanceledException;
            try
            {
                if (committed) Warn(e.Message);
                else
                {
                    Abandon(tx, created, dir);
                    return cancelled ? Result(InstallOutcome.Cancelled, "cancelled")
                        : Result(InstallOutcome.FailedRestored, "err.failed", e.Message);
                }
            }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException)
            {
                Note("rollback failed: " + again);
                return Result(InstallOutcome.FailedPartial, "err.partial", applying ? again.Message : e.Message);
            }
        }

        // Les fichiers sont en place : la suite ne fait plus qu'avertir.
        void Try(string key, double fraction, Action action)
        {
            try { Step(key, fraction); action(); }
            catch (Exception e) when (e is not PowerCutException) { Warn(key + ": " + e.Message); }
        }
        Try("config", 0.85, () => ApplySettings(dir, o));
        Try("terminal", 0.88, () => ApplyTerminal(dir, o.IntegrateTerminal));
        Try("shortcuts", 0.92, () => ApplyShortcuts(dir, o));
        Try("registry", 0.94, () => ApplyRegistry(dir, o, previous));
        Try("task", 0.96, () => ApplyStartup(dir, o.StartWithWindows));
        Try("stamp", 0.98, () => Stamp(dir));
        if (previous != null && !Same(previous.Path, dir)) Try("files", 0.99, () => RemoveProgram(previous.Path));
        progress?.Report(new InstallProgress("stamp", 1, false));
        return Result(InstallOutcome.Succeeded, "ok");
    }

    void Abandon(Transaction tx, bool created, string dir)
    {
        if (!tx.Committed) tx.Rollback();
        ClearResume();
        if (created) Transaction.RemoveIfEmpty(dir);
    }

    const string RunOnceKey = @"Software\Microsoft\Windows\CurrentVersion\RunOnce", ResumeValue = "!WinlestiaSetupResume";

    // Coupure pendant l'échange : l'installateur reprend à l'ouverture de session. S'il a disparu, Windows ne dit rien.
    void SetResume(string dir)
    {
        var command = "\"" + _env.SelfExe + "\" --resume --silent /D=" + dir;
        if (command.Length > 260) { Note("resume entry skipped: command too long"); return; }
        try
        {
            using var key = _env.Hkcu.CreateSubKey(RunOnceKey);
            key.SetValue(ResumeValue, command);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Warn("resume entry: " + e.Message); }
    }

    void ClearResume()
    {
        try
        {
            using var key = _env.Hkcu.OpenSubKey(RunOnceKey, true);
            key?.DeleteValue(ResumeValue, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Note("resume entry: " + e.Message); }
    }

    internal Task<InstallResult> ResumeAsync(string dir) => Task.Run(() => Exclusive(() => ResumeSteps(dir)));

    InstallResult ResumeSteps(string dir)
    {
        var tx = Tx(dir);
        if (tx.Exists)
        {
            var script = new[] { tx.New("Close-Winlestia.ps1"), tx.Old("Close-Winlestia.ps1") }.FirstOrDefault(File.Exists);
            var error = CloseForWork(script ?? Path.Combine(dir, "Close-Winlestia.ps1"), dir);
            if (error != null) return Result(InstallOutcome.FailedPartial, "err.close", error);
        }
        try { Recover(tx); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { return Result(InstallOutcome.FailedPartial, "err.partial", e.Message); }
        ClearResume();
        return Result(InstallOutcome.Succeeded, "ok");
    }

    void Recover(Transaction tx)
    {
        tx.Sweep();
        if (!tx.Exists) return;
        Note("interrupted operation found: " + (tx.Committed ? "finishing" : "restoring"));
        // Sans plan : désinstallation coupée pendant qu'elle rassemblait les anciens fichiers.
        if (tx.Committed || tx.Legacy && !tx.Planned) Purge(tx, tx.Legacy); else tx.Rollback();
        ClearResume();
    }

    // Installation sans manifeste : les anciens fichiers vont à la Corbeille, au cas où l'un d'eux serait à l'utilisateur.
    void Purge(Transaction tx, bool recycle)
    {
        if (recycle && Directory.Exists(tx.OldRoot)) _env.Sys.Recycle(tx.OldRoot);
        // Ce qui n'a pas été recyclé est mis de côté par Discard, jamais effacé.
        tx.Discard(oldIsOurs: !recycle);
    }

    /// <summary>Extrait à côté. Rend chemin relatif -> taille.</summary>
    Dictionary<string, long> Extract(Transaction tx, string dir, IProgress<InstallProgress>? progress, CancellationToken cancel)
    {
        tx.Discard();
        var files = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        using var payload = _env.Payload()!;
        using var zip = new ZipArchive(payload, ZipArchiveMode.Read);
        var total = Math.Max(1, zip.Entries.Sum(e => e.Length));
        long done = 0;
        var shell = false;
        var known = ReadHashes(dir);
        var legacy = ReadManifest(dir) == null;
        _shipped.Clear();
        foreach (var entry in zip.Entries)
        {
            cancel.ThrowIfCancellationRequested();
            var rel = entry.FullName.Replace('/', '\\');
            if (rel.EndsWith('\\')) continue;
            var target = Path.GetFullPath(Path.Combine(dir, rel));
            if (!Under(target, dir) || rel.StartsWith(Transaction.FolderName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("unsafe entry: " + entry.FullName);
            shell |= rel.Equals(@"Glass-v5\Winlestia.exe", StringComparison.OrdinalIgnoreCase);
            done += entry.Length;
            if (Transaction.IsProtected(rel))
            {
                string shipped;
                using (var input = entry.Open()) shipped = Convert.ToHexString(SHA256.HashData(input));
                _shipped.Add(rel + "\t" + shipped);
                // Remplacé seulement s'il est resté tel que livré (ou fond d'écran d'une installation sans manifeste,
                // dont l'ancienne version part alors à la Corbeille).
                if (File.Exists(target) && !Intact(target, known.GetValueOrDefault(rel))
                    && !(legacy && rel.StartsWith(@"wallpapers\", StringComparison.OrdinalIgnoreCase))) continue;
            }
            else _shipped.Add(rel);
            _env.Fault?.Invoke("extract:" + rel);
            var to = tx.New(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            using (var input = entry.Open())
            using (var output = new FileStream(to, FileMode.Create))
            {
                input.CopyTo(output);
                output.Flush(true);
                if (output.Length != entry.Length) throw new InvalidDataException("truncated: " + rel);
            }
            files[rel] = entry.Length;
            progress?.Report(new InstallProgress("copy", 0.7 * done / total, true));
        }
        if (!shell) throw new InvalidDataException("payload without Glass-v5\\Winlestia.exe");
        const string setup = @"Setup\WinlestiaSetup.exe";
        if (!files.ContainsKey(setup))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(tx.New(setup))!);
            File.Copy(_env.SelfExe, tx.New(setup), true);
            files[setup] = new FileInfo(tx.New(setup)).Length;
            _shipped.Add(setup);
        }
        return files;
    }

    readonly List<string> _shipped = new();

    static bool Intact(string path, string? hash)
    {
        if (hash == null) return false;
        using var f = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(f)) == hash;
    }

    /// <summary>Empreintes à la livraison des fichiers « protégés » (lignes « chemin, tabulation, SHA-256 »).</summary>
    static Dictionary<string, string> ReadHashes(string dir)
    {
        var path = Path.Combine(dir, ManifestName);
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(path))
            foreach (var parts in File.ReadAllLines(path).Select(l => l.Split('\t')).Where(p => p.Length == 2))
                hashes[parts[0].Trim()] = parts[1].Trim();
        return hashes;
    }

    static List<string>? ReadManifest(string dir)
    {
        var path = new[] { ManifestName, "deploy-manifest.txt" }.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists);
        if (path == null) return null;
        return File.ReadAllLines(path).Select(l => l.Split('\t')[0].Trim().Replace('/', '\\'))
            .Where(l => l.Length > 0 && !l.StartsWith('#') && !Path.IsPathRooted(l) && !l.Split('\\').Contains("..")).ToList();
    }

    static IEnumerable<string> Walk(string dir, string sub)
    {
        var root = Path.Combine(dir, sub);
        if (!Directory.Exists(root) || Transaction.ThroughLink(dir, sub)) return Array.Empty<string>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return Directory.EnumerateFiles(root, "*", options).Select(f => Path.GetRelativePath(dir, f));
    }

    /// <summary>Fichiers de programme en place : ceux du manifeste, sinon le contenu des dossiers gérés.</summary>
    static List<string> Obsolete(string dir)
    {
        if (!Directory.Exists(dir)) return new();
        var manifest = ReadManifest(dir);
        var found = manifest ?? ManagedDirs.SelectMany(d => Walk(dir, d)).ToList();
        found = found.Concat(ManagedDirs.SelectMany(d => Walk(dir, d)).Where(r => r.Contains(@"\__pycache__\")))
            .Concat(new[] { "unins000.exe", "unins000.dat", "deploy-manifest.txt" }).ToList();
        var hashes = ReadHashes(dir);
        return found.Where(r => File.Exists(Path.Combine(dir, r)) && !Transaction.ThroughLink(dir, r)
                && (!Transaction.IsProtected(r) || Intact(Path.Combine(dir, r), hashes.GetValueOrDefault(r))))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    void Verify(string dir, Dictionary<string, long> files)
    {
        _env.Fault?.Invoke("verify");
        foreach (var (rel, length) in files)
        {
            var info = new FileInfo(Path.Combine(dir, rel));
            if (!info.Exists || info.Length != length) throw new InvalidDataException("verification failed: " + rel);
        }
    }

    /// <summary>Null si fermé. Le script est celui du paquet ; son code de sortie compte.</summary>
    string? CloseApp(string script, string dir)
    {
        if (!File.Exists(script)) return null;
        var (code, output) = _env.Sys.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + script
            + "\" -AppRoot \"" + dir + "\" -ExcludePid " + Environment.ProcessId
            + (ParentPid > 0 ? " -ExcludeParent " + ParentPid : ""), 60000);
        Note("Close-Winlestia: " + code + " " + output);
        return code == 0 ? null : output;
    }
}
