// C#12 / DockRules : clé d'épingle exécutable + arguments, clic gauche (réduire / cycler), repli par nom, AUMID, filtre et échéance
// d'événements.
using System;
using System.Collections.Generic;
using PanneauxGlass;
namespace Winlestia.Tests;
public class DockRulesTests
{
    [Theory]
    [InlineData(@"C:\Windows\explorer.exe", false)]
    [InlineData(@"C:\Windows\System32\svchost.exe", false)]
    [InlineData(@"C:\Windows\System32\SecurityHealthSystray.exe", false)]
    [InlineData(@"C:\x\Panneaux.Glass.exe", false)]
    [InlineData(@"C:\Python311\pythonw.exe", false)]
    [InlineData(@"C:\x\winlestia-watchdog.exe", false)]
    [InlineData(@"C:\Apps\Discord.exe", true)]
    [InlineData("", false)]
    public void TrayKillRefusesSystemAndOwnProcesses(string exe, bool expected)
        => Assert.Equal(expected, DockRules.TrayKillAllowed(exe, 500, new HashSet<int> { 1, 2 }, true, true));
    [Fact]
    public void TrayKillRefusesShellPidOtherSessionAndUnopenable()
    {
        var shell = new HashSet<int> { 500 };
        Assert.False(DockRules.TrayKillAllowed(@"C:\Apps\a.exe", 500, shell, true, true));
        Assert.False(DockRules.TrayKillAllowed(@"C:\Apps\a.exe", 501, shell, false, true));
        Assert.False(DockRules.TrayKillAllowed(@"C:\Apps\a.exe", 501, shell, true, false));
        Assert.True(DockRules.TrayKillAllowed(@"C:\Apps\a.exe", 501, shell, true, true));
    }
    [Fact]
    public void PinKeyDistinguishesArguments()
    {
        Assert.Equal(@"C:\a\chrome.exe", DockRules.GroupKey(@"C:\a\chrome.exe", ""));
        Assert.Equal((@"C:\a\chrome.exe", "--app-id=x"), DockRules.SplitKey(DockRules.GroupKey(@"C:\a\chrome.exe", "--app-id=x")));
        Assert.NotEqual(DockRules.PinId(@"C:\a\c.exe", "--profile-directory=P1"), DockRules.PinId(@"C:\a\c.exe", "--profile-directory=P2"));
        Assert.Equal(@"dock:C:\a\c.exe", DockRules.PinId(@"C:\a\c.exe", ""));
        Assert.True(DockRules.SameLaunch(@"C:\A\c.exe", "--x", @"c:\a\c.exe", "--X"));
        Assert.False(DockRules.SameLaunch(@"C:\a\c.exe", "--x", @"C:\a\c.exe", ""));
    }
    [Fact]
    public void RelaunchArgsKeepsOnlyDistinguishingOnes()
    {
        Assert.Equal("--app-id=abc", DockRules.RelaunchArgs(@"""C:\x\chrome_proxy.exe"" --app-id=abc"));
        Assert.Equal(@"--profile-directory=""Profile 2""", DockRules.RelaunchArgs(
            @"""C:\x\chrome.exe"" --profile-directory=""Profile 2"""));
        Assert.Equal("", DockRules.RelaunchArgs(@"""C:\x\app.exe"" ""C:\doc.txt"""));
        Assert.Equal("", DockRules.RelaunchArgs(@"C:\x\app.exe"));
        Assert.Equal("", DockRules.RelaunchArgs(null));
    }
    [Fact]
    public void ClickMinimizesCyclesOrActivates()
    {
        Assert.Equal((DockRules.ClickKind.Launch, 0L), DockRules.Click(Array.Empty<long>(), 5));
        Assert.Equal((DockRules.ClickKind.Minimize, 5L), DockRules.Click(new long[] { 5 }, 5));
        Assert.Equal((DockRules.ClickKind.Activate, 5L), DockRules.Click(new long[] { 5 }, 5, true));
        Assert.Equal((DockRules.ClickKind.Activate, 5L), DockRules.Click(new long[] { 5 }, 9));
        // Plusieurs fenêtres, aucune au premier plan : la plus haute.
        Assert.Equal((DockRules.ClickKind.Activate, 30L), DockRules.Click(new long[] { 30, 10, 20 }, 99));
        // L'une est au premier plan : suivante par poignée croissante, avec retour au début.
        Assert.Equal((DockRules.ClickKind.Activate, 20L), DockRules.Click(new long[] { 30, 10, 20 }, 10));
        Assert.Equal((DockRules.ClickKind.Activate, 10L), DockRules.Click(new long[] { 30, 10, 20 }, 30));
    }
    [Fact]
    public void FallbackIsRestricted()
    {
        Assert.True(DockRules.FallbackAllowed("", false, "steam", "steam", 1, false));
        Assert.False(DockRules.FallbackAllowed("Pkg!App", false, "steam", "steam", 1, false));
        Assert.False(DockRules.FallbackAllowed("", false, "steam", "steam", 2, false));
        Assert.False(DockRules.FallbackAllowed("", false, "steam", "steam", 1, true));
        Assert.False(DockRules.FallbackAllowed("", true, "steam", "steam", 1, false));
        Assert.False(DockRules.FallbackAllowed("", false, "ab", "ab", 1, false));
    }
    [Fact]
    public void PackagedAumidAndElevation()
    {
        Assert.Equal("Fam_abc!App", DockRules.PackagedAumid(new string?[] { "", null, "Plain.Id", "Fam_abc!App", "Other!X" }));
        Assert.Equal("", DockRules.PackagedAumid(new string?[] { "Plain.Id", null }));
        Assert.True(DockRules.CanElevate(@"C:\a\b.exe", true));
        Assert.False(DockRules.CanElevate(@"shell:AppsFolder\Fam!App", false));
        Assert.False(DockRules.CanElevate(@"C:\a\b.exe", false));
    }
    [Fact]
    public void EventFilterAndDebounce()
    {
        Assert.True(DockRules.EventRelevant(DockRules.EventCreate, 0, 0));
        Assert.False(DockRules.EventRelevant(DockRules.EventShow, -4, 0));
        Assert.False(DockRules.EventRelevant(DockRules.EventHide, 0, 3));
        Assert.True(DockRules.EventRelevant(DockRules.EventForeground, -4, 7));
        Assert.False(DockRules.EventRelevant(0x800B, 0, 0));
        var t = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var first = DockRules.NextDue(null, t, DockRules.EventNameChange);
        // Une rafale ne repousse jamais l'échéance ; un événement plus urgent l'avance.
        Assert.Equal(first, DockRules.NextDue(first, t.AddMilliseconds(100), DockRules.EventNameChange));
        Assert.Equal(t.AddMilliseconds(220), DockRules.NextDue(first, t.AddMilliseconds(100), DockRules.EventShow));
    }
    [Fact]
    public void ForegroundTrackingIgnoresShellWindows()
    {
        Assert.Equal(7L, DockRules.TrackForeground(5, 7, false));
        Assert.Equal(5L, DockRules.TrackForeground(5, 7, true));
        Assert.Equal(5L, DockRules.TrackForeground(5, 0, false));
        // Le dock a pris le focus : l'application mémorisée sert ; sans mémoire ou hors shell, le premier plan réel.
        Assert.Equal(5L, DockRules.EffectiveForeground(99, true, 5));
        Assert.Equal(99L, DockRules.EffectiveForeground(99, true, 0));
        Assert.Equal(99L, DockRules.EffectiveForeground(99, false, 5));
    }
    [Fact]
    public void EntryArgumentsNeverNull()
    {
        var entry = System.Text.Json.JsonSerializer.Deserialize<Entry>("{\"Id\":\"a\",\"Arguments\":null}")!;
        Assert.Equal("", entry.Arguments);
        Assert.Equal("", System.Text.Json.JsonSerializer.Deserialize<Entry>("{\"Id\":\"a\"}")!.Arguments);
    }
    [Fact]
    public void TrayMenuStepWatchesOnlyAfterArming()
    {
        Assert.Equal((false, false, false), DockRules.MenuStep(false, false, DockRules.EventMenuStart));
        Assert.Equal((false, false, false), DockRules.MenuStep(false, true, DockRules.EventMenuEnd));
        Assert.Equal((true, true, false), DockRules.MenuStep(true, false, DockRules.EventMenuStart));
        Assert.Equal((true, false, false), DockRules.MenuStep(true, false, DockRules.EventMenuEnd));
        Assert.Equal((false, false, true), DockRules.MenuStep(true, true, DockRules.EventMenuEnd));
    }
}
