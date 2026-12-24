// C#12 / Réglage de l'heure : seules les règles pures sont testées, l'horloge et les services de Windows ne sont jamais touchés.
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using PanneauxGlass;
namespace Winlestia.Tests;

public class WindowsClockTests
{
    static readonly long Noon = new DateTime(2026, 6, 15, 12, 0, 0).Ticks;

    static TimeZoneInfo Paris() => TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");

    const string Head = "-NoProfile -NonInteractive -Command \"$ErrorActionPreference='Stop';$env:PSModulePath=$PSHOME+'\\Modules';";
    const string Parameters = @"$p=[Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet"
        + @"\Services\W32Time\Parameters',$true);";

    [Fact]
    public void ElevatesOnlyWindowsPowerShellWithFixedCommands()
    {
        Assert.Equal(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            WindowsClockElevated.PowerShellPath);
        Assert.Equal(Head + @"$x=7;try{$s=[Environment]::SystemDirectory;$w=$s+'\w32tm.exe';" + Parameters
            + "$p.SetValue('Type','NoSync');$x=0;$null=& $w /config /update;}catch{};exit $x\"",
            WindowsClockElevated.SetAuto(false, false, null));
        string time = WindowsClockElevated.SetTime(Noon, 42, false);
        Assert.Contains("GetTimestamp()-42)", time);
        Assert.Contains("$e -gt 3600){$x=3}else{$d=[DateTime]::new(" + Noon + ").AddSeconds($e);", time);
        Assert.DoesNotContain("SetValue", time);
        Assert.Contains("$p.SetValue('Type','NoSync')", WindowsClockElevated.SetTime(Noon, 42, true));
        Assert.Contains("start= delayed-auto;", WindowsClockElevated.SetAuto(true, true, "delayed-auto"));
        foreach (string command in new[] { time, WindowsClockElevated.SetTime(Noon, long.MaxValue, true),
            WindowsClockElevated.SetAuto(true, true, "delayed-auto") })
        {
            Assert.StartsWith(Head, command);
            Assert.Equal(2, command.Split('"').Length - 1);
            Assert.DoesNotContain("-Enc", command);
            Assert.DoesNotContain("Bypass", command);
            // Limite de ShellExecute pour les paramètres.
            Assert.True(command.Length < 2048, command.Length.ToString());
        }
    }

