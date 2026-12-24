// language: C# 12, file: WindowsClockElevated.cs, target: Windows 11 / .NET 8, commandes élevées du réglage de l'heure
// Seul le powershell.exe de Windows est élevé, jamais notre binaire (son dossier est modifiable sans droits). La commande est
// fixe : n'y entrent que des nombres, des booléens et une liste fermée. Aucune applet (un module du profil ne peut pas s'y glisser),
// ni guillemet double (la commande est elle-même entre guillemets).
using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PanneauxGlass;

internal static class WindowsClockElevated
{
    const string ParametersKey = @"SYSTEM\CurrentControlSet\Services\W32Time\Parameters";
    const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\W32Time";

    // Environment.SystemDirectory = GetSystemDirectory : ni PATH ni SystemRoot.
    internal static string PowerShellPath => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

    const string OpenParameters = "$p=[Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('" + ParametersKey + "',$true);";
    const string Update = "$null=& $w /config /update;";

    static string Command(int failure, string body) =>
        "-NoProfile -NonInteractive -Command \"$ErrorActionPreference='Stop';$env:PSModulePath=$PSHOME+'\\Modules';$x=" + failure
        + ";try{$s=[Environment]::SystemDirectory;$w=$s+'\\w32tm.exe';" + body + "}catch{};exit $x\"";

    // Heure UTC voulue à l'instant « stamp » (Stopwatch) : le temps passé depuis, invite UAC comprise, est ajouté.
    internal static string SetTime(long targetTicks, long stamp, bool disableAuto)
    {
        if (!WindowsClockRules.InRange(targetTicks))
            throw new ArgumentOutOfRangeException(nameof(targetTicks));
        ArgumentOutOfRangeException.ThrowIfNegative(stamp);
        // SetSystemTime déclaré en mémoire : Add-Type compilerait dans %TEMP%, modifiable sans droits.
        string body = "$t=[AppDomain]::CurrentDomain.DefineDynamicAssembly([Reflection.AssemblyName]::new('c'),"
            + "[Reflection.Emit.AssemblyBuilderAccess]::Run).DefineDynamicModule('c').DefineType('c');"
            + "$t.DefinePInvokeMethod('SetSystemTime',$s+'\\kernel32.dll','Public,Static,PinvokeImpl','Standard',[bool],"
            + "[Type[]]@([Int16[]]),'Winapi','Auto').SetImplementationFlags('PreserveSig');$k=$t.CreateType();";
        // Heure automatique active : Windows annulerait le réglage, on la coupe d'abord.
        if (disableAuto)
            body += "$x=" + WindowsClockRules.AutoOffFailed + ";" + OpenParameters + "$v=$p.GetValue('Type');$p.SetValue('Type','NoSync');"
                + Update + "$x=" + WindowsClockRules.SetTimeFailed + ";";
        body += FormattableString.Invariant($"$e=([Diagnostics.Stopwatch]::GetTimestamp()-{stamp})/[Diagnostics.Stopwatch]::Frequency;")
            + FormattableString.Invariant($"if($e -lt 0 -or $e -gt {WindowsClockRules.MaxElapsedSeconds}){{$x={WindowsClockRules.Stale}}}")
            + FormattableString.Invariant($"else{{$d=[DateTime]::new({targetTicks}).AddSeconds($e);")
            + FormattableString.Invariant($"if($d.Year -le {WindowsClockRules.MaxYear} -and $k::SetSystemTime([Int16[]]@(")
            + "$d.Year,$d.Month,0,$d.Day,$d.Hour,$d.Minute,$d.Second,$d.Millisecond))){exit 0}};";
        if (disableAuto)
            body += "if($v){$p.SetValue('Type',$v);" + Update + "}";
        return Command(WindowsClockRules.SetTimeFailed, body);
    }

    // writeNtp : le type est absent ou NoSync ; restore : démarrage à rétablir en cas d'échec (liste fermée).
    internal static string SetAuto(bool on, bool writeNtp, string? restore)
    {
        if (restore is not (null or "auto" or "delayed-auto" or "demand" or "disabled"))
            throw new ArgumentOutOfRangeException(nameof(restore));
        if (!on) // la prise en compte échoue sans gravité si le service est arrêté
            return Command(WindowsClockRules.RegistryFailed, OpenParameters + "$p.SetValue('Type','NoSync');$x=0;" + Update);
        string body = OpenParameters + "$v=$p.GetValue('Type');" + (writeNtp ? "$p.SetValue('Type','NTP');" : "")
            + "$c=$s+'\\sc.exe';$null=& $c config w32time start= demand;$ok=$LASTEXITCODE -eq 0;"
            // 1056 : déjà démarré.
            + "if($ok){$null=& $c start w32time;$ok=$LASTEXITCODE -eq 0 -or $LASTEXITCODE -eq 1056};"
            + "if(-not $ok){" + (writeNtp ? "if($v){$p.SetValue('Type',$v)}else{$p.SetValue('Type','NoSync')};" : "")
            + (restore != null ? "$null=& $c config w32time start= " + restore + ";" : "")
            + "$x=" + WindowsClockRules.ServiceFailed + "}"
            // La synchro immédiate peut échouer (hors ligne) sans défaire l'interrupteur.
            + "else{for($i=0;$i -lt 10;$i++){" + Update + "if($LASTEXITCODE -eq 0){break};[Threading.Thread]::Sleep(500)};"
            + "$null=& $w /resync;$x=0}";
        return Command(WindowsClockRules.RegistryFailed, body);
    }

    // Lecture seule, sans élévation.
    internal static ClockState Read()
    {
        using var service = Registry.LocalMachine.OpenSubKey(ServiceKey);
        using var parameters = Registry.LocalMachine.OpenSubKey(ParametersKey);
        string? type = parameters?.GetValue("Type") as string;
        int? start = service?.GetValue("Start") as int?;
        return new ClockState(WindowsClockRules.IsAuto(type, start), start, service?.GetValue("DelayedAutostart") is 1, type);
    }

    // WM_TIMECHANGE à toutes les fenêtres, sans attendre leur réponse.
    internal static void Broadcast() => SendNotifyMessage((IntPtr)0xFFFF, 0x001E, IntPtr.Zero, IntPtr.Zero);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SendNotifyMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
