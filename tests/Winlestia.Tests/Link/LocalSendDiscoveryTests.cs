// Winlestia Link : découverte LocalSend (filtre des interfaces, forme de l'annonce, client register contre un serveur TLS local
// auto-signé).
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PanneauxGlass.Link;
using PanneauxGlass.Link.LocalSend;
namespace Winlestia.Tests.Link;

public class LocalSendDiscoveryTests
{
    static NicSnapshot Nic(string name, string desc, NetworkInterfaceType type, string ip, bool gateway = true, bool up = true,
        int prefix = 24)
        => new(name, desc, type, up, true, gateway, new[] { (IPAddress.Parse(ip), prefix) });

    [Fact]
    public void OnlyRealLanInterfacesWithGatewayAreKept()
    {
        var kept = LocalSendInterfaces.Filter(new[]
        {
            Nic("Wi-Fi", "Intel Wi-Fi 6", NetworkInterfaceType.Wireless80211, "192.168.1.69"),
            Nic("Ethernet", "Realtek PCIe", NetworkInterfaceType.Ethernet, "10.0.0.5", up: false),
            Nic("Ethernet 2", "VirtualBox Host-Only Ethernet Adapter", NetworkInterfaceType.Ethernet, "192.168.56.1", gateway: false),
            Nic("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet, "172.17.112.1"),
            Nic("VPN", "WireGuard Tunnel", NetworkInterfaceType.Ethernet, "10.8.0.2"),
            Nic("Loopback", "Software Loopback", NetworkInterfaceType.Loopback, "127.0.0.1"),
            Nic("Tunnel", "Teredo", NetworkInterfaceType.Tunnel, "192.0.0.2"),
            Nic("APIPA", "Ethernet", NetworkInterfaceType.Ethernet, "169.254.3.4"),
        });
        var only = Assert.Single(kept);
        Assert.Equal("192.168.1.69", only.Address.ToString());
    }

    [Fact]
    public void PeerSubnetPicksMatchingInterface()
    {
        var ifaces = new List<LanInterface> { new("Eth", IPAddress.Parse("10.0.0.5"), 24),
            new("Wi-Fi", IPAddress.Parse("192.168.1.69"), 24) };
        Assert.Equal("Wi-Fi", LocalSendInterfaces.For(ifaces, IPAddress.Parse("192.168.1.167"))!.Name);
        Assert.Null(LocalSendInterfaces.For(ifaces, IPAddress.Parse("172.16.0.9")));
    }

    [Fact]
    public void AnnounceJsonHasProtocolShape()
    {
        using var box = new LinkSandbox();
        using var svc = new LocalSendService(box.Context("ls"), new LocalSendOptions { Port = 0, Discovery = false });
        svc.Start();
        var announce = svc.Info(true);
        Assert.True((bool)announce["announce"]!);
        Assert.Equal("https", (string?)announce["protocol"]);
        Assert.Equal("2.0", (string?)announce["version"]);
        Assert.Equal(svc.TcpPort, (int)announce["port"]!);
        Assert.Equal(svc.Fingerprint, (string?)announce["fingerprint"]);
        Assert.False((bool)announce["download"]!);
        foreach (var key in new[] { "alias", "deviceModel", "deviceType" })
            Assert.False(string.IsNullOrEmpty((string?)announce[key]));
        Assert.False((bool)svc.Info(false)["announce"]!);
        Assert.Null(svc.Info()["announce"]);
    }

    // Serveur HTTPS minimal : répond 200 à POST /api/localsend/v2/register, avec un certificat auto-signé.
    static async Task<(int Port, Task<string> Body, TcpListener L, IDisposable Cert,
        string Fp)> StartServer(SslProtocols protocols = SslProtocols.None, bool requireClientCert = false)
    {
        var cert = LinkCertificates.Create("CN=LocalSend Test");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var body = Task.Run(async () =>
        {
            using var tcp = await listener.AcceptTcpClientAsync();
            using var tls = new SslStream(tcp.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = cert,
                EnabledSslProtocols = protocols, ClientCertificateRequired = requireClientCert,
                RemoteCertificateValidationCallback = (_, c, _, _) => !requireClientCert || c != null });
            var buf = new byte[8192];
            var sb = new StringBuilder();
            while (!sb.ToString().Contains("\r\n\r\n"))
                sb.Append(Encoding.UTF8.GetString(buf, 0, await tls.ReadAsync(buf)));
            string head = sb.ToString();
            int len = int.Parse(System.Text.RegularExpressions.Regex.Match(head, @"Content-Length: (\d+)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value);
            string rest = head[(head.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..];
            while (Encoding.UTF8.GetByteCount(rest) < len)
                rest += Encoding.UTF8.GetString(buf, 0, await tls.ReadAsync(buf));
            await tls.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}"));
            await tls.FlushAsync();
            return head.Split("\r\n")[0] + "\n" + rest;
        });
        await Task.CompletedTask;
        return (((IPEndPoint)listener.LocalEndpoint).Port, body, listener, cert, LinkCertificates.Fingerprint(cert));
    }

    [Fact]
    public async Task RegisterPostsInfoToSelfSignedServer()
    {
        using var mine = LinkCertificates.Create("CN=LocalSend User");
        var (port, body, listener, cert, fp) = await StartServer();
        try
        {
            string json = new JsonObject { ["alias"] = "PC", ["fingerprint"] = "abc" }.ToJsonString();
            var result = await LocalSendRegister.PostAsync(IPAddress.Loopback, port, json, fp, mine, CancellationToken.None);
            Assert.True(result.Ok, result.Reason);
            string seen = await body.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.StartsWith("POST /api/localsend/v2/register HTTP/1.1", seen);
            Assert.Contains("\"alias\":\"PC\"", seen);
        }
        finally { listener.Stop(); cert.Dispose(); }
    }

    [Fact]
    public async Task RegisterRejectsWrongFingerprint()
    {
        using var mine = LinkCertificates.Create("CN=LocalSend User");
        var (port, _, listener, cert, _) = await StartServer();
        try
        {
            var result = await LocalSendRegister.PostAsync(IPAddress.Loopback, port, "{}", new string('0', 64), mine,
                CancellationToken.None);
            Assert.False(result.Ok);
            Assert.Contains("fingerprint mismatch", result.Reason);
        }
        finally { listener.Stop(); cert.Dispose(); }
    }

    // Le téléphone exige un certificat client (journaux : « message reçu inattendu ou formaté de façon incorrecte »).
    [Theory]
    [InlineData(SslProtocols.None)]
    [InlineData(SslProtocols.Tls12)]
    public async Task RegisterPresentsOurCertificateWhenThePhoneRequiresOne(SslProtocols protocols)
    {
        var (port, body, listener, cert, fp) = await StartServer(protocols, requireClientCert: true);
        using var mine = LinkCertificates.Create("CN=LocalSend User");
        using var limit = new System.Threading.CancellationTokenSource(10000);
        var result = await LocalSendRegister.PostAsync(IPAddress.Loopback, port, "{}", fp, mine, limit.Token);
        Assert.True(result.Ok, result.Reason);
        await body;
        listener.Stop();
        cert.Dispose();
    }

    [Fact]
    public async Task RegisterReportsRefusedConnectionWithoutThrowing()
    {
        using var mine = LinkCertificates.Create("CN=LocalSend User");
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        var result = await LocalSendRegister.PostAsync(IPAddress.Loopback, port, "{}", "x", mine, CancellationToken.None);
        Assert.False(result.Ok);
        Assert.False(string.IsNullOrEmpty(result.Reason));
    }
}
