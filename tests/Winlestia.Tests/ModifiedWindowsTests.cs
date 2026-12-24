using System.Collections.Generic;
using System.IO;
using PanneauxGlass;
using Xunit;

namespace Winlestia.Tests;

public class ModifiedWindowsTests
{
    static readonly ModifiedWindows.Box Before = new(0, 0, 1920, 1080), After = new(26, 26, 1894, 1054), Moved = new(100, 100, 800, 700);
    static readonly ModifiedWindows.Identity Owner = new(0, 10, 100), Window = new(5, 20, 200);

    sealed class Fake : ModifiedWindows.IWindows
    {
        internal bool Alive, Shape = true;
        internal ModifiedWindows.Identity? Identity = Window;
        internal ModifiedWindows.Box? Current = After;
        internal readonly List<string> Calls = new();
        internal long Hung, Stuck;
        internal readonly System.Threading.ManualResetEventSlim Unblock = new();
        public bool IsHung(long hwnd) => hwnd == Hung;
        public bool OwnerAlive(ModifiedWindows.Identity owner) => Alive;
        public ModifiedWindows.Identity? Identify(long hwnd) => Identity is { } i && i == Window ? i with { Hwnd = hwnd } : Identity;
        public ModifiedWindows.Box? NormalBox(long hwnd) => Current;
        public bool HasShape(long hwnd, string shape) => Shape;
        public void Move(long hwnd, ModifiedWindows.Box box) => Calls.Add($"move {box.Left},{box.Top},{box.Right},{box.Bottom}");
        public void ClearShape(long hwnd)
        {
            if (hwnd == Stuck)
                Unblock.Wait();
            lock (Calls)
                Calls.Add("clear");
        }
    }

    static List<string> Run(Fake fake, out bool kept)
    {
        using var dir = new TempDir();
        string path = dir.Combine("modified-windows.json");
        ModifiedWindows.Save(path, new(Owner, new() { new(Window, Before, After, "1,1,9,9,4") }));
        ModifiedWindows.Restore(path, fake);
        kept = File.Exists(path);
        return fake.Calls;
    }

    [Fact]
    public void DeadOwnerRestoresPlacementAndRegion()
    {
        Assert.Equal(new[] { "clear", "move 0,0,1920,1080" }, Run(new Fake(), out bool kept));
        Assert.False(kept);
    }

    [Theory]
    [InlineData(true)]      // fenêtre déclarée figée
    [InlineData(false)]     // fenêtre qui bloque pendant l'appel
    public void HungWindowIsKeptAndTheOthersAreRestored(bool declared)
    {
        using var dir = new TempDir();
        string path = dir.Combine("modified-windows.json");
        ModifiedWindows.Save(path, new(Owner, new()
        {
            new(Window, Before, After, "1,1,9,9,4"), new(Window with { Hwnd = 6 }, Before, After, "1,1,9,9,4")
        }));
        var fake = new Fake();
        if (declared)
            fake.Hung = 5;
        else
            fake.Stuck = 5;
        var left = System.Threading.Tasks.Task.Run(() => ModifiedWindows.Restore(path, fake, 200));
        bool done = left.Wait(5000);
        fake.Unblock.Set();
        Assert.True(done);
        Assert.Equal(new[] { "clear", "move 0,0,1920,1080" }, fake.Calls.ToArray()[..2]);
        Assert.Equal(5, Assert.Single(left.Result).Window.Hwnd);
        Assert.Contains("\"Hwnd\":5", File.ReadAllText(path).Replace(" ", ""), System.StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"Hwnd\":6", File.ReadAllText(path).Replace(" ", ""), System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LiveOwnerKeepsItsWindows()
    {
        Assert.Empty(Run(new Fake { Alive = true }, out bool kept));
        Assert.True(kept);
    }

    [Theory]
    [InlineData(5L, 21u, 200L)]     // handle réutilisé par un autre processus
    [InlineData(5L, 20u, 201L)]     // pid réutilisé
    public void OtherIdentityIsNeverTouched(long hwnd, uint pid, long start) =>
        Assert.Empty(Run(new Fake { Identity = new ModifiedWindows.Identity(hwnd, pid, start) }, out _));

    [Fact]
    public void ClosedWindowIsSkipped() => Assert.Empty(Run(new Fake { Identity = null }, out _));

    [Fact]
    public void WindowMovedByTheUserStaysWhereItIs() =>
        Assert.Equal(new[] { "clear" }, Run(new Fake { Current = Moved }, out _));

    [Fact]
    public void RegionChangedByTheApplicationStays() =>
        Assert.Equal(new[] { "move 0,0,1920,1080" }, Run(new Fake { Shape = false }, out _));

    [Fact]
    public void ReclippingAfterAUserMoveForgetsTheOldPosition()
    {
        Assert.Equal(Before, ModifiedWindows.Original(null, Before));
        Assert.Equal(Before, ModifiedWindows.Original((Before, After), After));
        Assert.Equal(Moved, ModifiedWindows.Original((Before, After), Moved));
    }
}
