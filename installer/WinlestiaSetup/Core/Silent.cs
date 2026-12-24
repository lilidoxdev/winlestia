// Point d'entrée avant toute fenêtre : mode silencieux et refus clair d'un exécutable sans contenu.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace WinlestiaSetup;

/// <summary>Codes de sortie du mode silencieux.</summary>
static class ExitCodes
{
    public const int Ok = 0, FailedRestored = 1, Cancelled = 2, FailedPartial = 3, BadArguments = 4, DiskSpace = 5,
        Downgrade = 6, NoPayload = 7,
        Busy = 8, Warnings = 9, UnsupportedSystem = 10;
}

sealed record SilentArgs(bool Silent, bool Uninstall, bool Repair, bool RemoveData, bool AllowDowngrade, bool Relocated,
    bool Demo, string? Dir, bool Valid)
{
    /// <summary>Reprise d'une opération coupée (entrée RunOnce).</summary>
    public bool Resume { get; init; }
    /// <summary>Copie de désinstallation : processus parent qui l'attend.</summary>
    public int ParentPid { get; init; }

    /// <summary>/S ou --silent ; /D=dossier en dernier argument (espaces permis) ; --uninstall ; --repair ;
    /// --remove-data ; --allow-downgrade.</summary>
    public static SilentArgs Parse(string[] args)
    {
        var a = new SilentArgs(false, false, false, false, false, false, false, null, true);
        for (var i = 0; i < args.Length; i++)
        {
            var x = args[i];
            if (x.Equals("--parent", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
                && int.TryParse(args[i + 1], out var pid)) { a = a with { ParentPid = pid }; i++; continue; }
            if (x.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))
                return a with { Dir = string.Join(" ", args.Skip(i)).Substring(3).Trim('"') };
            a = x.ToLowerInvariant() switch
            {
                "/s" or "--silent" => a with { Silent = true },
                "--uninstall" => a with { Uninstall = true },
                "--repair" => a with { Repair = true },
                "--remove-data" => a with { RemoveData = true },
                "--keep-data" => a with { RemoveData = false },
                "--allow-downgrade" => a with { AllowDowngrade = true },
                "--relocated" => a with { Relocated = true },
                "--resume" => a with { Resume = true },
                "--demo" or "--dry-run" or "--screenshots" => a with { Demo = true },
                "--no-motion" or "--from-shell" => a,
                _ => a with { Valid = false },
            };
        }
        return a;
    }
}

static class SetupEntry
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int MessageBox(IntPtr window, string text, string caption, uint type);

    /// <summary>Code de sortie si tout est traité ici, sinon null : l'interface s'ouvre.</summary>
    public static int? Handle(string[] args)
    {
        var a = SilentArgs.Parse(args);
        var env = SystemEnv.Real();
        var engine = new InstallEngine(env);
        if (a.Silent) return Run(engine, env, a);
        if (a.Uninstall || a.Demo || args.Contains("--screenshots") || engine.HasPayload()) return null;
        MessageBox(IntPtr.Zero, Messages.Get("err.nopayload"), "Winlestia", 0x10);
        return ExitCodes.NoPayload;
    }

    public static int Run(InstallEngine engine, SystemEnv env, SilentArgs a)
    {
        if (!a.Valid) return ExitCodes.BadArguments;
        var found = engine.Detect();
        var o = engine.ReadOptions();
        if (a.Dir != null) o.InstallDir = a.Dir;
        o.RemoveData = a.RemoveData;
        engine.Unattended = true;
        engine.ParentPid = a.ParentPid;
        InstallResult result;
        if (a.Resume) result = engine.ResumeAsync(o.InstallDir).GetAwaiter().GetResult();
        else if (a.Uninstall)
        {
            // Le désinstalleur ne s'exécute pas depuis le dossier qu'il vide : copie dans %TEMP% puis relance.
            if (!a.Relocated && found != null && (Path.GetFullPath(env.SelfExe) + "\\")
                .StartsWith(o.InstallDir + "\\", StringComparison.OrdinalIgnoreCase))
            {
                var tmp = Path.Combine(env.Temp, "WinlestiaSetup-" + Guid.NewGuid().ToString("N")[..8]);
                if (env.Sys.FreeSpace(env.Temp) is { } free && free < new FileInfo(env.SelfExe).Length + (20L << 20))
                    return ExitCodes.DiskSpace;
                Directory.CreateDirectory(tmp);
                var copy = Path.Combine(tmp, "WinlestiaSetup.exe");
                File.Copy(env.SelfExe, copy);
                var rest = new List<string> { "--uninstall", "--silent", "--relocated", "--parent",
                    Environment.ProcessId.ToString() };
                if (a.RemoveData) rest.Add("--remove-data");
                if (a.Dir != null) rest.Add("/D=" + o.InstallDir);
                // Attendue : l'appelant reçoit le vrai résultat.
                return env.Sys.RunWait(copy, string.Join(" ", rest), tmp);
            }
            result = engine.UninstallAsync(o, null, CancellationToken.None).GetAwaiter().GetResult();
            // Copie relancée depuis %TEMP% : elle se supprime après sa propre sortie.
            var own = Path.GetDirectoryName(env.SelfExe)!;
            if (a.Relocated && Path.GetFileName(own).StartsWith("WinlestiaSetup-", StringComparison.Ordinal))
            {
                // L'exe du parent, encore ouvert, part après sa sortie ; rmdir sans /s ne retire que des dossiers vides.
                var last = a.ParentPid > 0 && result.Ok
                    ? $"del /f /q \"{Path.Combine(o.InstallDir, InstallEngine.SetupRel)}\" & "
                        + $"rmdir \"{Path.Combine(o.InstallDir, "Setup")}\" & rmdir \"{o.InstallDir}\" & "
                    : "";
                env.Sys.Start(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    "/c ping.exe -n 4 127.0.0.1 >nul & " + last + "rmdir /s /q \"" + own + "\"", env.Temp);
            }
        }
        else
        {
            if (!engine.HasPayload()) return ExitCodes.NoPayload;
            if (!a.AllowDowngrade && found?.Relation == VersionRelation.Newer) return ExitCodes.Downgrade;
            result = (a.Repair ? engine.RepairAsync(o, null, CancellationToken.None)
                : engine.InstallAsync(o, null, CancellationToken.None)).GetAwaiter().GetResult();
        }
        var log = Path.Combine(env.Temp, "WinlestiaSetup-silent.log");
        try { File.WriteAllLines(log, result.Journal.Append(result.Code + " " + result.Detail)); }
        catch (IOException) { }
        return result.Code switch
        {
            "ok" => result.Warnings.Count > 0 ? ExitCodes.Warnings : ExitCodes.Ok,
            "cancelled" => ExitCodes.Cancelled,
            "err.folder" or "err.notours" => ExitCodes.BadArguments,
            "err.space" => ExitCodes.DiskSpace,
            "err.busy" => ExitCodes.Busy,
            "err.os" => ExitCodes.UnsupportedSystem,
            "err.nopayload" => ExitCodes.NoPayload,
            _ => result.Outcome == InstallOutcome.FailedPartial ? ExitCodes.FailedPartial : ExitCodes.FailedRestored,
        };
    }
}
