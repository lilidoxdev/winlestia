using PanneauxGlass;
using Xunit;

namespace Winlestia.Tests;

public class MotionScaleTests
{
    [Theory]
    [InlineData(1.0, true, 1.0)]
    [InlineData(1.5, true, 1.5)]
    [InlineData(1.0, false, 0.0)]
    [InlineData(0.0, true, 0.0)]
    public void MotionScale_FollowsTheWindowsAnimationSetting(double stored, bool windowsAnimations, double expected) =>
        Assert.Equal(expected, QtShellBridge.EffectiveMotionScale(stored, windowsAnimations));
}
