// Touche Windows seule : cible par défaut, routage (plein écran = ancien chemin du dock), passage au système et préférence du pont.
using PanneauxGlass;
namespace Winlestia.Tests;
public class WinKeyTargetTests
{
    [Fact]
    public void DefaultTargetIsTheDashboard() => Assert.Equal("dashboard", new Preferences().WinKeyTarget);

    [Theory]
    [InlineData("dashboard", false, "toggle")]
    [InlineData("dock", false, "dock")]
    [InlineData("palette", false, "palette")]
    [InlineData("clipboard", false, "clipboard")]
    [InlineData("none", false, null)]
    [InlineData("dashboard", true, "dock")]
    [InlineData("palette", true, "dock")]
    [InlineData("none", true, "dock")]
    [InlineData("n'importe quoi", false, "toggle")]
    [InlineData(null, false, "toggle")]
    public void RouteFollowsTheTargetAndKeepsTheFullscreenPath(string? target, bool fullscreen, string? expected) =>
        Assert.Equal(expected, WinKeyTarget.Route(target, fullscreen));

    [Theory]
    [InlineData("none", false, true)]
    [InlineData("none", true, false)]
    [InlineData("dashboard", false, false)]
    [InlineData("dock", false, false)]
    public void OnlyNoneOutsideFullscreenLeavesTheKeyToWindows(string target, bool fullscreen, bool expected) =>
        Assert.Equal(expected, WinKeyTarget.PassThrough(target, fullscreen));

    [Theory]
    [InlineData("palette", "palette")]
    [InlineData("NONE", "none")]
    [InlineData("bogus", "dashboard")]
    [InlineData("", "dashboard")]
    public void BridgePreferenceStoresAKnownTarget(string value, string expected) => BridgeHandlerTests.With(r =>
    {
        r.Run("preference", "{\"key\":\"winKeyTarget\",\"value\":\"" + value + "\"}");
        Assert.Equal(expected, r.Prefs.WinKeyTarget);
    });
}
