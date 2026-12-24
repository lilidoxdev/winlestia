// Touche Windows seule : cible par défaut, routage (plein écran compris), passage au système, migration et préférence du pont.
using PanneauxGlass;
namespace Winlestia.Tests;
public class WinKeyTargetTests
{
    [Fact]
    public void DefaultTargetIsThePalette() => Assert.Equal("palette", new Preferences().WinKeyTarget);

    [Theory]
    [InlineData("dashboard", false, "toggle")]
    [InlineData("dock", false, "dock")]
    [InlineData("palette", false, "palette")]
    [InlineData("clipboard", false, "clipboard")]
    [InlineData("none", false, null)]
    [InlineData("dashboard", true, "palette")]
    [InlineData("palette", true, "palette")]
    [InlineData("clipboard", true, "palette")]
    [InlineData("dock", true, "dock")]
    [InlineData("none", true, null)]
    [InlineData("n'importe quoi", false, "palette")]
    [InlineData(null, false, "palette")]
    public void RouteFollowsTheTarget(string? target, bool fullscreen, string? expected) =>
        Assert.Equal(expected, WinKeyTarget.Route(target, fullscreen));

    [Theory]
    [InlineData("none", true, true)]
    [InlineData("dashboard", true, false)]
    [InlineData("dock", true, false)]
    [InlineData("dock", false, true)]
    [InlineData("palette", false, true)]
    public void NoneOrASilentInterfaceLeavesTheKeyToWindows(string target, bool responsive, bool expected) =>
        Assert.Equal(expected, WinKeyTarget.PassThrough(target, responsive));

    [Theory]
    [InlineData(0, "dashboard", "palette")]
    [InlineData(2, "dashboard", "palette")]
    [InlineData(2, "Dashboard", "palette")]
    [InlineData(2, "dock", "dock")]
    [InlineData(2, "none", "none")]
    [InlineData(3, "dashboard", "dashboard")]
    public void TheOldDefaultMigratesOnlyOnce(int schema, string stored, string expected)
    {
        var p = new Preferences { SettingsSchema = schema, WinKeyTarget = stored };
        Store.MigrateSettings(p);
        Assert.Equal(expected, p.WinKeyTarget);
        Assert.Equal(Store.SettingsSchemaCurrent, p.SettingsSchema);
        p.WinKeyTarget = "dashboard";
        Store.MigrateSettings(p);
        Assert.Equal("dashboard", p.WinKeyTarget);
    }

    [Fact]
    public void SchemaTwoKeepsTheDockChoice()
    {
        var p = new Preferences { SettingsSchema = 2, ReplaceTaskbar = true, DockVisible = false };
        Store.MigrateSettings(p);
        Assert.False(p.DockVisible);
    }

    [Theory]
    [InlineData("palette", "palette")]
    [InlineData("NONE", "none")]
    [InlineData("bogus", "palette")]
    [InlineData("", "palette")]
    public void BridgePreferenceStoresAKnownTarget(string value, string expected) => BridgeHandlerTests.With(r =>
    {
        r.Run("preference", "{\"key\":\"winKeyTarget\",\"value\":\"" + value + "\"}");
        Assert.Equal(expected, r.Prefs.WinKeyTarget);
    });
}
