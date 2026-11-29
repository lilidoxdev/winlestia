using PanneauxGlass;
using Xunit;

namespace Winlestia.Tests;

public sealed class UserAppLauncherTests
{
    [Fact]
    public void UserAppsAreShownNormallyNeverHidden()
    {
        Assert.Equal(1, UserAppLauncher.ShowNormal);
        Assert.Equal(0u, UserAppLauncher.Mask & 0x400u);
    }
}
