// Winlestia Link : un faux téléphone Android (TLS manuel, protocole 8) face au service : association venue du téléphone,
// réception de fichiers (rôles TLS, certificat mutuel), liaison qui survit au silence, appareil perdu mais listé, retour.
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PanneauxGlass.Link;
using PanneauxGlass.Link.KdeConnect;
namespace Winlestia.Tests.Link;

internal sealed class FakePhone : IDisposable
{
    internal string Id { get; private set; } = "phone" + Guid.NewGuid().ToString("N");
    internal X509Certificate2 Cert { get; }
    internal TcpClient Tcp = null!;
    internal SslStream Ssl = null!;
    LineReader reader = null!;

    internal FakePhone(string? id = null, X509Certificate2? cert = null)
    {
        if (id != null)
            Id = id;
        Cert = cert != null ? new X509Certificate2(cert) : null!;
        Cert ??= LinkCertificates.Create("CN=" + Id + ", O=KDE, OU=KDE Connect");
    }

    // Le téléphone ouvre la connexion TCP : il est donc le serveur TLS.
    internal async Task ConnectToAsync(int port)
    {
        Tcp = new TcpClient();
        await Tcp.ConnectAsync(IPAddress.Loopback, port);
        var stream = Tcp.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(KdeIdentity.Build(Id, "Pixel", 1716).ToLine()));
        await ServeTlsAsync(stream);
    }

    // Le PC ouvre la connexion (identité UDP reçue) : le téléphone écoute et devient le client TLS.
    internal async Task AcceptFromAsync(TcpListener listener)
    {
        Tcp = await listener.AcceptTcpClientAsync();
        var stream = Tcp.GetStream();
        await LineReader.ReadPlainLineAsync(stream, 16384, CancellationToken.None);
        Ssl = new SslStream(stream, false);
        await Ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "kdeconnect", ClientCertificates = new X509CertificateCollection { Cert },
            RemoteCertificateValidationCallback = (_, _, _, _) => true
        });
        await FinishAsync();
    }

    async Task ServeTlsAsync(Stream stream)
    {
        Ssl = new SslStream(stream, false);
        await Ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
        {
            ServerCertificate = Cert, ClientCertificateRequired = true,
            RemoteCertificateValidationCallback = (_, _, _, _) => true
        });
        await FinishAsync();
    }

    async Task FinishAsync()
    {
        reader = new LineReader(Ssl);
        await Ssl.WriteAsync(Encoding.UTF8.GetBytes(KdeIdentity.Build(Id, "Pixel", 1716).ToLine()));
        Assert.NotNull(await reader.ReadLineAsync(65536, CancellationToken.None));
    }

    internal async Task SendAsync(KdePacket p) => await Ssl.WriteAsync(Encoding.UTF8.GetBytes(p.ToLine()));

    internal Task SendPairAsync(JsonObject body) => SendAsync(new KdePacket("kdeconnect.pair", body));

    internal async Task<KdePacket?> ReadAsync(string type, int ms = 5000)
    {
        using var cts = new CancellationTokenSource(ms);
        while (true)
        {
            string? line = await reader.ReadLineAsync(1 << 20, cts.Token);
            if (line == null)
                return null;
            var p = KdePacket.TryParse(line);
            if (p != null && p.Type == type)
                return p;
        }
    }

    // Envoie un fichier comme Android : le téléphone écoute et sert le TLS ; rend le certificat présenté par le PC.
    internal async Task<byte[]?> ShareAsync(string name, byte[] data, long? declared, bool omitSize = false)
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try
        {
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            var p = new KdePacket("kdeconnect.share.request", new JsonObject { ["filename"] = name, ["numberOfFiles"] = 1 })
            { PayloadPort = port, PayloadSize = omitSize ? null : declared };
            await SendAsync(p);
            using var cts = new CancellationTokenSource(8000);
            using var c = await l.AcceptTcpClientAsync(cts.Token);
            byte[]? presented = null;
            using var ssl = new SslStream(c.GetStream(), false);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = Cert, ClientCertificateRequired = true,
                RemoteCertificateValidationCallback = (_, cert, _, _) => { presented = cert == null ? null : new X509Certificate2(cert).PublicKey.ExportSubjectPublicKeyInfo(); return cert != null; }
            }, cts.Token);
            await ssl.WriteAsync(data, cts.Token);
            await ssl.FlushAsync(cts.Token);
            await ssl.ShutdownAsync();
            return presented;
        }
        finally { l.Stop(); }
    }

    public void Dispose()
    {
        try { Ssl?.Dispose(); } catch (Exception) { }
        try { Tcp?.Dispose(); } catch (Exception) { }
        Cert.Dispose();
    }
}

