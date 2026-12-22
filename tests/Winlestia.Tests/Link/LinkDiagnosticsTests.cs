// Winlestia Link : journal de diagnostic (link.log : plafond, rotation, raisons de rejet) et état réseau (profil public, pare-feu).
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using PanneauxGlass.Link;
using PanneauxGlass.Link.KdeConnect;
namespace Winlestia.Tests.Link;

public class LinkDiagnosticsTests
{
    static string Read(string path)
    {
        if (!File.Exists(path))
            return "";
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(f, Encoding.UTF8);
        return r.ReadToEnd();
    }

    static string LogOf(KdePeer pc) => Read(Path.Combine(pc.Ctx.Store.Dir, "link.log"));

    [Fact]
    public void LogLinesAreTimestampedAndCategorised()
    {
        using var box = new LinkSandbox();
        var log = new LinkLog(box.Dir.Combine("link"));
        log.Write("kde", "hello");
        string text = Read(log.FilePath);
        Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} \[kde\] hello\r?\n$", text);
        Assert.Equal("link.log", Path.GetFileName(log.FilePath));
    }

    [Fact]
    public void LogRollsOverToOldFileAtTheCap()
    {
        using var box = new LinkSandbox();
        var log = new LinkLog(box.Dir.Combine("link"), 2048);
        for (int i = 0; i < 100; i++)
            log.Write("kde", "line " + i.ToString("D3") + " " + new string('x', 40));
        Assert.True(File.Exists(log.OldFilePath));
        Assert.True(new FileInfo(log.FilePath).Length <= 2048);
        Assert.True(new FileInfo(log.OldFilePath).Length <= 2048);
        Assert.Contains("line 099", Read(log.FilePath));
        Assert.DoesNotContain("line 000", Read(log.FilePath));
    }

    [Fact]
    public void LogResumesItsLengthAfterARestartAndSurvivesParallelWriters()
    {
        using var box = new LinkSandbox();
        string dir = box.Dir.Combine("link");
        new LinkLog(dir).Write("kde", "first");
        var log = new LinkLog(dir);
        Parallel.For(0, 200, i => log.Write("kde", "p" + i));
        string[] lines = Read(log.FilePath).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(201, lines.Length);
        Assert.All(lines, l => Assert.Contains("[kde]", l));
    }

    [Fact]
    public void LogNeverThrowsAndClipsHostileFields()
    {
        using var box = new LinkSandbox();
        string blocked = box.Dir.Combine("not-a-dir");
        File.WriteAllText(blocked, "x");
        new LinkLog(Path.Combine(blocked, "sub")).Write("kde", "unwritable folder");
        string clipped = LinkLog.Clip("a\r\nb\u0007" + new string('z', 500), 20);
        Assert.DoesNotContain('\n', clipped);
        Assert.DoesNotContain('\r', clipped);
        Assert.True(clipped.Length <= 21);
    }

    [Fact]
    public async Task UnpairedPacketsParseErrorsAndSkewAreLoggedWithTheirDropReason()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await phone.SendAsync(new KdePacket("kdeconnect.share.request", new JsonObject { ["filename"] = "photo.jpg" }) { PayloadSize = 1234, PayloadPort = 1739 });
        await phone.Ssl.WriteAsync(Encoding.UTF8.GetBytes("this is not json\n"));
        await phone.SendPairAsync(new JsonObject { ["pair"] = true, ["timestamp"] = 1_000_000L });
        await LinkSandbox.WaitUntil(() => LogOf(pc).Contains("clock skew"));
        string log = LogOf(pc);
        Assert.Contains("kdeconnect.share.request from " + phone.Id + " DROPPED: device not paired", log);
        Assert.Contains("filename=photo.jpg payloadSize=1234 payloadTransferInfo.port=1739", log);
        Assert.Contains("DROPPED: parse error", log);
        Assert.Contains("pair=true timestamp=1000000", log);
        Assert.Contains("clock skew", log);
        Assert.Contains("inbound TCP accepted", log);
        Assert.Contains("TLS role CLIENT", log);
        Assert.Contains("link " + phone.Id + " registered", log);
        Assert.Null(pc.Ctx.Prompts.Snapshot());
    }

    [Fact]
    public async Task PairingTransitionsAndPendingPairAreLogged_WithoutPrivateMaterial()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await phone.SendPairAsync(new JsonObject { ["pair"] = true, ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
        await LinkSandbox.WaitUntil(() => pc.Ctx.Prompts.Snapshot() != null);
        Assert.True(pc.Ctx.Prompts.Resolve(phone.Id, true));
        await LinkSandbox.WaitUntil(() => pc.Ctx.Store.Find(phone.Id) != null);
        await LinkSandbox.WaitUntil(() => LogOf(pc).Contains("pair persisted"));
        string log = LogOf(pc);
        Assert.Contains("pair state " + phone.Id + ": Unpaired -> Pending", log);
        Assert.Contains("pendingPair SET", log);
        Assert.Contains("user decision ACCEPT", log);
        Assert.Contains("pair persisted", log);
        Assert.Contains("pendingPair cleared", log);
        Assert.DoesNotContain("PRIVATE", log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToBase64String(LinkCertificates.PublicKey(phone.Cert)), log);
        Assert.DoesNotContain(pc.Ctx.Store.Find(phone.Id)!.CertSha256, log);
    }

    // Tâche C : le PC ouvre la connexion TCP (identité UDP du téléphone) et sert le TLS ; le téléphone, client TLS, doit être lu
    // exactement comme sur une liaison acceptée : demande d'association, puis fichier.
    [Fact]
    public async Task PcInitiatedLinkReadsPhonePairRequestAndFile()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var accept = phone.AcceptFromAsync(listener);
            var dev = await pc.Service.ConnectAsync(new IPEndPoint(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port), phone.Id);
            await accept.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotNull(dev);
            Assert.True(dev!.Conn!.Initiated);
            await phone.SendPairAsync(new JsonObject { ["pair"] = true, ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
            await LinkSandbox.WaitUntil(() => pc.Ctx.Prompts.Snapshot() != null);
            Assert.True(pc.Ctx.Prompts.Resolve(phone.Id, true));
            Assert.NotNull(await phone.ReadAsync("kdeconnect.pair"));
            await LinkSandbox.WaitUntil(() => pc.Ctx.Store.Find(phone.Id) != null);
            byte[] data = new byte[50_000];
            new Random(5).NextBytes(data);
            Assert.NotNull(await phone.ShareAsync("pc-initiated.bin", data, data.Length));
            await LinkSandbox.WaitUntil(() => pc.Ctx.Transfers.LastReceived != null);
            Assert.Equal(data, File.ReadAllBytes(Path.Combine(pc.Ctx.Inbox, "pc-initiated.bin")));
            string log = LogOf(pc);
            Assert.Contains("outbound TCP connect to", log);
            Assert.Contains("TLS role SERVER", log);
            Assert.Contains("payload TCP connect to", log);
            Assert.Contains("receive file done: 50000 bytes", log);
        }
        finally { listener.Stop(); }
    }

    // ---- état réseau ----

    static LinkService Service(LinkSandbox box, Func<LinkLog, LinkNetworkState> probe) => new(new LinkOptions
    {
        DataDir = box.Dir.Path, WatchNetwork = false, Inbox = () => box.Dir.Combine("inbox"), NetworkProbe = probe,
        Kde = new KdeOptions { Port = 0, Discovery = false },
        LocalSend = new PanneauxGlass.Link.LocalSend.LocalSendOptions { Port = 0, Discovery = false }
    }, a => a(), () => { }, (_, _) => { });

    [Fact]
    public void SnapshotCarriesANetworkObjectEvenWhileDisabled()
    {
        using var box = new LinkSandbox();
        using var service = Service(box, _ => new LinkNetworkState(true, false));
        var net = service.Snapshot()["network"]!.AsObject();
        Assert.False(net["publicProfile"]!.GetValue<bool>());
        Assert.Null(net["firewallRule"]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task EnablingLinkPublishesTheProbedNetworkState(bool publicProfile, bool rule)
    {
        using var box = new LinkSandbox();
        using var service = Service(box, _ => new LinkNetworkState(publicProfile, rule));
        service.SetEnabled(true);
        await LinkSandbox.WaitUntil(() => service.Snapshot()["network"]!["firewallRule"] != null);
        var net = service.Snapshot()["network"]!.AsObject();
        Assert.Equal(publicProfile, net["publicProfile"]!.GetValue<bool>());
        Assert.Equal(rule, net["firewallRule"]!.GetValue<bool>());
        string log = Read(Path.Combine(box.Dir.Path, "link", "link.log"));
        Assert.Contains("Link running", log);
        service.SetEnabled(false);
        Assert.Null(service.Snapshot()["network"]!["firewallRule"]);
    }

    [Fact]
    public async Task UnknownFirewallStateStaysNull()
    {
        using var box = new LinkSandbox();
        using var service = Service(box, _ => new LinkNetworkState(true, null));
        service.SetEnabled(true);
        await LinkSandbox.WaitUntil(() => service.Snapshot()["network"]!["publicProfile"]!.GetValue<bool>());
        Assert.Null(service.Snapshot()["network"]!["firewallRule"]);
    }

    [Theory]
    [InlineData("1716", true)]
    [InlineData("1714-1764", true)]
    [InlineData("80,1716,443", true)]
    [InlineData("*", true)]
    [InlineData("1717-1764", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void RulePortsAreMatchedByNumberRangeAndWildcard(string? ports, bool expected)
        => Assert.Equal(expected, LinkNetwork.CoversPort(ports, 1716));

    [Fact]
    public void TheRealProbeIsReadOnlyAndNeverThrows()
    {
        using var box = new LinkSandbox();
        var state = LinkNetwork.Probe(new LinkLog(box.Dir.Combine("link")), exePath: @"C:\definitely\not\here\Winlestia.exe");
        Assert.Contains("publicProfile=" + (state.PublicProfile ? "True" : "False"), Read(Path.Combine(box.Dir.Path, "link", "link.log")));
        Assert.Contains("[network]", Read(Path.Combine(box.Dir.Path, "link", "link.log")));
    }
}

public class LinkPersistenceTests
{
    static string Json(KdePeer pc) => File.ReadAllText(Path.Combine(pc.Ctx.Store.Dir, "link.json"));

    [Fact]
    public async Task PhoneInitiatedPairingIsWrittenToLinkJson()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await phone.SendPairAsync(new JsonObject { ["pair"] = true, ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
        await LinkSandbox.WaitUntil(() => pc.Ctx.Prompts.Snapshot() != null);
        Assert.True(pc.Ctx.Prompts.Resolve(phone.Id, true));
        await LinkSandbox.WaitUntil(() => Json(pc).Contains(phone.Id));
        var again = new LinkStore(pc.Ctx.Store.Dir);
        Assert.NotNull(again.Find(phone.Id));
        Assert.False(string.IsNullOrEmpty(again.Find(phone.Id)!.CertSha256));
    }

    [Fact]
    public async Task PcInitiatedPairingIsWrittenToLinkJson()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await phone.SendAsync(new KdePacket("kdeconnect.battery", new JsonObject()));
        await LinkSandbox.WaitUntil(() => pc.Service.Find(phone.Id)?.Conn != null);
        await pc.Service.RequestPairAsync(phone.Id);
        Assert.NotNull(await phone.ReadAsync("kdeconnect.pair"));
        await phone.SendPairAsync(new JsonObject { ["pair"] = true });
        await LinkSandbox.WaitUntil(() => Json(pc).Contains(phone.Id));
        Assert.NotNull(new LinkStore(pc.Ctx.Store.Dir).Find(phone.Id));
    }

    [Fact]
    public async Task PhoneRequestCrossingOurRequestCountsAsAcceptance()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await phone.SendAsync(new KdePacket("kdeconnect.battery", new JsonObject()));
        await LinkSandbox.WaitUntil(() => pc.Service.Find(phone.Id)?.Conn != null);
        await pc.Service.RequestPairAsync(phone.Id);
        await phone.SendPairAsync(new JsonObject { ["pair"] = true, ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
        await LinkSandbox.WaitUntil(() => Json(pc).Contains(phone.Id));
    }

    [Fact]
    public async Task NonPairPacketFromAnUnpairedDeviceGetsOnePairFalseReply()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await phone.SendAsync(new KdePacket("kdeconnect.share.request", new JsonObject { ["filename"] = "a.txt" }) { PayloadSize = 1, PayloadPort = 1739 });
        var reply = await phone.ReadAsync("kdeconnect.pair");
        Assert.NotNull(reply);
        Assert.False(reply!.Flag("pair"));
        await phone.SendAsync(new KdePacket("kdeconnect.ping", new JsonObject()));
        await phone.SendAsync(new KdePacket("kdeconnect.ping", new JsonObject()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => phone.ReadAsync("kdeconnect.pair", 800));
        string log = File.ReadAllText(Path.Combine(pc.Ctx.Store.Dir, "link.log"));
        Assert.Contains("desync", log);
    }

    [Fact]
    public async Task PairedPhoneAnsweringImmediatelyCompletesOurRequest()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await phone.SendAsync(new KdePacket("kdeconnect.battery", new JsonObject()));
        await LinkSandbox.WaitUntil(() => pc.Service.Find(phone.Id)?.Conn != null);
        var ask = pc.Service.RequestPairAsync(phone.Id);
        await phone.SendPairAsync(new JsonObject { ["pair"] = true });
        await ask;
        await LinkSandbox.WaitUntil(() => pc.Service.Find(phone.Id)!.Machine.IsPaired);
        await LinkSandbox.WaitUntil(() => Json(pc).Contains(phone.Id));
    }

    [Fact]
    public async Task AcceptanceArrivingOnANewLinkCompletesOurRequest()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var first = new FakePhone();
        await first.ConnectToAsync(pc.Service.TcpPort);
        await first.SendAsync(new KdePacket("kdeconnect.battery", new JsonObject()));
        await LinkSandbox.WaitUntil(() => pc.Service.Find(first.Id)?.Conn != null);
        await pc.Service.RequestPairAsync(first.Id);
        Assert.NotNull(await first.ReadAsync("kdeconnect.pair"));
        first.Tcp.Dispose();
        await LinkSandbox.WaitUntil(() => pc.Service.Find(first.Id)?.Conn == null);
        using var second = new FakePhone(first.Id, first.Cert);
        await second.ConnectToAsync(pc.Service.TcpPort);
        await second.SendPairAsync(new JsonObject { ["pair"] = true });
        await LinkSandbox.WaitUntil(() => Json(pc).Contains(first.Id));
    }

    [Fact]
    public async Task ImpostorCannotTakeOverOurPendingRequestAfterTheLinkDrops()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var first = new FakePhone();
        await first.ConnectToAsync(pc.Service.TcpPort);
        await first.SendAsync(new KdePacket("kdeconnect.battery", new JsonObject()));
        await LinkSandbox.WaitUntil(() => pc.Service.Find(first.Id)?.Conn != null);
        await pc.Service.RequestPairAsync(first.Id);
        Assert.NotNull(await first.ReadAsync("kdeconnect.pair"));
        first.Tcp.Dispose();
        await LinkSandbox.WaitUntil(() => pc.Service.Find(first.Id)?.Conn == null);
        using var impostor = new FakePhone(first.Id);
        try
        {
            await impostor.ConnectToAsync(pc.Service.TcpPort);
            await impostor.SendPairAsync(new JsonObject { ["pair"] = true });
        }
        catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException or System.Net.Sockets.SocketException) { }
        await Task.Delay(500);
        Assert.Null(pc.Ctx.Store.Find(first.Id));
        Assert.NotEqual(PairState.Paired, pc.Service.Find(first.Id)!.Machine.State);
        Assert.Null(pc.Service.Find(first.Id)!.Conn);
        Assert.DoesNotContain(first.Id, Json(pc));
    }

    [Fact]
    public async Task BatteryDuringOurRequestDoesNotTriggerTheDesyncReply()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await phone.SendAsync(new KdePacket("kdeconnect.battery", new JsonObject()));
        await LinkSandbox.WaitUntil(() => pc.Service.Find(phone.Id)?.Conn != null);
        // Non associé et sans demande : une seule réponse pair:false.
        Assert.False((await phone.ReadAsync("kdeconnect.pair"))!.Flag("pair"));
        await pc.Service.RequestPairAsync(phone.Id);
        Assert.True((await phone.ReadAsync("kdeconnect.pair"))!.Flag("pair"));
        await phone.SendAsync(new KdePacket("kdeconnect.battery", new JsonObject()));
        await Task.Delay(400);
        Assert.Equal(PairState.Requested, pc.Service.Find(phone.Id)!.Machine.State);
    }
}
