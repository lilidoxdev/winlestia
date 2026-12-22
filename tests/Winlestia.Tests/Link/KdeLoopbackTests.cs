// Winlestia Link : échange KDE Connect complet en mémoire (deux services, TLS inversé, association, batterie, fichiers dans les deux sens).
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using PanneauxGlass.Link;
using PanneauxGlass.Link.KdeConnect;
namespace Winlestia.Tests.Link;

public class KdeLoopbackTests
{
    static async Task<(KdePeer a, KdePeer b, KdeDevice bFromA)> Connect(LinkSandbox box, TimeSpan? timeout = null)
    {
        var a = new KdePeer(box, "alpha", timeout);
        var b = new KdePeer(box, "beta", timeout);
        var dev = await a.Service.ConnectAsync(new IPEndPoint(IPAddress.Loopback, b.Service.TcpPort), b.Id);
        Assert.NotNull(dev);
        await LinkSandbox.WaitUntil(() => b.Service.Find(a.Id)?.Conn != null);
        return (a, b, dev!);
    }

    static async Task Pair(KdePeer a, KdePeer b)
    {
        await a.Service.RequestPairAsync(b.Id);
        await LinkSandbox.WaitUntil(() => b.Ctx.Prompts.Snapshot() != null);
        var prompt = b.Ctx.Prompts.Snapshot()!.AsObject();
        Assert.Equal(a.Id, (string?)prompt["deviceId"]);
        Assert.Equal(8, ((string?)prompt["code"])!.Length);
        Assert.True(b.Ctx.Prompts.Resolve(a.Id, true));
        await LinkSandbox.WaitUntil(() => a.Paired(b) && b.Paired(a));
    }

    [Fact]
    public async Task PairBatteryAndFilesBothWays()
    {
        using var box = new LinkSandbox();
        var (a, b, bFromA) = await Connect(box);
        using var _a = a; using var _b = b;

        // Avant l'association : tout paquet autre que pair est ignoré.
        await a.Service.SendAsync(bFromA.Conn!, new KdePacket("kdeconnect.battery",
            new JsonObject { ["currentCharge"] = 50, ["isCharging"] = false, ["thresholdEvent"] = 0 }));
        // b répond une fois pair:false à ce paquet d'un appareil non associé ; on attend cette réponse avant de demander l'association.
        await LinkSandbox.WaitUntil(() =>
        {
            try
            {
                using var f = new System.IO.FileStream(System.IO.Path.Combine(b.Ctx.Store.Dir, "link.log"), System.IO.FileMode.Open,
                    System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite);
                return new System.IO.StreamReader(f).ReadToEnd().Contains("replying pair:false");
            }
            catch (System.IO.IOException) { return false; }
        });
        await Task.Delay(200);
        await a.Service.RequestPairAsync(b.Id);
        await LinkSandbox.WaitUntil(() => b.Ctx.Prompts.Snapshot() != null);
        // Jamais accepté automatiquement.
        Assert.False(b.Paired(a));
        Assert.True(b.Ctx.Prompts.Resolve(a.Id, true));
        await LinkSandbox.WaitUntil(() => a.Paired(b) && b.Paired(a));
        Assert.Null(b.View(a)!.Battery);
        Assert.Equal(b.Service.PublicKey.Length > 0, true);
        Assert.NotNull(a.Ctx.Store.Find(b.Id)!.CertSha256);

        await a.Service.SendAsync(bFromA.Conn!, new KdePacket("kdeconnect.battery",
            new JsonObject { ["currentCharge"] = 80, ["isCharging"] = true, ["thresholdEvent"] = 0 }));
        await LinkSandbox.WaitUntil(() => b.View(a)!.Battery == 80);
        Assert.True(b.View(a)!.Charging);

        // alpha -> beta
        string src = box.Dir.Combine("photo.bin");
        byte[] data = new byte[300_000];
        new Random(1).NextBytes(data);
        File.WriteAllBytes(src, data);
        await a.Service.SendFilesAsync(b.Id, new[] { src });
        string got = Path.Combine(b.Ctx.Inbox, "photo.bin");
        await LinkSandbox.WaitUntil(() => File.Exists(got) && new FileInfo(got).Length == data.Length && b.Ctx.Transfers.LastReceived != null);
        Assert.Equal(data, File.ReadAllBytes(got));
        Assert.Equal("photo.bin", (string?)b.Ctx.Transfers.LastReceived!["name"]);
        Assert.Contains(b.Notes, n => n.StartsWith("Winlestia Link"));

        // beta -> alpha (même nom : second exemplaire numéroté ensuite)
        await b.Service.SendFilesAsync(a.Id, new[] { src });
        string back = Path.Combine(a.Ctx.Inbox, "photo.bin");
        await LinkSandbox.WaitUntil(() => File.Exists(back) && new FileInfo(back).Length == data.Length && a.Ctx.Transfers.LastReceived != null);
        Assert.Equal(data, File.ReadAllBytes(back));
        await a.Service.SendFilesAsync(b.Id, new[] { src });
        await LinkSandbox.WaitUntil(() => File.Exists(Path.Combine(b.Ctx.Inbox, "photo (2).bin")));
    }

    [Fact]
    public async Task RejectedPairingStaysUnpaired()
    {
        using var box = new LinkSandbox();
        var (a, b, _) = await Connect(box);
        using var _a = a; using var _b = b;
        await a.Service.RequestPairAsync(b.Id);
        await LinkSandbox.WaitUntil(() => b.Ctx.Prompts.Snapshot() != null);
        b.Ctx.Prompts.Resolve(a.Id, false);
        await LinkSandbox.WaitUntil(() => a.Service.Find(b.Id)!.Machine.State == PairState.Unpaired && b.Ctx.Prompts.Snapshot() == null);
        Assert.False(a.Paired(b));
        Assert.False(b.Paired(a));
        Assert.Null(a.Ctx.Store.Find(b.Id));
    }

    [Fact]
    public async Task UnpairForgetsBothSides()
    {
        using var box = new LinkSandbox();
        var (a, b, _) = await Connect(box);
        using var _a = a; using var _b = b;
        await Pair(a, b);
        await a.Service.UnpairAsync(b.Id);
        await LinkSandbox.WaitUntil(() => !a.Paired(b) && !b.Paired(a));
        Assert.Null(a.Ctx.Store.Find(b.Id));
        Assert.Null(b.Ctx.Store.Find(a.Id));
    }

    [Fact]
    public async Task UnansweredPairingTimesOut()
    {
        using var box = new LinkSandbox();
        var (a, b, _) = await Connect(box, TimeSpan.FromMilliseconds(300));
        using var _a = a; using var _b = b;
        await a.Service.RequestPairAsync(b.Id);
        await LinkSandbox.WaitUntil(() => b.Ctx.Prompts.Snapshot() != null);
        await LinkSandbox.WaitUntil(() => b.Ctx.Prompts.Snapshot() == null && a.Service.Find(b.Id)!.Machine.State == PairState.Unpaired);
        Assert.False(b.Paired(a));
    }
}
