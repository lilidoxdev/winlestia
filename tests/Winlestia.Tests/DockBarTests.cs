using System.Text.Json;
using PanneauxGlass;
using Xunit;

namespace Winlestia.Tests;

public class DockBarTests
{
    [Fact]
    public void AutoHideDefaultsToOnForExistingFiles()
    {
        Assert.True(new Preferences().DockAutoHide);
        Assert.True(JsonSerializer.Deserialize<Preferences>("{\"ReplaceTaskbar\":true,\"DockVisible\":true}")!.DockAutoHide);
        var off = JsonSerializer.Deserialize<Preferences>("{\"DockAutoHide\":false}")!;
        Assert.False(off.DockAutoHide);
        Assert.True(off.ReplaceTaskbar);   // la barre Windows reste masquée dans les deux modes
    }

    [Fact]
    public void BarInsetScalesAndIgnoresNonPositiveHeights()
    {
        Assert.Equal(0, DockBarGeometry.BarInset(0, 1.5));
        Assert.Equal(0, DockBarGeometry.BarInset(-3, 1.5));
        Assert.Equal(120, DockBarGeometry.BarInset(80, 1.5));
        Assert.Equal(1, DockBarGeometry.BarInset(0.2, 1));
    }

    [Fact]
    public void BottomInsetIsTheLargerOfFrameAndBarNeverTheSum()
    {
        Assert.Equal(DockBarGeometry.FrameInset(16, 1.25), DockBarGeometry.BottomInset(true, 16, 0, 1.25));
        Assert.Equal(100, DockBarGeometry.BottomInset(true, 16, 80, 1.25));
        Assert.Equal(100, DockBarGeometry.BottomInset(false, 16, 80, 1.25));
        Assert.Equal(0, DockBarGeometry.BottomInset(false, 16, 0, 1.25));
    }

    [Fact]
    public void FlushBarReservesExactlyItsVisibleHeightOverTheFrameBand()
    {
        Assert.Equal(48, DockBarGeometry.BottomInset(true, 16, 48, 1));
        Assert.Equal(72, DockBarGeometry.BottomInset(true, 16, 48, 1.5));
    }

    [Fact]
    public void LegacyDefaultDockLayoutMovesSystemShortcutsIntoTheDrawer()
    {
        var legacy = new Preferences
        {
            SettingsSchema = 2,
            DockBar = new() { "start", "recycle", "files", "search", "volume", "network", "settings", "power" },
            DockDrawer = new() { "autoTile", "running", "wifi", "bluetooth", "micMute", "keepAwake" }
        };
        Store.MigrateSettings(legacy);
        Assert.Equal(DockItems.DefaultBar, legacy.DockBar);
        Assert.Equal(DockItems.DefaultDrawer, legacy.DockDrawer);
        Assert.Equal(3, legacy.SettingsSchema);
    }

    [Fact]
    public void CustomDockLayoutIsPreservedByMigration()
    {
        var custom = new Preferences
        {
            SettingsSchema = 2,
            DockBar = new() { "start", "settings", "files" },
            DockDrawer = new() { "volume", "network" }
        };
        Store.MigrateSettings(custom);
        Assert.Equal(new[] { "start", "settings", "files" }, custom.DockBar);
        Assert.Equal(new[] { "volume", "network" }, custom.DockDrawer);
    }

    [Fact]
    public void DockEdgeDefaultsToTheCaelestiaLeftRail()
    {
        Assert.Equal("left", new Preferences().DockEdge);
        Assert.Equal("right", JsonSerializer.Deserialize<Preferences>("{\"DockEdge\":\"right\"}")!.DockEdge);
    }

    [Theory]
    [InlineData(0u, -100, -50, -10, 1050)]
    [InlineData(1u, -100, -50, 1900, 40)]
    [InlineData(2u, 1810, -50, 1900, 1050)]
    [InlineData(3u, -100, 960, 1900, 1050)]
    public void EdgeRectKeepsTheReservationInsideTheSelectedEdge(uint edge, int left, int top, int right, int bottom)
    {
        var bounds = new Native.Rect { Left = -100, Top = -50, Right = 1900, Bottom = 1050 };
        var rect = DockBarGeometry.EdgeRect(bounds, edge, 90);
        Assert.Equal((left, top, right, bottom), (rect.Left, rect.Top, rect.Right, rect.Bottom));
    }

    [Fact]
    public void EdgeInsetUsesTheLargerOfFrameAndDock()
    {
        Assert.Equal(80, DockBarGeometry.EdgeInset(true, 16, 80, 1));
        Assert.Equal(DockBarGeometry.FrameInset(16, 1), DockBarGeometry.EdgeInset(true, 16, 0, 1));
        Assert.Equal(80, DockBarGeometry.EdgeInset(false, 16, 80, 1));
        Assert.Equal(0, DockBarGeometry.EdgeInset(false, 16, 0, 1));
    }

    [Fact]
    public void BottomRectSpansTheFullWidthAndStaysOnScreen()
    {
        var bounds = new Native.Rect { Left = -1920, Top = 0, Right = 0, Bottom = 1080 };
        var r = DockBarGeometry.BottomRect(bounds, 90);
        Assert.Equal((-1920, 990, 0, 1080), (r.Left, r.Top, r.Right, r.Bottom));
        Assert.Equal(0, DockBarGeometry.BottomRect(bounds, -5).Bottom - DockBarGeometry.BottomRect(bounds, -5).Top);
        Assert.Equal(0, DockBarGeometry.BottomRect(bounds, 5000).Top);
    }

    [Theory]
    [InlineData(3u, 0, 0, 3440, 1392, true)]     // zone de travail qui s'arrête au haut de la barre
    [InlineData(3u, 0, 0, 3440, 1440, false)]    // zone de travail effacée par Windows : ABM_SETPOS à renvoyer
    [InlineData(1u, 0, 26, 3440, 1440, true)]
    [InlineData(1u, 0, 0, 3440, 1440, false)]
    [InlineData(0u, 26, 0, 3440, 1440, true)]
    [InlineData(2u, 0, 0, 3414, 1440, true)]
    [InlineData(2u, 0, 0, 3440, 1440, false)]
    public void HonouredDetectsAWorkAreaThatIgnoresTheReservation(uint edge, int wl, int wt, int wr, int wb, bool expected)
    {
        var reserved = edge switch
        {
            0u => new Native.Rect { Left = 0, Top = 0, Right = 26, Bottom = 1440 },
            1u => new Native.Rect { Left = 0, Top = 0, Right = 3440, Bottom = 26 },
            2u => new Native.Rect { Left = 3414, Top = 0, Right = 3440, Bottom = 1440 },
            _ => new Native.Rect { Left = 0, Top = 1392, Right = 3440, Bottom = 1440 }
        };
        var work = new Native.Rect { Left = wl, Top = wt, Right = wr, Bottom = wb };
        Assert.Equal(expected, DockBarGeometry.Honoured(edge, reserved, work));
    }
}

