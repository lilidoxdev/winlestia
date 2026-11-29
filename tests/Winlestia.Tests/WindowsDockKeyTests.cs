// Touche Windows en plein écran : classement des touches (DockKeyPolicy) et filet de secours contre le menu Démarrer natif.
using PanneauxGlass;
namespace Winlestia.Tests;
public class WindowsDockKeyTests
{
    [Fact]
    public void LoneWindowPressRevealsAndIsConsumed()
    {
        var policy = new DockKeyPolicy();
        Assert.True(policy.Feed(0x5B, false).Consume);
        var up = policy.Feed(0x5B, true);
        Assert.True(up.Consume);
        Assert.True(up.Reveal);
    }

    [Fact]
    public void ChordForwardsWindowKeyAndDoesNotReveal()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false);
        var other = policy.Feed(0x45, false);
        Assert.False(other.Consume);
        Assert.Equal(0x5B, other.Down);
        var up = policy.Feed(0x5B, true);
        Assert.False(up.Reveal);
        Assert.Equal(0x5B, up.Up);
    }

    [Fact]
    public void LastWasChordTracksTheLatestWinPress()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false);
        Assert.False(policy.LastWasChord);
        policy.Feed(0x41, false);
        policy.Feed(0x5B, true);
        Assert.True(policy.LastWasChord);
        policy.Feed(0x5B, false);
        Assert.False(policy.LastWasChord);
    }

    [Fact]
    public void BackstopSkipsChords() =>
        Assert.False(StartBackstop.ShouldDismiss(true, 200, "StartMenuExperienceHost.exe", true));

    [Theory]
    [InlineData(@"C:\Windows\SystemApps\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\StartMenuExperienceHost.exe", true)]
    [InlineData(@"C:\Windows\SystemApps\ShellExperienceHost_cw5n1h2txyewy\ShellExperienceHost.exe", false)]
    [InlineData(@"C:\Games\game.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void RecognisesStartProcesses(string? process, bool expected) =>
        Assert.Equal(expected, StartBackstop.IsStartProcess(process));

    [Theory]
    [InlineData(true, 200L, "StartMenuExperienceHost.exe", true)]
    [InlineData(true, 1500L, "StartMenuExperienceHost.exe", true)]
    [InlineData(true, 1501L, "StartMenuExperienceHost.exe", false)]
    [InlineData(true, -1L, "StartMenuExperienceHost.exe", false)]
    [InlineData(false, 200L, "StartMenuExperienceHost.exe", false)]
    [InlineData(true, 200L, "game.exe", false)]
    public void BackstopOnlyDismissesStartShortlyAfterWinInFullscreen(bool fullscreen, long since, string process, bool expected) =>
        Assert.Equal(expected, StartBackstop.ShouldDismiss(fullscreen, since, process));
}
