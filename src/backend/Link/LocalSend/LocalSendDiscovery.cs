// language: C# 12, file: LocalSendDiscovery.cs, target: Windows 11 / .NET 8, LocalSend v2 (choix des interfaces LAN, client register HTTPS)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace PanneauxGlass.Link.LocalSend;

// Photo d'une interface réseau (testable sans carte réseau réelle).
internal sealed record NicSnapshot(string Name, string Description, NetworkInterfaceType Type, bool Up, bool Multicast, bool HasGateway,
    IReadOnlyList<(IPAddress Address, int Prefix)> V4);

internal sealed record LanInterface(string Name, IPAddress Address, int Prefix);

internal static class LocalSendInterfaces
{
    static readonly string[] Virtual = { "virtual", "hyper-v", "vmware", "vethernet", "tap-", "vpn", "wireguard", "tailscale", "zerotier",
        "wsl", "docker", "loopback", "pseudo", "bluetooth", "npcap", "tunnel", "openvpn", "nordlynx", "proton" };

    // Seules les vraies interfaces LAN actives (Wi-Fi / Ethernet avec une passerelle) reçoivent et envoient la découverte.
    internal static List<LanInterface> Filter(IEnumerable<NicSnapshot> nics)
    {
        var list = new List<LanInterface>();
        foreach (var n in nics)
        {
            if (!n.Up || !n.Multicast || !n.HasGateway)
                continue;
            if (n.Type is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet
                or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx))
                continue;
            string text = (n.Name + " " + n.Description).ToLowerInvariant();
            if (Virtual.Any(text.Contains))
                continue;
            foreach (var (address, prefix) in n.V4)
            {
                if (IPAddress.IsLoopback(address) || address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                    continue;
                list.Add(new LanInterface(n.Name, address, prefix));
            }
        }
        return list;
    }

    internal static List<LanInterface> Current()
    {
        var snaps = new List<NicSnapshot>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                var props = nic.GetIPProperties();
                bool gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork
                    && !g.Address.Equals(IPAddress.Any));
                var v4 = props.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => (a.Address, a.PrefixLength)).ToList();
                snaps.Add(new NicSnapshot(nic.Name, nic.Description, nic.NetworkInterfaceType,
                    nic.OperationalStatus == OperationalStatus.Up,
                    nic.SupportsMulticast, gateway, v4));
            }
        }
        catch (NetworkInformationException) { }
        return Filter(snaps);
    }

    // Interface dont le sous-réseau contient l'adresse ; à défaut, aucune (l'appelant retombe alors sur toutes les interfaces).
    internal static LanInterface? For(IEnumerable<LanInterface> ifaces, IPAddress peer)
    {
        foreach (var i in ifaces)
        {
            if (SameSubnet(i.Address, i.Prefix, peer))
                return i;
        }
        return null;
    }

    internal static bool SameSubnet(IPAddress a, int prefix, IPAddress b)
    {
        if (a.AddressFamily != AddressFamily.InterNetwork || b.AddressFamily != AddressFamily.InterNetwork || prefix is < 1 or > 32)
            return false;
        uint x = ToUInt(a), y = ToUInt(b), mask = prefix == 32 ? uint.MaxValue : ~(uint.MaxValue >> prefix);
        return (x & mask) == (y & mask);
    }

    static uint ToUInt(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }
}

// Client de la route POST /api/localsend/v2/register. Certificat auto-signé du téléphone : on vérifie l'empreinte annoncée (SHA-256 du
// DER).
internal static class LocalSendRegister
{
    internal readonly record struct Result(bool Ok, string Reason);

    internal static async Task<Result> PostAsync(IPAddress ip, int port, string json, string pinnedFingerprint, X509Certificate2 mine,
        CancellationToken ct)
    {
        // 1re tentative : protocoles par défaut du système. Si la poignée de main TLS échoue (connexion fermée, déchiffrement), 2e
        // tentative en TLS 1.2 seul
        // (interopérabilité SChannel TLS 1.3 / serveur Dart du téléphone).
        var first = await TryAsync(ip, port, json, pinnedFingerprint, mine, SslProtocols.None, ct).ConfigureAwait(false);
        if (first.Ok || !first.Handshake || ct.IsCancellationRequested)
            return first;
        var second = await TryAsync(ip, port, json, pinnedFingerprint, mine, SslProtocols.Tls12, ct).ConfigureAwait(false);
        return second.Ok ? second : new Result(false, first.Reason + " | tls1.2 retry: " + second.Reason);
    }

    readonly record struct Attempt(bool Ok, bool Handshake, string Reason)
    {
        public static implicit operator Result(Attempt a) => new(a.Ok, a.Reason);
    }

    static async Task<Attempt> TryAsync(IPAddress ip, int port, string json, string pinned, X509Certificate2 mine,
        SslProtocols protocols, CancellationToken ct)
    {
        string mismatch = "";
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.Zero
        };
        handler.SslOptions = new SslClientAuthenticationOptions
        {
            EnabledSslProtocols = protocols,
            // LocalSend peut exiger un certificat client ; sans lui la poignée de main échoue.
            LocalCertificateSelectionCallback = (_, _, _, _, _) => mine,
            RemoteCertificateValidationCallback = (_, c, _, _) =>
            {
                if (c == null)
                    return false;
                string fp = LinkCertificates.Fingerprint(c);
                if (string.Equals(fp, pinned, StringComparison.OrdinalIgnoreCase))
                    return true;
                mismatch = "fingerprint mismatch (cert " + fp[..Math.Min(8, fp.Length)] + " announced "
                    + pinned[..Math.Min(8, pinned.Length)] + ")";
                return false;
            }
        };
        try
        {
            using var http = new HttpClient(handler, true) { Timeout = Timeout.InfiniteTimeSpan };
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            string host = ip.AddressFamily == AddressFamily.InterNetworkV6 ? "[" + ip + "]" : ip.ToString();
            using var request = new HttpRequestMessage(HttpMethod.Post,
                "https://" + host + ":" + port + "/api/localsend/v2/register")
            {
                Content = content
            };
            request.Version = HttpVersion.Version11;
            request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return new Attempt(true, false, "HTTP " + (int)response.StatusCode);
            return new Attempt(false, false, "HTTP " + (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or AuthenticationException)
        {
            if (mismatch.Length > 0)
                return new Attempt(false, false, mismatch);
            Exception root = ex;
            string chain = ex.GetType().Name;
            while (root.InnerException != null)
            {
                root = root.InnerException;
                chain += ">" + root.GetType().Name;
            }
            bool handshake = ex is not OperationCanceledException && root is IOException or AuthenticationException or System.ComponentModel
                .Win32Exception;
            string tls = protocols == SslProtocols.None ? "tls=default" : "tls=" + protocols;
            return new Attempt(false, handshake, tls + " " + chain + ": " + LinkLog.Clip(root.Message, 90));
        }
    }
}