    [Theory]
    [InlineData("demand; calc")]
    [InlineData("auto\"")]
    [InlineData("AUTO")]
    public void RejectsValuesOutsideTheClosedList(string restore) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowsClockElevated.SetAuto(true, true, restore));

    [Fact]
    public void RejectsOutOfRangeNumbers()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowsClockElevated.SetTime(1, 0, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowsClockElevated.SetTime(long.MaxValue, 0, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowsClockElevated.SetTime(Noon, -1, false));
    }

    [Theory]
    [InlineData("""{"year":1999,"month":1,"day":1,"hour":0,"minute":0,"second":0,"keepOffset":true}""")]
    [InlineData("""{"year":"2027; calc","month":1,"day":1,"hour":0,"minute":0,"second":0,"keepOffset":true}""")]
    [InlineData("""{"year":2027,"month":1,"day":1,"hour":0.5,"minute":0,"second":0,"keepOffset":true}""")]
    [InlineData("""{"year":2027,"month":1,"day":1,"hour":0,"minute":0,"second":0,"keepOffset":"true"}""")]
    [InlineData("{}")]
    public void RefusesInvalidRequests(string json) => Assert.Null(WindowsClockRules.Request(JsonDocument.Parse(json).RootElement));

    // Lanceur factice : rien n'est élevé, l'horloge n'est jamais touchée.
    static (int Code, string Result, int Launches) Run(Action<WindowsClockService> ask, int? exit = 0, bool auto = false,
        bool declined = false, Func<DateTime>? utcNow = null)
    {
        using var done = new ManualResetEventSlim();
        int launches = 0;
        WindowsClockService service = null!;
        service = new WindowsClockService(() => { if (Json(service).GetProperty("seq").GetInt32() > 0) done.Set(); },
            (file, _, _) =>
            {
                Assert.Equal(WindowsClockElevated.PowerShellPath, file);
                launches++;
                return declined ? throw new System.ComponentModel.Win32Exception(1223) : exit;
            },
            () => new ClockState(auto, 3, false, auto ? "NTP" : "NoSync"), utcNow);
        ask(service);
        Assert.True(done.Wait(10_000));
        var state = Json(service);
        return (state.GetProperty("code").GetInt32(), state.GetProperty("result").GetString()!, launches);
    }

    static JsonElement Json(WindowsClockService service) => JsonSerializer.SerializeToElement(service.Snapshot());

    [Fact]
    public void AnswersEveryRequest()
    {
        Assert.Equal((2, "failed", 0), Run(s => s.Refuse()));
        Assert.Equal((2, "failed", 0), Run(s => s.Set(new DateTime(1990, 1, 1), false)));
        Assert.Equal((0, "ok", 0), Run(s => s.SetAuto(true), auto: true));
        Assert.Equal((1223, "declined", 1), Run(s => s.SetAuto(true), declined: true));
        Assert.Equal((8, "failed", 1), Run(s => s.SetAuto(true), exit: 8));
        Assert.Equal((-1, "failed", 1), Run(s => s.SetAuto(true), exit: null));
        // Code 0 mais état inchangé à la relecture.
        Assert.Equal((9, "failed", 1), Run(s => s.SetAuto(true)));
        var local = new DateTime(2027, 6, 15, 12, 0, 0);
        var utc = TimeZoneInfo.ConvertTimeToUtc(local);
        Assert.Equal((0, "ok", 1), Run(s => s.Set(local, false), utcNow: () => utc));
        Assert.Equal((9, "failed", 1), Run(s => s.Set(local, false), utcNow: () => utc.AddHours(1)));
    }

    // Attente expirée : « inconnu » tout de suite, puis une relecture à la fin réelle du processus.
    [Fact]
    public void LateElevationIsUnknownThenReread()
    {
        var ended = new System.Threading.Tasks.TaskCompletionSource<int?>();
        var on = false;
        using var signal = new SemaphoreSlim(0);
        var service = new WindowsClockService(() => signal.Release(), (_, _, _) => throw new ElevationPendingException(ended.Task),
            () => new ClockState(on, 3, false, "NTP"));
        string Result() => JsonSerializer.SerializeToElement(service.Snapshot()).GetProperty("result").GetString()!;
        service.SetAuto(true);
        Assert.True(signal.Wait(5000) && signal.Wait(5000));
        Assert.Equal("unknown", Result());
        on = true;
        ended.SetResult(0);
        Assert.True(signal.Wait(5000));
        Assert.Equal("ok", Result());
    }

    [Fact]
    public void YearsAreBounded()
    {
        Assert.True(WindowsClockRules.InRange(new DateTime(2000, 1, 1).Ticks));
        Assert.True(WindowsClockRules.InRange(new DateTime(2099, 12, 31, 23, 59, 59).Ticks));
        Assert.False(WindowsClockRules.InRange(new DateTime(1999, 12, 31).Ticks));
        Assert.False(WindowsClockRules.InRange(new DateTime(2100, 1, 1).Ticks));
        Assert.Null(WindowsClockRules.LocalDate(2100, 1, 1, 0, 0, 0));
        Assert.Null(WindowsClockRules.LocalDate(2027, 2, 29, 0, 0, 0));
        Assert.Null(WindowsClockRules.LocalDate(2027, 1, 1, 24, 0, 0));
        Assert.Equal(new DateTime(2028, 2, 29, 23, 59, 59), WindowsClockRules.LocalDate(2028, 2, 29, 23, 59, 59));
    }

    [Fact]
    public void ConvertsLocalTimeAcrossDaylightSaving()
    {
        var zone = Paris();
        DateTime Utc(int month, int day, int hour, int minute) =>
            WindowsClockRules.ToUtc(new DateTime(2026, month, day, hour, minute, 0), zone);
        Assert.Equal(new DateTime(2026, 6, 15, 10, 0, 0), Utc(6, 15, 12, 0));
        Assert.Equal(new DateTime(2026, 1, 15, 11, 0, 0), Utc(1, 15, 12, 0));
        // 29 mars : 02:30 n'existe pas, avancée à 03:30 (01:30 UTC).
        Assert.Equal(new DateTime(2026, 3, 29, 1, 30, 0), Utc(3, 29, 2, 30));
        // 25 octobre : 02:30 existe deux fois, la première (heure d'été) est retenue.
        Assert.Equal(new DateTime(2026, 10, 25, 0, 30, 0), Utc(10, 25, 2, 30));
        Assert.Equal(DateTimeKind.Utc, Utc(10, 25, 2, 30).Kind);
    }

    [Fact]
    public void KeepsTheCurrentOffsetForAnAmbiguousUntouchedTime()
    {
        var zone = Paris();
        var twice = new DateTime(2026, 10, 25, 2, 30, 0);
        Assert.Equal(new DateTime(2026, 10, 25, 1, 30, 0), WindowsClockRules.ToUtc(twice, zone, TimeSpan.FromHours(1)));
        Assert.Equal(new DateTime(2026, 10, 25, 0, 30, 0), WindowsClockRules.ToUtc(twice, zone, TimeSpan.FromHours(2)));
        // Hors heure double, le décalage en cours ne compte pas.
        Assert.Equal(new DateTime(2026, 6, 15, 10, 0, 0), WindowsClockRules.ToUtc(new DateTime(2026, 6, 15, 12, 0, 0),
            zone, TimeSpan.FromHours(1)));
    }

    [Theory]
    [InlineData(null, "NTP")]
    [InlineData("NoSync", "NTP")]
    [InlineData("nosync", "NTP")]
    [InlineData("NTP", null)]
    [InlineData("NT5DS", null)]
    [InlineData("AllSync", null)]
    public void WritesNtpOnlyWhenSyncIsOff(string? current, string? written) =>
        Assert.Equal(written, WindowsClockRules.TypeToWrite(current));

    [Theory]
    [InlineData(2, false, "auto")]
    [InlineData(2, true, "delayed-auto")]
    [InlineData(3, false, "demand")]
    [InlineData(4, false, "disabled")]
    [InlineData(null, false, null)]
    public void RestoresThePreviousStartType(int? start, bool delayed, string? argument) =>
        Assert.Equal(argument, WindowsClockRules.StartArgument(start, delayed));

    [Theory]
    [InlineData("NTP", 3, true)]
    [InlineData("NT5DS", 2, true)]
    [InlineData("NoSync", 3, false)]
    [InlineData("nosync", 2, false)]
    [InlineData("NTP", 4, false)]
    [InlineData("NTP", null, false)]
    public void DetectsAutomaticTime(string? type, int? start, bool expected) =>
        Assert.Equal(expected, WindowsClockRules.IsAuto(type, start));

    [Theory]
    [InlineData(0, "ok")]
    [InlineData(1223, "declined")]
    [InlineData(5, "failed")]
    [InlineData(-1, "failed")]
    [InlineData(258, "unknown")]
    public void MapsExitCodes(int code, string result) => Assert.Equal(result, WindowsClockRules.ResultFor(code));
}