public class KdePhoneTests
{
    static async Task PairAsync(KdePeer pc, FakePhone phone)
    {
        await phone.SendPairAsync(new JsonObject { ["pair"] = true, ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
        await LinkSandbox.WaitUntil(() => pc.Ctx.Prompts.Snapshot() != null);
        Assert.True(pc.Ctx.Prompts.Resolve(phone.Id, true));
        Assert.NotNull(await phone.ReadAsync("kdeconnect.pair"));
        await LinkSandbox.WaitUntil(() => pc.Ctx.Store.Find(phone.Id) != null);
    }

    [Theory]
    [InlineData("seconds")]
    [InlineData("milliseconds")]
    [InlineData("absent")]
    public async Task PhoneInitiatedPairingRaisesAPromptAndNeverAutoAccepts(string kind)
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long? ts = kind switch { "seconds" => now, "milliseconds" => now * 1000 + 123, _ => null };
        var body = new JsonObject { ["pair"] = true };
        if (ts != null)
            body["timestamp"] = ts;
        await phone.SendPairAsync(body);
        await LinkSandbox.WaitUntil(() => pc.Ctx.Prompts.Snapshot() != null);
        var prompt = pc.Ctx.Prompts.Snapshot()!.AsObject();
        Assert.Equal(phone.Id, (string?)prompt["deviceId"]);
        string expected = KdeCodes.Verification(pc.Service.PublicKey, LinkCertificates.PublicKey(phone.Cert), ts);
        Assert.Equal(8, ((string?)prompt["code"])!.Length);
        Assert.Equal(expected, (string?)prompt["code"]);
        Assert.Null(pc.Ctx.Store.Find(phone.Id));
        Assert.Contains(pc.Notes, n => n.StartsWith("Winlestia Link"));
        Assert.True(pc.Ctx.Prompts.Resolve(phone.Id, true));
        Assert.NotNull(await phone.ReadAsync("kdeconnect.pair"));
        await LinkSandbox.WaitUntil(() => pc.Ctx.Store.Find(phone.Id) != null);
    }

    [Fact]
    public async Task LinkServiceSnapshotCarriesPendingPair()
    {
        using var box = new LinkSandbox();
        var service = new LinkService(new LinkOptions
        {
            DataDir = box.Dir.Path, WatchNetwork = false, Inbox = () => box.Dir.Combine("inbox"),
            Kde = new KdeOptions { Port = 0, Discovery = false },
            LocalSend = new PanneauxGlass.Link.LocalSend.LocalSendOptions { Port = 0, Discovery = false }
        }, a => a(), () => { }, (_, _) => { });
        using var _s = service;
        service.SetEnabled(true);
        await LinkSandbox.WaitUntil(() => service.Snapshot()["enabled"]!.GetValue<bool>() && service.Snapshot()["pendingPair"] == null
            && FindPort(service) > 0);
        using var phone = new FakePhone();
        await phone.ConnectToAsync(FindPort(service));
        await phone.SendPairAsync(new JsonObject { ["pair"] = true, ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
        await LinkSandbox.WaitUntil(() => service.Snapshot()["pendingPair"] != null);
        Assert.Equal(phone.Id, (string?)service.Snapshot()["pendingPair"]!["deviceId"]);
        Assert.Equal(8, ((string?)service.Snapshot()["pendingPair"]!["code"])!.Length);
    }

    static int FindPort(LinkService s)
    {
        var k = (KdeConnectService?)typeof(LinkService).GetField("kde", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s);
        return k?.TcpPort ?? 0;
    }

    [Fact]
    public async Task PhoneFileArrivesWithClientTlsAndOurCertificate()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await PairAsync(pc, phone);
        byte[] data = new byte[200_000];
        new Random(3).NextBytes(data);
        var presented = await phone.ShareAsync("photo.jpg", data, data.Length);
        Assert.NotNull(presented);
        Assert.Equal(pc.Service.PublicKey, presented);
        string got = Path.Combine(pc.Ctx.Inbox, "photo.jpg");
        await LinkSandbox.WaitUntil(() => pc.Ctx.Transfers.LastReceived != null);
        Assert.Equal(data, File.ReadAllBytes(got));
        Assert.Contains(pc.Notes, n => n.Contains("photo.jpg"));
    }

    [Theory]
    [InlineData("minusOne")]
    [InlineData("missing")]
    public async Task UnknownPayloadSizeReadsUntilTheSenderCloses(string kind)
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await PairAsync(pc, phone);
        byte[] data = Encoding.UTF8.GetBytes(new string('x', 5000));
        await phone.ShareAsync("note.bin", data, -1, omitSize: kind == "missing");
        await LinkSandbox.WaitUntil(() => pc.Ctx.Transfers.LastReceived != null);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(pc.Ctx.Inbox, "note.bin")));
    }

    [Fact]
    public async Task SeveralFilesInARowAndTextAndUrlAreStored()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await PairAsync(pc, phone);
        await phone.SendAsync(new KdePacket("kdeconnect.share.request.update", new JsonObject { ["numberOfFiles"] = 2, ["totalPayloadSize"] = 6 }));
        await phone.ShareAsync("a.txt", new byte[] { 1, 2, 3 }, 3);
        await phone.ShareAsync("b.txt", new byte[] { 4, 5, 6 }, 3);
        await LinkSandbox.WaitUntil(() => File.Exists(Path.Combine(pc.Ctx.Inbox, "a.txt")) && File.Exists(Path.Combine(pc.Ctx.Inbox, "b.txt"))
            && new FileInfo(Path.Combine(pc.Ctx.Inbox, "b.txt")).Length == 3 && new FileInfo(Path.Combine(pc.Ctx.Inbox, "a.txt")).Length == 3);
        await phone.SendAsync(new KdePacket("kdeconnect.share.request", new JsonObject { ["text"] = "bonjour" }));
        await phone.SendAsync(new KdePacket("kdeconnect.share.request", new JsonObject { ["url"] = "https://example.org/x" }));
        await LinkSandbox.WaitUntil(() => File.Exists(Path.Combine(pc.Ctx.Inbox, "Texte.txt")) && File.Exists(Path.Combine(pc.Ctx.Inbox, "Lien.url")));
        Assert.Equal("bonjour", File.ReadAllText(Path.Combine(pc.Ctx.Inbox, "Texte.txt")));
        Assert.Contains("URL=https://example.org/x", File.ReadAllText(Path.Combine(pc.Ctx.Inbox, "Lien.url")));
    }

    [Fact]
    public async Task PairedConnectionHasNoIdleTimeoutAndKeepAlive()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc", tweak: o => o.UnpairedIdle = TimeSpan.FromMilliseconds(300));
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await PairAsync(pc, phone);
        // La demande d'association venait d'être lue sous le délai « non associé » : il ne doit plus rien couper.
        await Task.Delay(1200);
        var dev = pc.Service.Find(phone.Id)!;
        Assert.NotNull(dev.Conn);
        Assert.NotEqual(0, Convert.ToInt32(dev.Conn!.Tcp.Client.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive)!));
        await phone.ShareAsync("late.bin", new byte[] { 9 }, 1);
        await LinkSandbox.WaitUntil(() => File.Exists(Path.Combine(pc.Ctx.Inbox, "late.bin")));
    }

    [Fact]
    public async Task UnpairedConnectionStillTimesOut()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc", tweak: o => o.UnpairedIdle = TimeSpan.FromMilliseconds(300));
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await LinkSandbox.WaitUntil(() => pc.Service.Find(phone.Id) == null);
    }

    [Fact]
    public async Task DroppedPairedDeviceStaysListedUnreachableAndComesBack()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        var first = new FakePhone();
        await first.ConnectToAsync(pc.Service.TcpPort);
        await PairAsync(pc, first);
        await LinkSandbox.WaitUntil(() => pc.Service.Snapshot().Any(d => (bool?)d["reachable"] == true));
        first.Tcp.Dispose();
        await LinkSandbox.WaitUntil(() => pc.Service.Find(first.Id)!.Conn == null);
        var row = pc.Service.Snapshot().Single(d => (string?)d["id"] == first.Id);
        Assert.True((bool)row["paired"]!);
        Assert.False((bool)row["reachable"]!);
        // Le même téléphone se reconnecte (autre socket, même certificat) : il est de nouveau joignable, toujours associé.
        var again = new FakePhone(first.Id, first.Cert);
        await again.ConnectToAsync(pc.Service.TcpPort);
        await LinkSandbox.WaitUntil(() => pc.Service.Snapshot().Any(d => (string?)d["id"] == first.Id && (bool)d["reachable"]! && (bool)d["paired"]!));
        again.Dispose();
    }

    [Fact]
    public async Task UdpIdentityOfAPairedDeviceReconnectsIt()
    {
        using var box = new LinkSandbox();
        int udpPort;
        using (var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            udpPort = ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
        using var pc = new KdePeer(box, "pc", tweak: o => { o.Discovery = true; o.UdpPort = udpPort; });
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await PairAsync(pc, phone);
        phone.Tcp.Dispose();
        await LinkSandbox.WaitUntil(() => pc.Service.Find(phone.Id)!.Conn == null);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var again = new FakePhone(phone.Id, phone.Cert);
        var accept = again.AcceptFromAsync(listener);
        using var udp = new UdpClient();
        byte[] id = Encoding.UTF8.GetBytes(KdeIdentity.Build(phone.Id, "Pixel", ((IPEndPoint)listener.LocalEndpoint).Port).ToLine());
        await udp.SendAsync(id, id.Length, new IPEndPoint(IPAddress.Loopback, udpPort));
        await accept.WaitAsync(TimeSpan.FromSeconds(10));
        await LinkSandbox.WaitUntil(() => pc.Service.Find(phone.Id)!.Conn != null);
        listener.Stop();
    }

    [Fact]
    public async Task NewestConnectionReplacesTheOldOne()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var first = new FakePhone();
        await first.ConnectToAsync(pc.Service.TcpPort);
        await PairAsync(pc, first);
        using var second = new FakePhone(first.Id, first.Cert);
        await second.ConnectToAsync(pc.Service.TcpPort);
        Assert.Null(await first.ReadAsync("kdeconnect.never", 3000));
        Assert.NotNull(pc.Service.Find(first.Id)!.Conn);
        await second.SendAsync(new KdePacket("kdeconnect.ping"));
        await LinkSandbox.WaitUntil(() => pc.Notes.Count(n => n.StartsWith("Winlestia Link")) >= 2);
    }

    static async Task TryConnectAsync(FakePhone phone, int port)
    {
        try { await phone.ConnectToAsync(port); } catch (Exception ex) when (ex is IOException or AuthenticationException or InvalidOperationException or SocketException) { }
    }

    [Fact]
    public async Task ImpostorCannotTakeOverAPendingPairing()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await phone.SendPairAsync(new JsonObject { ["pair"] = true, ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
        await LinkSandbox.WaitUntil(() => pc.Ctx.Prompts.Snapshot() != null);
        string code = (string?)pc.Ctx.Prompts.Snapshot()!["code"]!;
        var original = pc.Service.Find(phone.Id)!.Conn;
        using var impostor = new FakePhone(phone.Id, LinkCertificates.Create("CN=evil"));
        await TryConnectAsync(impostor, pc.Service.TcpPort);
        try { await impostor.SendPairAsync(new JsonObject { ["pair"] = true }); } catch (Exception ex) when (ex is IOException or ObjectDisposedException or NullReferenceException) { }
        await Task.Delay(500);
        Assert.Same(original, pc.Service.Find(phone.Id)!.Conn);
        Assert.Null(pc.Ctx.Store.Find(phone.Id));
        Assert.False(pc.Service.Find(phone.Id)!.Machine.IsPaired);
        Assert.Equal(code, (string?)pc.Ctx.Prompts.Snapshot()!["code"]);
    }

    [Fact]
    public async Task ImpostorWithAnotherCertificateCannotReplaceAPairedLink()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await PairAsync(pc, phone);
        var original = pc.Service.Find(phone.Id)!.Conn;
        using var impostor = new FakePhone(phone.Id, LinkCertificates.Create("CN=evil"));
        await TryConnectAsync(impostor, pc.Service.TcpPort);
        await Task.Delay(500);
        Assert.Same(original, pc.Service.Find(phone.Id)!.Conn);
        Assert.Equal(LinkCertificates.Fingerprint(phone.Cert), pc.Ctx.Store.Find(phone.Id)!.CertSha256);
    }

    [Fact]
    public async Task ReplacedLinkNeitherSpeaksNorErasesTheNewPrompt()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        using var first = new FakePhone();
        await first.ConnectToAsync(pc.Service.TcpPort);
        using var second = new FakePhone(first.Id, first.Cert);
        await second.ConnectToAsync(pc.Service.TcpPort);
        await second.SendPairAsync(new JsonObject { ["pair"] = true, ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
        await LinkSandbox.WaitUntil(() => pc.Ctx.Prompts.Snapshot() != null);
        try { await first.SendPairAsync(new JsonObject { ["pair"] = true }); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        await Task.Delay(500);
        Assert.NotNull(pc.Ctx.Prompts.Snapshot());
        Assert.False(pc.Service.Find(first.Id)!.Machine.IsPaired);
    }

    [Fact]
    public async Task SpoofedUdpIdentityDoesNotDropALiveLink()
    {
        using var box = new LinkSandbox();
        int udpPort;
        using (var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            udpPort = ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
        using var pc = new KdePeer(box, "pc", tweak: o => { o.Discovery = true; o.UdpPort = udpPort; });
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await PairAsync(pc, phone);
        var live = pc.Service.Find(phone.Id)!.Conn;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var udp = new UdpClient();
        byte[] id = Encoding.UTF8.GetBytes(KdeIdentity.Build(phone.Id, "Pixel", ((IPEndPoint)listener.LocalEndpoint).Port).ToLine());
        await udp.SendAsync(id, id.Length, new IPEndPoint(IPAddress.Loopback, udpPort));
        await Task.Delay(700);
        Assert.False(listener.Pending());
        Assert.Same(live, pc.Service.Find(phone.Id)!.Conn);
        listener.Stop();
    }

    [Fact]
    public async Task UnknownSizePayloadIsCappedAndThePartialFileRemoved()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc");
        pc.Service.MaxUnknownPayload = 100_000;
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await PairAsync(pc, phone);
        try { await phone.ShareAsync("huge.bin", new byte[400_000], -1); } catch (Exception ex) when (ex is IOException or AuthenticationException) { }
        await LinkSandbox.WaitUntil(() => pc.Ctx.Transfers.Snapshot().Any(t => (string?)t!["error"] != null));
        Assert.False(File.Exists(Path.Combine(pc.Ctx.Inbox, "huge.bin")));
        Assert.Null(pc.Ctx.Transfers.LastReceived);
    }

    [Fact]
    public async Task LocallyUnpairedLinkIsWatchedAgainByTheIdleTimer()
    {
        using var box = new LinkSandbox();
        using var pc = new KdePeer(box, "pc", tweak: o => o.UnpairedIdle = TimeSpan.FromMilliseconds(300));
        using var phone = new FakePhone();
        await phone.ConnectToAsync(pc.Service.TcpPort);
        await PairAsync(pc, phone);
        await pc.Service.UnpairAsync(phone.Id);
        await LinkSandbox.WaitUntil(() => pc.Service.Find(phone.Id) == null);
    }
}
