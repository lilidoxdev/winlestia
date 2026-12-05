using System;
using System.Linq;
using WinlestiaSetup;
using PanneauxGlass;
using Xunit;

namespace Winlestia.Tests;

public class ResolutionLot3Tests
{
    [Fact]
    public void FromPixelsConvertsToDipsWithMonitorDpi()
    {
        var r = MonitorWork.FromPixels(0, 0, 1920, 1040, 144);   // 150 %
        Assert.Equal(1280, r.Width, 3);
        Assert.Equal(693.333, r.Height, 3);
        var r2 = MonitorWork.FromPixels(1920, 0, 3840, 1080, 96);
        Assert.Equal(1920, r2.Left);
        Assert.Equal(1920, r2.Width);
        Assert.Equal(1000, MonitorWork.FromPixels(0, 0, 1000, 10, 0).Width);   // DPI absurde : 96
    }

    [Theory]
    [InlineData(700, 1000, 40, 700)]
    [InlineData(700, 600, 40, 560)]
    [InlineData(420, 30, 40, 1)]
    public void FitNeverExceedsAvailableMinusMarginNorDropsBelowOne(double desired, double available, double margin, double expected)
        => Assert.Equal(expected, MonitorWork.Fit(desired, available, margin));

    [Theory]
    [InlineData(1000, 600, 1.0, 16)]   // 4 * 4
    [InlineData(1000, 600, 1.5, 4)]    // 2 * 2 : cellules de 360x210 px physiques
    [InlineData(1200, 700, 1.5, 9)]    // 3 * 3
    [InlineData(1200, 700, 1.0, 16)]   // 5 * 5 plafonne a 16
    [InlineData(100, 100, 2.0, 1)]     // jamais moins de 1
    [InlineData(800, 600, 0.0, 12)]   // echelle invalide : 1.0 (3 * 4)
    public void CapacityScalesWithMonitor(int w, int h, double scale, int expected)
        => Assert.Equal(expected, TileLogic.Capacity(w, h, scale));

    static (string, BarScreenResolver.Box, bool)[] Screens(params (string n, int x, bool p)[] s)
        => s.Select(v => (v.n, new BarScreenResolver.Box(v.x, 0, 1920, 1080), v.p)).ToArray();

    [Fact]
    public void BarScreenMatchesByNameThenByBoundsNeverFallsBackToPrimary()
    {
        var both = Screens((@"\.\DISPLAY1", 0, true), (@"\.\DISPLAY2", 1920, false));
        Assert.Equal(1, BarScreenResolver.Resolve(@"\.\DISPLAY2", null, both));
        Assert.Equal(0, BarScreenResolver.Resolve("", null, both));
        // ecran absent : aucun (pas l'ecran principal)
        var one = Screens((@"\.\DISPLAY1", 0, true));
        Assert.Equal(-1, BarScreenResolver.Resolve(@"\.\DISPLAY2", new(1920, 0, 1920, 1080), one));
        // renumerotation : meme position, autre nom
        var renamed = Screens((@"\.\DISPLAY1", 0, true), (@"\.\DISPLAY3", 1920, false));
        Assert.Equal(1, BarScreenResolver.Resolve(@"\.\DISPLAY2", new(1920, 0, 1920, 1080), renamed));
        // l'ecran reapparait sous son nom : retour dessus
        Assert.Equal(1, BarScreenResolver.Resolve(@"\.\DISPLAY2", new(1920, 0, 1920, 1080), both));
    }

    [Fact]
    public void BarScreenRenumberedNameStealsOnlyWhenOtherScreenHasLastBounds()
    {
        var last = new BarScreenResolver.Box(1920, 0, 1920, 1080);
        // DISPLAY2 existe encore mais occupe maintenant la place de l'autre ecran ; les anciennes limites sont sur DISPLAY3
        var swapped = new (string, BarScreenResolver.Box, bool)[]
        {
            (@"\.\DISPLAY1", new(0, 0, 1920, 1080), true),
            (@"\.\DISPLAY2", new(3840, 0, 1280, 1024), false),
            (@"\.\DISPLAY3", last, false)
        };
        Assert.Equal(2, BarScreenResolver.Resolve(@"\.\DISPLAY2", last, swapped));
        // simple changement de resolution du meme moniteur : reste sur le nom
        var resized = new (string, BarScreenResolver.Box, bool)[]
        {
            (@"\.\DISPLAY1", new(0, 0, 1920, 1080), true),
            (@"\.\DISPLAY2", new(1920, 0, 1280, 720), false)
        };
        Assert.Equal(1, BarScreenResolver.Resolve(@"\.\DISPLAY2", last, resized));
    }

