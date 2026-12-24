using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public sealed class FilesNetworkPlacesTests : IDisposable
{
    sealed class Fake : INetworkPort
    {
        internal int Calls;
        internal readonly ManualResetEventSlim Gate = new(true);
        internal int Error;
        public IReadOnlyList<NetworkPlace> Servers()
        {
            Interlocked.Increment(ref Calls);
            Gate.Wait();
            return new NetworkPlace[] { new(@"\\ZED", "ZED"), new(@"\\alpha", "alpha"), new(@"\\zed", "ZED") };
        }
        public IReadOnlyList<NetworkPlace> Shares(string server) => Error != 0 ? throw new Win32Exception(Error)
            : new NetworkPlace[] { new($@"\\{server}\p", "p") };
    }

    readonly INetworkPort before = NetworkPlaces.Port;
    readonly TimeSpan timeout = NetworkPlaces.Timeout;
    readonly Fake fake = new();
    public FilesNetworkPlacesTests() => NetworkPlaces.Port = fake;
    public void Dispose() => (NetworkPlaces.Port, NetworkPlaces.Timeout) = (before, timeout);

    [Fact]
    public async Task Serveurs_tries_et_dedoublonnes_puis_partages()
    {
        Assert.Equal(new[] { "alpha", "ZED" }, (await NetworkPlaces.ServersAsync()).Items.Select(i => i.Name));
        Assert.Equal(@"\\ZED\p", (await NetworkPlaces.SharesAsync(@"\\ZED\")).Items.Single().Path);
    }

    [Fact]
    public async Task Delai_depasse_puis_demande_rejointe()
    {
        fake.Gate.Reset();
        NetworkPlaces.Timeout = TimeSpan.FromMilliseconds(100);
        var late = await NetworkPlaces.ServersAsync();
        Assert.True(late.TimedOut);
        Assert.Equal(ExtrasText.T("net.timeout"), late.Error);
        NetworkPlaces.Timeout = TimeSpan.FromSeconds(20);
        var second = NetworkPlaces.ServersAsync();
        fake.Gate.Set();
        Assert.Equal(2, (await second).Items.Count);
        Assert.Equal(1, fake.Calls);
        await Task.Delay(50);
        await NetworkPlaces.ServersAsync();
        Assert.Equal(2, fake.Calls);
    }

    [Fact]
    public async Task Annulation_immediate()
    {
        fake.Gate.Reset();
        using var stop = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NetworkPlaces.ServersAsync(stop.Token));
        fake.Gate.Set();
        await Task.Delay(50);
    }

    [Theory]
    [InlineData(5, "net.denied")]
    [InlineData(53, "net.notfound")]
    public async Task Erreurs_claires(int code, string id)
    {
        fake.Error = code;
        var r = await NetworkPlaces.SharesAsync("SRV" + code);
        Assert.Equal(ExtrasText.T(id, @"\\SRV" + code), r.Error);
        Assert.Empty(r.Items);
    }

    [Theory]
    [InlineData(@"\\SRV", true)]
    [InlineData(@"\\SRV\", true)]
    [InlineData(@"\\SRV\p", false)]
    [InlineData(@"\\?\C:", false)]
    [InlineData(@"\\.", false)]
    [InlineData("SRV", false)]
    [InlineData(@"\\", false)]
    public void Reconnait_un_serveur(string path, bool server) => Assert.Equal(server, NetworkPlaces.IsServer(path));

    // Machine locale seulement : aucun trafic sur le réseau.
    [Fact]
    public async Task Partages_de_la_machine_locale_lisibles()
    {
        NetworkPlaces.Port = new WindowsNetworkPort();
        var r = await NetworkPlaces.SharesAsync("localhost");
        Assert.False(r.TimedOut);
        Assert.DoesNotContain(r.Items, i => i.Name.EndsWith('$'));
    }
}
