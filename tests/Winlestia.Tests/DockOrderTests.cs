using PanneauxGlass;
namespace Winlestia.Tests;

public class DockOrderTests
{
    [Fact]
    public void ForegroundZOrderChangeDoesNotReorder()
    {
        var order = new DockOrder();
        Assert.Equal(new[] { "a", "b", "c" }, order.Sort(new[] { "a", "b", "c" }));
        Assert.Equal(new[] { "a", "b", "c" }, order.Sort(new[] { "c", "a", "b" }));
        Assert.Equal(new[] { "a", "b", "c" }, order.Sort(new[] { "b", "c", "a" }));
    }

    [Fact]
    public void NewAppsAppendAndClosedAppsDoNotShuffle()
    {
        var order = new DockOrder();
        order.Sort(new[] { "a", "b", "c" });
        Assert.Equal(new[] { "a", "b", "c", "d" }, order.Sort(new[] { "d", "c", "b", "a" }));
        Assert.Equal(new[] { "a", "c", "d" }, order.Sort(new[] { "d", "c", "a" }));
        Assert.Equal(new[] { "a", "c", "d", "b" }, order.Sort(new[] { "b", "d", "c", "a" }));
    }
}