    [Fact]
    public void DockBarGeometryRoundsPhysicalPixelsAt125And150()
    {
        Assert.Equal(26, DockBarGeometry.FrameInset(17, 1.25));    // 21 * 1.25 = 26.25
        Assert.Equal(32, DockBarGeometry.FrameInset(17, 1.5));     // 31.5 -> 32 (arrondi au pair)
        Assert.Equal(34, DockBarGeometry.FrameInset(19, 1.5));     // 34.5 -> 34 (arrondi au pair, comportement actuel)
        Assert.Equal(55, DockBarGeometry.BarInset(44, 1.25));
        Assert.Equal(66, DockBarGeometry.BarInset(44, 1.5));
        Assert.Equal(DockBarGeometry.BarInset(61, 1.5), DockBarGeometry.BottomInset(false, 16, 61, 1.5));
    }

    [Theory]
    [InlineData(0, 0, 1920, 1040, 96, 1.0, 1040, 680)]          // 1080p 100 % : inchange
    [InlineData(0, 0, 2560, 1400, 144, 1.0, 1040, 680)]         // 1706x933 DIP : tient
    [InlineData(0, 0, 1920, 1000, 168, 0.0, 0, 0)]              // 1080p 175 % : 1097x571 DIP -> reduit (hauteur)
    [InlineData(0, 0, 1366, 728, 120, 0.0, 0, 0)]               // 1366x768 125 % : 1093x582 DIP -> reduit
    [InlineData(0, 0, 1080, 1800, 144, 0.0, 0, 0)]              // portrait 1080 a 150 % : 720 DIP de large
    public void InstallerPlanFitsDipWorkArea(int l, int t, int r, int b, uint dpi, double expectScale, double w, double h)
    {
        var plan = FitMath.Plan(l, t, r, b, dpi);
        double k = dpi / 96d;
        Assert.True(plan.WidthDip <= (r - l) / k - FitMath.Margin + 1e-6 || plan.Scale == 1);
        Assert.True(plan.HeightDip <= (b - t) / k - FitMath.Margin + 1e-6 || plan.Scale == 1);
        Assert.Equal(1040d / 680d, plan.WidthDip / plan.HeightDip, 6);   // uniforme
        if (expectScale == 1.0)
        {
            Assert.Equal(w, plan.WidthDip);
            Assert.Equal(h, plan.HeightDip);
        }
        else
            Assert.True(plan.Scale < 1);
    }

    [Fact]
    public void InstallerPlanSmallAndNegativeOriginAreCenteredInsideWorkArea()
    {
        var small = FitMath.Plan(0, 0, 800, 520, 96);   // ~800x520 DIP
        Assert.Equal((520 - 8) / 680d, small.Scale, 6);
        Assert.InRange(small.X, 0, 800 - small.WidthPx);
        Assert.InRange(small.Y, 0, 520 - small.HeightPx);
        // 720 DIP de large (1080 px a 150 %) : largeur limitante
        var portrait = FitMath.Plan(0, 0, 1080, 1800, 144);
        Assert.Equal((720 - 8) / 1040d, portrait.Scale, 6);
        // moniteur a gauche du principal (origine negative) et DPI different
        var left = FitMath.Plan(-1366, -100, 0, 628, 120);
        Assert.InRange(left.X, -1366, -left.WidthPx);
        Assert.InRange(left.Y, -100, 628 - left.HeightPx);
        Assert.Equal(Math.Round(left.WidthDip * 120 / 96d), left.WidthPx);
        // zone minuscule : plancher d'echelle, DPI invalide = 96
        Assert.Equal(FitMath.MinScale, FitMath.Plan(0, 0, 100, 100, 96).Scale);
        Assert.Equal(FitMath.Plan(0, 0, 800, 520, 96), FitMath.Plan(0, 0, 800, 520, 0));
    }
}
