using System;
using System.Collections.Generic;
using PanneauxGlass;
using Xunit;

namespace Winlestia.Tests;

public class VirtualDesktopSnapshotTests
{
    static byte[] Id(int value) => new Guid(value, 0, 0, new byte[8]).ToByteArray();

    [Fact]
    public void ActiveGuidResolvesToItsPositionInRegistryOrder()
    {
        var ids = new List<byte[]> { Id(10), Id(20), Id(30) };
        Assert.Equal(1, VirtualDesktops.ResolveCurrentIndex(ids, Id(20), 3, 0));
    }

    [Fact]
    public void TransientUnknownGuidKeepsLastKnownIndexWhenDesktopCountIsStable()
    {
        var ids = new List<byte[]> { Id(10), Id(20), Id(30) };
        Assert.Equal(2, VirtualDesktops.ResolveCurrentIndex(ids, Id(99), 3, 2));
    }

    [Fact]
    public void UnknownGuidAfterDesktopCountChangeUsesSafeFirstIndex()
    {
        var ids = new List<byte[]> { Id(10), Id(20), Id(30) };
        Assert.Equal(0, VirtualDesktops.ResolveCurrentIndex(ids, Id(99), 2, 1));
    }

    [Fact]
    public void TransientUnknownGuidKeepsLastKnownDesktopId()
    {
        var ids = new List<byte[]> { Id(10), Id(20), Id(30) };
        Guid previous = new Guid(Id(20));
        Assert.Equal(previous, VirtualDesktops.ResolveCurrentDesktopId(ids, Id(99), 3, previous));
    }

    [Fact]
    public void KnownGuidUsesItsOwnDesktopId()
    {
        var ids = new List<byte[]> { Id(10), Id(20), Id(30) };
        Guid expected = new Guid(Id(30));
        Assert.Equal(expected, VirtualDesktops.ResolveCurrentDesktopId(ids, Id(30), 3, new Guid(Id(10))));
    }

    [Fact]
    public void EmptyDesktopListAlwaysUsesIndexZero()
    {
        Assert.Equal(0, VirtualDesktops.ResolveCurrentIndex(Array.Empty<byte[]>(), Id(10), 3, 2));
    }
}
