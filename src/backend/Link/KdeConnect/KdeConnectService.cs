// language: C# 12, file: KdeConnectService.cs, target: Windows 11 / .NET 8, KDE Connect (protocole 8, LAN) écrit d'après la documentation publique
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
namespace PanneauxGlass.Link.KdeConnect;

internal sealed class KdeOptions
{
    internal int Port = 1716, PortMax = 1764, UdpPort = 1716;
    internal bool Discovery = true;
    internal TimeSpan PairTimeout = TimeSpan.FromSeconds(30);
    // 0 : port éphémère (tests).
    internal int PayloadPortStart = 1739, PayloadPortEnd = 1764;
    // Appareils non associés : bornes et inactivité maximale de lecture (pas de minuterie : jeton d'annulation sur la lecture).
    internal int MaxUnpairedConnections = 8, MaxUnpairedDevices = 16;
    internal TimeSpan UnpairedIdle = TimeSpan.FromSeconds(60);
    // Keepalive TCP (option de socket, pas une minuterie) : détecte une liaison morte sans jamais couper une liaison silencieuse.
    internal int KeepAliveSeconds = 30;
}

internal sealed class KdeDevice
{
    internal string Id = "", Name = "", Type = "phone";
    internal PairingMachine Machine = new(false);
    internal int? Battery;
    internal bool Charging;
    internal KdeConnection? Conn;
    internal bool Removed;
    // Empreinte du certificat de la liaison sur laquelle NOUS avons demandé l'association : seule cette identité peut y répondre.
    internal string? RequestedFp;
}

internal sealed class KdeConnection : IDisposable
{
    internal TcpClient Tcp = null!;
    internal SslStream Ssl = null!;
    internal LineReader Reader = null!;
    internal X509Certificate2? Peer;
    internal IPAddress Ip = IPAddress.None;
    internal bool Initiated;
    // Une seule réponse « pair:false » par liaison à un appareil que nous croyons non associé (resynchronisation).
    internal bool DesyncReplied;
    internal readonly SemaphoreSlim WriteGate = new(1, 1);
    internal readonly CancellationTokenSource Cts = new();
    internal readonly long Established = Environment.TickCount64;

    public void Dispose()
    {
        try { Cts.Cancel(); } catch (ObjectDisposedException) { }
        try { Ssl.Dispose(); } catch (Exception) { }
        try { Tcp.Dispose(); } catch (Exception) { }
    }
}

internal sealed class KdeConnectService : IDisposable
{
    const SslProtocols Protocols = SslProtocols.Tls12 | SslProtocols.Tls13;
    static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(15);
    readonly LinkContext ctx;
    readonly KdeOptions opt;
    readonly X509Certificate2 cert;
    readonly string deviceId, name;
    readonly ConcurrentDictionary<string, KdeDevice> devices = new();
    readonly HashSet<string> connecting = new();
    readonly SemaphoreSlim handshakes = new(8, 8);
    readonly OutboundGate outbound = new();
    readonly CancellationTokenSource cts = new();
    TcpListener? listener;
    Socket? udp;
    bool disposed;

    internal int TcpPort { get; private set; }
    internal string DeviceId => deviceId;
    internal byte[] PublicKey => LinkCertificates.PublicKey(cert);

    internal KdeConnectService(LinkContext ctx, KdeOptions options)
    {
        this.ctx = ctx;
        opt = options;
        deviceId = ctx.Store.DeviceId;
        name = LinkContext.SafeName(ctx.DeviceName, "Winlestia");
        cert = LinkCertificates.LoadOrCreate(Path.Combine(ctx.Store.Dir, "kdeconnect.pfx"),
            "CN=" + deviceId + ", O=KDE, OU=KDE Connect", c => c.Subject.Contains(deviceId, StringComparison.Ordinal));
        foreach (var p in ctx.Store.Paired)
            devices[p.Id] = new KdeDevice { Id = p.Id, Name = p.Name, Type = p.Type, Machine = new PairingMachine(true) };
    }

    // ---- journal de diagnostic (link.log) ----

    void L(string message) => ctx.Log.Write("kde", message);

    static string Tag(KdeDevice dev) => dev.Id + " \"" + LinkLog.Clip(dev.Name, 32) + "\"";

    // Champs courts d'un paquet : jamais le corps entier.
    internal static string Describe(KdePacket p) => p.Type switch
    {
        "kdeconnect.pair" => "pair=" + (p.Flag("pair") is bool b ? (b ? "true" : "false") : "?") + " timestamp=" + (p.Num("timestamp")?.ToString() ?? "-"),
        "kdeconnect.share.request" => "filename=" + (LinkLog.Clip(p.Str("filename"), 60) is { Length: > 0 } f ? f : "-")
            + " payloadSize=" + (p.PayloadSize?.ToString() ?? "-") + " payloadTransferInfo.port=" + (p.PayloadPort?.ToString() ?? "-")
            + (p.Str("text") != null ? " text" : "") + (p.Str("url") != null ? " url" : ""),
        _ => ""
    };

    static string Short(X509Certificate? c)
    {
        if (c == null)
            return "none";
        try { return LinkCertificates.Fingerprint(c)[..Math.Min(12, LinkCertificates.Fingerprint(c).Length)]; }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException) { return "?"; }
    }

    static string Subject(X509Certificate? c) => c == null ? "none" : LinkLog.Clip(c.Subject, 80);

    // ---- démarrage / arrêt ----

    internal void Start()
    {
        TcpPort = BindListener();
        L("start: TCP listener bound on 0.0.0.0:" + TcpPort + " deviceId=" + deviceId + " name=\"" + name + "\" discovery=" + opt.Discovery);
        _ = Task.Run(() => AcceptLoopAsync(cts.Token));
        if (!opt.Discovery)
            return;
        try
        {
            udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            udp.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.EnableBroadcast = true;
            udp.Bind(new IPEndPoint(IPAddress.Any, opt.UdpPort));
            var socket = udp;
            L("start: UDP bound on 0.0.0.0:" + opt.UdpPort);
            _ = Task.Run(() => UdpLoopAsync(socket, cts.Token));
        }
        catch (SocketException ex)
        {
            L("start: UDP " + opt.UdpPort + " bind FAILED (" + ex.SocketErrorCode + ") : phone broadcasts will not be received");
            Store.Log("Link: UDP " + opt.UdpPort + " indisponible (" + ex.SocketErrorCode + ")");
            udp?.Dispose();
            udp = null;
        }
        Announce();
    }

    int BindListener()
    {
        if (opt.Port == 0)
        {
            listener = new TcpListener(IPAddress.Any, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        for (int port = opt.Port; port <= opt.PortMax; port++)
        {
            try
            {
                listener = new TcpListener(IPAddress.Any, port);
                listener.Start();
                return port;
            }
            catch (SocketException ex) { L("start: TCP port " + port + " bind failed (" + ex.SocketErrorCode + ")"); }
        }
        L("start: no free TCP port in " + opt.Port + "-" + opt.PortMax);
        throw new IOException("Aucun port TCP libre pour KDE Connect (1714-1764).");
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        L("stop: service disposed");
        try { cts.Cancel(); } catch (ObjectDisposedException) { }
        try { listener?.Stop(); } catch (SocketException) { }
        udp?.Dispose();
        foreach (var d in devices.Values)
        {
            d.Conn?.Dispose();
            ctx.Prompts.Remove(d.Id);
        }
        cert.Dispose();
    }

    // ---- découverte ----

    internal void Announce()
    {
        if (!opt.Discovery || disposed)
            return;
        byte[] payload = Encoding.UTF8.GetBytes(KdeIdentity.Build(deviceId, name, TcpPort).ToLine());
        _ = Task.Run(() =>
        {
            foreach (var (local, broadcast) in BroadcastTargets())
            {
                try
                {
                    using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
                    if (local != null)
                        s.Bind(new IPEndPoint(local, 0));
                    s.SendTo(payload, new IPEndPoint(broadcast, opt.UdpPort));
                    L("udp identity sent from " + (local?.ToString() ?? "any") + " to " + broadcast + ":" + opt.UdpPort + " (tcpPort=" + TcpPort + ")");
                }
                catch (SocketException ex) { L("udp identity send FAILED from " + (local?.ToString() ?? "any") + " to " + broadcast + " (" + ex.SocketErrorCode + ")"); }
            }
        });
    }

    internal static List<(IPAddress? local, IPAddress broadcast)> BroadcastTargets()
    {
        var list = new List<(IPAddress?, IPAddress)> { (null, IPAddress.Broadcast) };
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null)
                        continue;
                    byte[] a = ua.Address.GetAddressBytes(), m = ua.IPv4Mask.GetAddressBytes();
                    for (int i = 0; i < 4; i++)
                        a[i] |= (byte)~m[i];
                    list.Add((ua.Address, new IPAddress(a)));
                }
            }
        }
        catch (NetworkInformationException) { }
        return list;
    }

    async Task UdpLoopAsync(Socket socket, CancellationToken ct)
    {
        var buffer = new byte[16384];
        EndPoint any = new IPEndPoint(IPAddress.Any, 0);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var r = await socket.ReceiveFromAsync(buffer.AsMemory(), SocketFlags.None, any, ct).ConfigureAwait(false);
                if (r.RemoteEndPoint is not IPEndPoint from || r.ReceivedBytes <= 0)
                    continue;
                var id = KdeIdentity.From(KdePacket.TryParse(Encoding.UTF8.GetString(buffer, 0, r.ReceivedBytes).Trim()));
                if (id != null && id.DeviceId == deviceId)
                    continue;
                if (id == null || id.TcpPort is < 1 or > 65535)
                {
                    L("udp from " + from + " IGNORED: " + (id == null ? "not a valid identity packet (" + r.ReceivedBytes + " bytes)" : "tcpPort out of range " + id.TcpPort));
                    continue;
                }
                L("udp identity received from " + from + " deviceId=" + id.DeviceId + " name=\"" + LinkLog.Clip(id.Name, 32) + "\" tcpPort=" + id.TcpPort + " protocolVersion=" + id.ProtocolVersion);
                // Un appareil non associé déjà connecté n'a rien à refaire ; un appareil associé qui ré-annonce a perdu ses
                // anciennes liaisons (changement de réseau, redémarrage de l'appli) : la nouvelle remplace l'ancienne.
                // Un paquet UDP n'est pas authentifié : il ne peut pas faire tomber une liaison vivante en boucle. Un appareil
                // associé n'est repris que si sa liaison actuelle a plus de 30 s (elle a pu mourir sans que nous le sachions).
                if (devices.TryGetValue(id.DeviceId, out var known) && known.Conn is { } live
                    && (!known.Machine.IsPaired || Environment.TickCount64 - live.Established < 30_000))
                {
                    L("udp " + id.DeviceId + " no connect: live link already exists (paired=" + known.Machine.IsPaired + ", age " + (Environment.TickCount64 - live.Established) / 1000 + "s)");
                    continue;
                }
                lock (connecting)
                    if (connecting.Contains(id.DeviceId))
                    {
                        L("udp " + id.DeviceId + " no connect: connection attempt already running");
                        continue;
                    }
                if (!outbound.TryEnter(from.Address))
                {
                    L("udp " + id.DeviceId + " no connect: outbound rate/concurrency gate refused " + from.Address);
                    continue;
                }
                lock (connecting)
                    if (!connecting.Add(id.DeviceId))
                    {
                        outbound.Leave();
                        continue;
                    }
                var target = new IPEndPoint(from.Address, id.TcpPort);
                _ = Task.Run(async () =>
                {
                    try { await ConnectAsync(target, id.DeviceId, id.ProtocolVersion).ConfigureAwait(false); }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        L("outbound connect to " + target + " (" + id.DeviceId + ") FAILED : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 160));
                        Store.Log("Link: connexion à un appareil impossible : " + ex.GetType().Name);
                    }
                    finally
                    {
                        lock (connecting) connecting.Remove(id.DeviceId);
                        outbound.Leave();
                    }
                });
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException ex)
            {
                if (ct.IsCancellationRequested || disposed)
                    break;
                L("udp receive error (" + ex.SocketErrorCode + ")");
            }
        }
        L("udp loop ended");
    }

    // ---- connexion : l'initiateur TCP est le serveur TLS, celui qui écoute est le client TLS ----

    async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var tcp = await listener!.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                L("inbound TCP accepted from " + tcp.Client.RemoteEndPoint);
                _ = Task.Run(() => HandleIncomingAsync(tcp, ct));
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException ex)
            {
                if (ct.IsCancellationRequested || disposed)
                    break;
                L("accept error (" + ex.SocketErrorCode + ")");
            }
        }
    }

    async Task HandleIncomingAsync(TcpClient tcp, CancellationToken ct)
    {
        KdeConnection? conn = null;
        string remote = tcp.Client.RemoteEndPoint?.ToString() ?? "?";
        if (!await handshakes.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
        {
            L("inbound " + remote + " REFUSED: too many handshakes in progress");
            tcp.Dispose();
            return;
        }
        try
        {
            tcp.NoDelay = true;
            KeepAlive(tcp.Client);
            using var hs = CancellationTokenSource.CreateLinkedTokenSource(ct);
            hs.CancelAfter(HandshakeTimeout);
            var stream = tcp.GetStream();
            string? line = await LineReader.ReadPlainLineAsync(stream, 16384, hs.Token).ConfigureAwait(false);
            var first = line == null ? null : KdeIdentity.From(KdePacket.TryParse(line));
            if (first == null || first.DeviceId == deviceId || first.TargetDeviceId != null && first.TargetDeviceId != deviceId)
                throw new AuthenticationException("identité refusée (" + (line == null ? "flux fermé avant l'identité" : first == null ? "première ligne non valide" : first.DeviceId == deviceId ? "notre propre identité" : "targetDeviceId " + first.TargetDeviceId + " n'est pas nous") + ")");
            L("inbound " + remote + " plain identity deviceId=" + first.DeviceId + " name=\"" + LinkLog.Clip(first.Name, 32) + "\" protocolVersion=" + first.ProtocolVersion + " target=" + (first.TargetDeviceId ?? "-") + " -> TLS role CLIENT");
            var ssl = new SslStream(stream, false);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "kdeconnect",
                ClientCertificates = new X509CertificateCollection { cert },
                LocalCertificateSelectionCallback = (_, _, _, _, _) => cert,
                EnabledSslProtocols = Protocols,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                RemoteCertificateValidationCallback = (_, c, _, _) => Pinned(first.DeviceId, c)
            }, hs.Token).ConfigureAwait(false);
            L("inbound " + remote + " TLS client handshake OK " + ssl.SslProtocol + " peer subject=" + Subject(ssl.RemoteCertificate) + " fp=" + Short(ssl.RemoteCertificate));
            conn = await FinishHandshakeAsync(tcp, ssl, first, false, hs.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            tcp.Dispose();
            if (!ct.IsCancellationRequested)
                L("inbound " + remote + " ABANDONED : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 200));
            if (!ct.IsCancellationRequested)
                Store.Log("Link: connexion entrante abandonnée : " + ex.GetType().Name);
        }
        finally
        {
            handshakes.Release();
        }
        if (conn != null)
            await RunAsync(conn).ConfigureAwait(false);
    }

    // Initie la connexion TCP vers un appareil vu en UDP (ou, dans les tests, vers un point précis) ; rend l'appareil une fois
    // la connexion TLS établie et les identités vérifiées. La lecture continue en arrière-plan.
    internal async Task<KdeDevice?> ConnectAsync(IPEndPoint endpoint, string expectedId, int expectedVersion = KdeIdentity.Version)
    {
        if (disposed || expectedId == deviceId)
            return null;
        var tcp = new TcpClient();
        try
        {
            using var hs = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            hs.CancelAfter(HandshakeTimeout);
            L("outbound TCP connect to " + endpoint + " (expecting " + expectedId + ")");
            await tcp.ConnectAsync(endpoint.Address, endpoint.Port, hs.Token).ConfigureAwait(false);
            L("outbound TCP connected " + tcp.Client.LocalEndPoint + " -> " + endpoint + " ; identity sent, TLS role SERVER");
            tcp.NoDelay = true;
            KeepAlive(tcp.Client);
            var stream = tcp.GetStream();
            var hello = KdeIdentity.Build(deviceId, name, TcpPort, expectedId);
            await stream.WriteAsync(Encoding.UTF8.GetBytes(hello.ToLine()), hs.Token).ConfigureAwait(false);
            var ssl = new SslStream(stream, false);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = cert,
                ClientCertificateRequired = true,
                EnabledSslProtocols = Protocols,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                RemoteCertificateValidationCallback = (_, c, _, _) => c != null && Pinned(expectedId, c)
            }, hs.Token).ConfigureAwait(false);
            L("outbound " + endpoint + " TLS server handshake OK " + ssl.SslProtocol + " peer subject=" + Subject(ssl.RemoteCertificate) + " fp=" + Short(ssl.RemoteCertificate));
            var expected = new KdeIdentity { DeviceId = expectedId, ProtocolVersion = expectedVersion };
            var conn = await FinishHandshakeAsync(tcp, ssl, expected, true, hs.Token).ConfigureAwait(false);
            _ = Task.Run(() => RunAsync(conn));
            return devices.GetValueOrDefault(expectedId);
        }
        catch (Exception ex)
        {
            L("outbound " + endpoint + " FAILED : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 200));
            tcp.Dispose();
            throw;
        }
    }

    // Les deux côtés renvoient l'identité complète sous TLS ; deviceId ou version différents de ceux annoncés : on coupe.
    async Task<KdeConnection> FinishHandshakeAsync(TcpClient tcp, SslStream ssl, KdeIdentity earlier, bool initiated, CancellationToken ct)
    {
        var reader = new LineReader(ssl);
        await ssl.WriteAsync(Encoding.UTF8.GetBytes(KdeIdentity.Build(deviceId, name, TcpPort).ToLine()), ct).ConfigureAwait(false);
        string? line = await reader.ReadLineAsync(65536, ct).ConfigureAwait(false);
        var full = line == null ? null : KdeIdentity.From(KdePacket.TryParse(line));
        if (full == null || full.DeviceId != earlier.DeviceId || full.ProtocolVersion != earlier.ProtocolVersion)
            throw new AuthenticationException("identité incohérente (" + (line == null ? "flux fermé" : full == null ? "ligne non valide" : "deviceId " + full.DeviceId + " v" + full.ProtocolVersion + " au lieu de " + earlier.DeviceId + " v" + earlier.ProtocolVersion) + ")");
        if (ssl.RemoteCertificate == null)
            throw new AuthenticationException("certificat absent");
        L("identity over TLS from " + full.DeviceId + " name=\"" + LinkLog.Clip(full.Name, 32) + "\" type=" + full.DeviceType + " v" + full.ProtocolVersion + " tcpPort=" + full.TcpPort + " (we " + (initiated ? "initiated TCP" : "accepted TCP") + ")");
        var conn = new KdeConnection
        {
            Tcp = tcp, Ssl = ssl, Reader = reader, Initiated = initiated,
            Peer = new X509Certificate2(ssl.RemoteCertificate),
            Ip = ((IPEndPoint)tcp.Client.RemoteEndPoint!).Address
        };
        bool paired = ctx.Store.Find(full.DeviceId) != null;
        KdeDevice dev;
        while (true)
        {
            if (!paired && !devices.ContainsKey(full.DeviceId)
                && devices.Values.Count(d => !d.Machine.IsPaired) >= opt.MaxUnpairedDevices)
            {
                L("link " + full.DeviceId + " REFUSED: too many unpaired devices");
                conn.Dispose();
                throw new AuthenticationException("trop d'appareils non associés");
            }
            dev = devices.GetOrAdd(full.DeviceId, id => new KdeDevice { Id = id, Machine = new PairingMachine(paired) });
            lock (dev)
            {
                if (dev.Removed)
                    continue;
                if (!paired && dev.Conn == null && devices.Values.Count(d => d.Conn != null && !d.Machine.IsPaired) >= opt.MaxUnpairedConnections)
                {
                    L("link " + dev.Id + " REFUSED: too many unpaired connections");
                    conn.Dispose();
                    if (dev.Machine.State == PairState.Unpaired)
                    {
                        dev.Removed = true;
                        devices.TryRemove(dev.Id, out _);
                    }
                    throw new AuthenticationException("trop de connexions non associées");
                }
                // Notre demande est en attente : seule la liaison qui présente le certificat vu à la demande peut s'y rattacher
                // (un autre hôte du réseau ne peut pas reprendre le deviceId pendant que la liaison est coupée). Ni nom ni type appliqués.
                if (dev.Machine.State == PairState.Requested
                    && !string.Equals(LinkCertificates.Fingerprint(conn.Peer!), dev.RequestedFp, StringComparison.OrdinalIgnoreCase))
                {
                    L("link " + dev.Id + " REFUSED: our pair request is pending and this link presents another certificate");
                    conn.Dispose();
                    throw new AuthenticationException("connexion refusée : certificat différent de celui de la demande en cours");
                }
                dev.Name = full.Name;
                dev.Type = full.DeviceType;
                if (dev.Machine.IsPaired && ctx.Store.Find(dev.Id) is { } p && (p.Name != full.Name || p.Type != full.DeviceType))
                    ctx.Store.Pair(new PairedDevice { Id = p.Id, Name = full.Name, Type = full.DeviceType, CertSha256 = p.CertSha256, SpkiBase64 = p.SpkiBase64 });
                var old = dev.Conn;
                // Deux connexions simultanées : la plus récente remplace l'ancienne (Android ferme l'ancienne dès qu'une nouvelle
                // arrive), mais seulement pour un appareil associé dont la nouvelle liaison présente le certificat épinglé, ou un
                // appareil sans demande en cours. Pendant une demande d'association, un nouveau venu ne prend jamais la place.
                if (old != null)
                {
                    bool pinnedPeer = ctx.Store.Find(dev.Id) is { } pin
                        && string.Equals(LinkCertificates.Fingerprint(conn.Peer!), pin.CertSha256, StringComparison.OrdinalIgnoreCase);
                    bool mayReplace = dev.Machine.IsPaired ? pinnedPeer : dev.Machine.State == PairState.Unpaired;
                    if (!mayReplace)
                    {
                        L("link " + dev.Id + " REFUSED: another link is live (state=" + dev.Machine.State + ", pinnedCertMatch=" + pinnedPeer + ")");
                        conn.Dispose();
                        throw new AuthenticationException("connexion refusée : une autre liaison est en cours");
                    }
                }
                if (old != null)
                    L("link " + dev.Id + " REPLACED the previous link (state=" + dev.Machine.State + ")");
                old?.Dispose();
                dev.Conn = conn;
                L("link " + dev.Id + " registered: state=" + dev.Machine.State + " paired=" + paired + " ip=" + conn.Ip + " initiated=" + initiated);
                break;
            }
        }
        ctx.Changed();
        return conn;
    }

    void KeepAlive(Socket socket)
    {
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, opt.KeepAliveSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, Math.Max(1, opt.KeepAliveSeconds / 3));
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or PlatformNotSupportedException) { }
    }

    bool Pinned(string id, X509Certificate? presented)
    {
        var p = ctx.Store.Find(id);
        if (p == null)
        {
            L("cert check " + id + ": not paired, accepting any certificate (present=" + (presented != null) + " fp=" + Short(presented) + ")");
            return presented != null;
        }
        bool match = presented != null && string.Equals(LinkCertificates.Fingerprint(presented), p.CertSha256, StringComparison.OrdinalIgnoreCase);
        L("cert check " + id + ": pinned match=" + match + " fp=" + Short(presented));
        return match;
    }

    async Task RunAsync(KdeConnection conn)
    {
        KdeDevice? dev = devices.Values.FirstOrDefault(d => d.Conn == conn);
        if (dev == null)
        {
            L("read loop: no device owns this link (replaced or removed before start) -> closing");
            conn.Dispose();
            return;
        }
        string closeReason = "read loop ended";
        L("read loop started for " + Tag(dev) + " (we " + (conn.Initiated ? "initiated TCP" : "accepted TCP") + ", state=" + dev.Machine.State + ")");
        try
        {
            if (dev.Machine.IsPaired)
                await TrySendAsync(dev, dev.Conn, new KdePacket("kdeconnect.battery.request", new JsonObject { ["request"] = true })).ConfigureAwait(false);
            while (!conn.Cts.IsCancellationRequested)
            {
                // Appareil non associé : une minuterie à usage unique (réarmée à chaque paquet) ferme la liaison après 60 s de silence,
                // mais seulement si l'appareil n'est toujours pas associé à l'échéance. La lecture elle-même n'a jamais de délai :
                // une liaison associée reste ouverte aussi longtemps que le téléphone le veut.
                using var idle = new CancellationTokenSource();
                lock (dev)
                    if (!dev.Machine.IsPaired)
                        WatchUnpaired(dev, conn, idle);
                string? line = await conn.Reader.ReadLineAsync(KdePacket.MaxLine, conn.Cts.Token).ConfigureAwait(false);
                if (line == null)
                {
                    closeReason = "peer closed the stream (EOF)";
                    break;
                }
                var packet = KdePacket.TryParse(line);
                if (packet == null)
                {
                    L("packet from " + dev.Id + " DROPPED: parse error / no type (" + line.Length + " chars)");
                    continue;
                }
                try { await HandlePacketAsync(dev, conn, packet).ConfigureAwait(false); }
                // Un paquet qui échoue (disque, JSON inattendu) ne doit pas faire tomber la liaison.
                catch (Exception ex) when (ex is not (OutOfMemoryException or IOException or ObjectDisposedException
                    or OperationCanceledException or SocketException or AuthenticationException))
                {
                    L("packet " + packet.Type + " from " + dev.Id + " FAILED while handling : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 160));
                    Store.Log("Link: paquet " + packet.Type + " ignoré : " + ex.GetType().Name);
                }
            }
            if (conn.Cts.IsCancellationRequested)
                closeReason = "link cancelled locally (replaced, idle timeout or service stop)";
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or InvalidDataException
            or AuthenticationException or SocketException)
        {
            closeReason = ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 160) + (conn.Cts.IsCancellationRequested ? " (cancelled locally)" : "");
        }
        finally
        {
            bool lost = false, current = false;
            lock (dev)
                if (dev.Conn == conn)
                {
                    current = true;
                    dev.Conn = null;
                    lost = dev.Machine.IsPaired;
                    dev.Machine.Disconnected();
                    // Une entrée non associée n'a plus de raison d'exister quand sa socket se ferme.
                    // Sauf une demande que NOUS avons faite : le téléphone répond souvent sur une nouvelle liaison (Android en ouvre une
                    // à l'acceptation) ; elle reste valable jusqu'à son délai (ArmTimeout), qui nettoie l'entrée.
                    if (!dev.Machine.IsPaired && dev.Machine.State != PairState.Requested && ctx.Store.Find(dev.Id) == null)
                    {
                        dev.Removed = true;
                        devices.TryRemove(dev.Id, out _);
                    }
                }
            conn.Dispose();
            L("link " + dev.Id + " CLOSED: " + closeReason + " (current=" + current + ", wasPaired=" + lost + ")");
            // Une liaison remplacée ne touche ni à la demande en attente ni à l'état de la nouvelle.
            if (!disposed && current)
            {
                ctx.Prompts.Remove(dev.Id);
                ctx.Changed();
                // Un appareil associé a disparu sans que nous l'ayons voulu : une annonce lui permet de revenir tout de suite.
                if (lost)
                    AnnounceAfterLoss();
            }
        }
    }

    // Minuterie à usage unique : à l'échéance, vérification et fermeture sous le même verrou que les transitions d'association.
    void WatchUnpaired(KdeDevice dev, KdeConnection conn, CancellationTokenSource idle)
    {
        idle.Token.Register(() =>
        {
            lock (dev)
                if (!dev.Machine.IsPaired && dev.Conn == conn)
                {
                    L("link " + dev.Id + " closed by idle watch (unpaired, " + (int)opt.UnpairedIdle.TotalSeconds + "s without packet)");
                    conn.Dispose();
                }
        });
        idle.CancelAfter(opt.UnpairedIdle);
    }

    internal long MaxUnknownPayload = 4L << 30;

    long lastLossAnnounce;

    // Au plus une annonce toutes les 30 s pour les pertes de liaison (pas de minuterie : on réagit à la perte, c'est tout).
    void AnnounceAfterLoss()
    {
        long now = Environment.TickCount64;
        if (lastLossAnnounce != 0 && now - lastLossAnnounce < 30_000)
            return;
        lastLossAnnounce = now;
        Announce();
    }

    // ---- paquets ----

    async Task HandlePacketAsync(KdeDevice dev, KdeConnection conn, KdePacket packet)
    {
        bool allowed, current;
        PairState state;
        lock (dev)
        {
            current = dev.Conn == conn;
            state = dev.Machine.State;
            allowed = current && dev.Machine.Allows(packet.Type);
        }
        string detail = Describe(packet);
        if (!allowed)
        {
            bool reply = false;
            lock (dev)
                if (current && dev.Machine.State == PairState.Unpaired && packet.Type != "kdeconnect.pair" && !conn.DesyncReplied)
                    reply = conn.DesyncReplied = true;
            if (reply)
            {
                // Convention KDE Connect : le téléphone se croit associé, pas nous ; pair:false le ramène à « non associé ».
                L("desync: " + packet.Type + " from " + dev.Id + " while we consider it unpaired -> replying pair:false once");
                await TrySendAsync(dev, conn, new KdePacket("kdeconnect.pair", new JsonObject { ["pair"] = false })).ConfigureAwait(false);
            }
            L("packet " + packet.Type + " from " + dev.Id + " DROPPED: " + (!current ? "stale connection (replaced by a newer link)" : "device not paired (state=" + state + ", only kdeconnect.pair is accepted)") + (detail.Length > 0 ? " [" + detail + "]" : ""));
            return;
        }
        L("packet " + packet.Type + " from " + dev.Id + " processing (state=" + state + ")" + (detail.Length > 0 ? " [" + detail + "]" : ""));
        switch (packet.Type)
        {
            case "kdeconnect.pair":
                if (packet.Flag("pair") is bool pair)
                {
                    PairEffect e;
                    PairState after;
                    lock (dev)
                    {
                        if (pair && dev.Machine.State == PairState.Requested
                            && !string.Equals(conn.Peer == null ? null : LinkCertificates.Fingerprint(conn.Peer), dev.RequestedFp, StringComparison.OrdinalIgnoreCase))
                        {
                            L("packet kdeconnect.pair from " + dev.Id + " DROPPED: certificate differs from the one our request went to");
                            return;
                        }
                        e = dev.Machine.OnPeerPair(pair, packet.Num("timestamp"));
                        after = dev.Machine.State;
                    }
                    L("pair state " + dev.Id + ": " + state + " -> " + after + " effects=" + e + (e == PairEffect.None && after == state
                        ? " (peer pair=" + (pair ? "true" : "false") + " ignored" + (pair && state == PairState.Unpaired ? ": clock skew over " + (int)PairingMachine.MaxClockSkew.TotalMinutes + " min vs timestamp " + (packet.Num("timestamp")?.ToString() ?? "-") : "") + ")" : ""));
                    // Le pair retire sa demande (pair:false) : la question posée à l'utilisateur n'a plus d'objet, et la transition
                    // (sans effet) change l'époque, donc le délai armé ne passerait plus par Expire pour nettoyer la carte.
                    if (state == PairState.Pending && after != PairState.Pending)
                    {
                        ctx.Prompts.Remove(dev.Id);
                        ctx.Changed();
                    }
                    await ApplyAsync(dev, e, conn).ConfigureAwait(false);
                }
                else
                    L("packet kdeconnect.pair from " + dev.Id + " DROPPED: missing boolean `pair` field");
                break;
            case "kdeconnect.battery":
                lock (dev)
                {
                    dev.Battery = (int)Math.Clamp(packet.Num("currentCharge") ?? -1, -1, 100);
                    dev.Charging = packet.Flag("isCharging") ?? false;
                }
                ctx.Changed();
                break;
            case "kdeconnect.ping":
                ctx.Notify("Winlestia Link", dev.Name);
                break;
            case "kdeconnect.share.request":
                if (packet.Str("filename") != null)
                    _ = Task.Run(() => ReceiveFileAsync(dev, conn, packet));
                else if (packet.Str("text") != null || packet.Str("url") != null)
                    SaveSharedText(dev, packet);
                else
                    L("packet kdeconnect.share.request from " + dev.Id + " DROPPED: no filename, text or url");
                break;
            case "kdeconnect.share.request.update":
                // Annonce « numberOfFiles / totalPayloadSize » avant une série de fichiers : chaque fichier arrive de toute façon
                // dans son propre share.request avec son propre port, rien à retenir.
                break;
            default:
                L("packet " + packet.Type + " from " + dev.Id + " ignored: no handler for this type");
                break;
        }
    }

    internal async Task SendAsync(KdeConnection conn, KdePacket packet)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(packet.ToLine());
        await conn.WriteGate.WaitAsync(conn.Cts.Token).ConfigureAwait(false);
        try
        {
            await conn.Ssl.WriteAsync(bytes, conn.Cts.Token).ConfigureAwait(false);
            await conn.Ssl.FlushAsync(conn.Cts.Token).ConfigureAwait(false);
        }
        finally
        {
            conn.WriteGate.Release();
        }
    }

    async Task TrySendAsync(KdeDevice dev, KdeConnection? via, KdePacket packet)
    {
        var conn = via;
        if (conn == null)
            return;
        try
        {
            await SendAsync(conn, packet).ConfigureAwait(false);
            L("packet " + packet.Type + " sent to " + dev.Id + (Describe(packet) is { Length: > 0 } d ? " [" + d + "]" : ""));
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or SocketException)
        {
            L("send " + packet.Type + " to " + dev.Id + " FAILED : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 120) + " -> link closed");
            conn.Dispose();
        }
    }

    // ---- association ----

    async Task ApplyAsync(KdeDevice dev, PairEffect e, KdeConnection? via = null)
    {
        if (e == PairEffect.None)
            return;
        var link = via ?? dev.Conn;
        L("pair effects for " + dev.Id + ": " + e + (link == null ? " (no live link)" : ""));
        if (e.HasFlag(PairEffect.SendRequest))
        {
            long ts;
            lock (dev)
            {
                ts = dev.Machine.Timestamp;
                dev.RequestedFp = link?.Peer == null ? null : LinkCertificates.Fingerprint(link.Peer);
            }
            await TrySendAsync(dev, link, new KdePacket("kdeconnect.pair", new JsonObject { ["pair"] = true, ["timestamp"] = ts })).ConfigureAwait(false);
            ArmTimeout(dev);
        }
        if (e.HasFlag(PairEffect.SendAccept))
            await TrySendAsync(dev, link, new KdePacket("kdeconnect.pair", new JsonObject { ["pair"] = true })).ConfigureAwait(false);
        if (e.HasFlag(PairEffect.SendReject))
            await TrySendAsync(dev, link, new KdePacket("kdeconnect.pair", new JsonObject { ["pair"] = false })).ConfigureAwait(false);
        if (e.HasFlag(PairEffect.AskUser))
        {
            long? ts;
            lock (dev)
                ts = dev.Machine.TimestampKnown ? dev.Machine.Timestamp : null;
            var peer = link?.Peer;
            string code = peer == null ? "" : KdeCodes.Verification(PublicKey, LinkCertificates.PublicKey(peer), ts);
            L("pendingPair SET for " + Tag(dev) + " code=" + code + " (popup/notification requested)");
            ctx.Prompts.Add(new PairPrompt
            {
                DeviceId = dev.Id, Name = dev.Name, Code = code, Protocol = "kdeconnect",
                Resolve = accept => _ = Task.Run(() => DecideAsync(dev, accept, link))
            });
            ctx.Notify("Winlestia Link", dev.Name + " — " + code);
            ArmTimeout(dev);
        }
        if (e.HasFlag(PairEffect.Persist))
        {
            var peer = link?.Peer;
            if (peer != null)
                ctx.Store.Pair(new PairedDevice
                {
                    Id = dev.Id, Name = dev.Name, Type = dev.Type,
                    CertSha256 = LinkCertificates.Fingerprint(peer),
                    SpkiBase64 = Convert.ToBase64String(LinkCertificates.PublicKey(peer))
                });
            if (peer == null)
            {
                // Rien à épingler : ne jamais se déclarer associé sans empreinte enregistrée (le téléphone, lui, se croirait associé).
                L("pair for " + dev.Id + " NOT persisted: no peer certificate on the link -> back to unpaired");
                lock (dev)
                    dev.Machine.Unpair();
                await TrySendAsync(dev, link, new KdePacket("kdeconnect.pair", new JsonObject { ["pair"] = false })).ConfigureAwait(false);
                ctx.Prompts.Remove(dev.Id);
                ctx.Changed();
                return;
            }
            L("pair persisted for " + dev.Id + " fp=" + Short(peer) + " in " + ctx.Store.Dir + "; pendingPair cleared");
            ctx.Prompts.Remove(dev.Id);
            await TrySendAsync(dev, link, new KdePacket("kdeconnect.battery.request", new JsonObject { ["request"] = true })).ConfigureAwait(false);
        }
        if (e.HasFlag(PairEffect.Forget))
        {
            ctx.Store.Unpair(dev.Id);
            L("unpaired " + dev.Id + " (pinned certificate forgotten)");
            lock (dev)
            {
                dev.Battery = null;
                dev.Charging = false;
                if (link != null && dev.Conn == link && !dev.Machine.IsPaired)
                    WatchUnpaired(dev, link, new CancellationTokenSource());
            }
        }
        ctx.Changed();
    }

    void ArmTimeout(KdeDevice dev)
    {
        int epoch;
        lock (dev)
            epoch = dev.Machine.Epoch;
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(opt.PairTimeout, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            PairEffect e;
            lock (dev)
                e = dev.Machine.Expire(epoch);
            if (e == PairEffect.None)
                return;
            L("pair request for " + dev.Id + " EXPIRED after " + (int)opt.PairTimeout.TotalSeconds + "s; pendingPair cleared");
            ctx.Prompts.Remove(dev.Id);
            lock (dev)
                if (dev.Conn == null && !dev.Machine.IsPaired && ctx.Store.Find(dev.Id) == null)
                {
                    dev.Removed = true;
                    devices.TryRemove(dev.Id, out _);
                }
            await ApplyAsync(dev, e).ConfigureAwait(false);
        });
    }

    internal async Task DecideAsync(KdeDevice dev, bool accept, KdeConnection? via = null)
    {
        PairEffect e;
        lock (dev)
        {
            // La réponse de l'utilisateur vaut pour la liaison qui a porté la demande, pas pour une autre arrivée depuis.
            if (via != null && dev.Conn != via)
            {
                L("user decision (" + (accept ? "accept" : "reject") + ") for " + dev.Id + " ignored: the link that carried the request is gone");
                return;
            }
            e = dev.Machine.UserDecision(accept);
            L("user decision " + (accept ? "ACCEPT" : "REJECT") + " for " + dev.Id + " -> state " + dev.Machine.State);
        }
        await ApplyAsync(dev, e, via).ConfigureAwait(false);
    }

    internal KdeDevice? Find(string id) => devices.GetValueOrDefault(id);

    internal async Task RequestPairAsync(string id)
    {
        var dev = Find(id);
        if (dev?.Conn == null)
        {
            L("user pair request for " + id + " ignored: " + (dev == null ? "unknown device" : "no live link"));
            return;
        }
        PairEffect e;
        lock (dev)
        {
            e = dev.Machine.UserRequest();
            L("user pair request for " + id + " -> state " + dev.Machine.State + " effects=" + e);
        }
        await ApplyAsync(dev, e).ConfigureAwait(false);
    }

    internal async Task UnpairAsync(string id)
    {
        var dev = Find(id);
        if (dev == null)
            return;
        PairEffect e;
        lock (dev)
            e = dev.Machine.Unpair();
        ctx.Prompts.Remove(id);
        await ApplyAsync(dev, e).ConfigureAwait(false);
    }

    internal async Task PingAsync(string id)
    {
        var dev = Find(id);
        if (dev?.Conn != null && dev.Machine.IsPaired)
            await TrySendAsync(dev, dev.Conn, new KdePacket("kdeconnect.ping", new JsonObject())).ConfigureAwait(false);
    }

    // ---- fichiers ----

    async Task ReceiveFileAsync(KdeDevice dev, KdeConnection conn, KdePacket packet)
    {
        string fileName = FileNameSanitizer.Clean(packet.Str("filename"));
        L("receive file from " + dev.Id + ": " + LinkLog.Clip(fileName, 60) + " size=" + (packet.PayloadSize?.ToString() ?? "-") + " payload " + conn.Ip + ":" + (packet.PayloadPort?.ToString() ?? "-"));
        var transfer = ctx.Transfers.Begin(dev.Id, fileName, "in");
        string? path = null;
        long received = 0;
        try
        {
            // Taille absente ou -1 (flux de longueur inconnue) : on lit jusqu'à la fermeture du flux par l'expéditeur.
            long size = packet.PayloadSize ?? -1;
            bool known = size >= 0;
            if (packet.PayloadPort is not (> 0 and <= 65535) && (size != 0 || packet.PayloadPort != null))
                throw new InvalidDataException("Paquet de fichier invalide");
            ctx.EnsureRoom(Math.Max(size, 0));
            using (var file = FileNameSanitizer.CreateUnique(ctx.Inbox, fileName, out path))
            {
                if (size != 0)
                {
                    using var tcp = new TcpClient();
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                    timeout.CancelAfter(HandshakeTimeout);
                    L("payload TCP connect to " + conn.Ip + ":" + packet.PayloadPort);
                    await tcp.ConnectAsync(conn.Ip, packet.PayloadPort!.Value, timeout.Token).ConfigureAwait(false);
                    L("payload TCP connected, TLS role CLIENT");
                    // Le téléphone qui envoie le fichier est le serveur TLS de ce socket ; nous sommes le client et nous présentons
                    // notre certificat (KDE Connect exige l'authentification mutuelle). Le certificat du téléphone est comparé
                    // à l'empreinte épinglée : ni nom d'hôte, ni chaîne d'autorités.
                    using var ssl = new SslStream(tcp.GetStream(), false);
                    await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                    {
                        TargetHost = "kdeconnect",
                        ClientCertificates = new X509CertificateCollection { cert },
                        LocalCertificateSelectionCallback = (_, _, _, _, _) => cert,
                        EnabledSslProtocols = Protocols,
                        CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                        RemoteCertificateValidationCallback = (_, c, _, _) => c != null && Pinned(dev.Id, c)
                    }, timeout.Token).ConfigureAwait(false);
                    L("payload TLS handshake OK " + ssl.SslProtocol + " fp=" + Short(ssl.RemoteCertificate));
                    var buffer = new byte[81920];
                    long checkedAt = 0;
                    while (!known || received < size)
                    {
                        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                        idle.CancelAfter(TimeSpan.FromSeconds(60));
                        int want = known ? (int)Math.Min(buffer.Length, size - received) : buffer.Length;
                        int n = await ssl.ReadAsync(buffer.AsMemory(0, want), idle.Token).ConfigureAwait(false);
                        if (n == 0)
                        {
                            if (!known)
                                break;
                            throw new IOException("Transfert interrompu");
                        }
                        await file.WriteAsync(buffer.AsMemory(0, n), cts.Token).ConfigureAwait(false);
                        received += n;
                        if (!known)
                        {
                            // Taille inconnue : plafond dur, et l'espace libre est revérifié tous les 8 Mo reçus.
                            if (received > MaxUnknownPayload)
                                throw new IOException("Fichier trop volumineux");
                            if (received - checkedAt >= 8L << 20)
                            {
                                checkedAt = received;
                                ctx.EnsureRoom(8L << 20);
                            }
                        }
                        ctx.Transfers.Progress(transfer, known ? (double)received / size : 0.5);
                    }
                }
            }
            size = received;
            string finalName = Path.GetFileName(path!);
            L("receive file done: " + received + " bytes -> " + path);
            ctx.Transfers.Finish(transfer);
            ctx.Transfers.Received(path!, finalName, size, dev.Name);
            ctx.Notify("Winlestia Link", finalName + " — " + dev.Name);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (path != null)
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            L("receive file FAILED after " + received + " bytes : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 200));
            ctx.Transfers.Finish(transfer, ex is OperationCanceledException ? "Délai dépassé" : ex.Message);
        }
    }

    // Texte ou lien partagé depuis le téléphone : rangé dans le dossier de réception (un lien devient un raccourci .url),
    // jamais ouvert automatiquement.
    void SaveSharedText(KdeDevice dev, KdePacket packet)
    {
        string? url = packet.Str("url");
        bool isUrl = url != null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
        string body = isUrl ? url! : packet.Str("text") ?? url ?? "";
        if (body.Length == 0 || body.Length > 1 << 20)
            return;
        var transfer = ctx.Transfers.Begin(dev.Id, isUrl ? "Lien" : "Texte", "in");
        string? path = null;
        try
        {
            ctx.EnsureRoom(body.Length * 3L);
            string content = isUrl ? "[InternetShortcut]\r\nURL=" + body.Replace("\r", "").Replace("\n", "") + "\r\n" : body;
            string name = isUrl ? "Lien.url" : "Texte.txt";
            using (var file = FileNameSanitizer.CreateUnique(ctx.Inbox, name, out path))
            {
                var bytes = new UTF8Encoding(false).GetBytes(content);
                file.Write(bytes, 0, bytes.Length);
            }
            string finalName = Path.GetFileName(path);
            L("shared " + (isUrl ? "link" : "text") + " from " + dev.Id + " saved -> " + path);
            ctx.Transfers.Finish(transfer);
            ctx.Transfers.Received(path, finalName, new FileInfo(path).Length, dev.Name);
            ctx.Notify("Winlestia Link", finalName + " — " + dev.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            L("shared text/link save FAILED : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 160));
            if (path != null)
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            ctx.Transfers.Finish(transfer, ex.Message);
        }
    }

    internal async Task SendFilesAsync(string id, IReadOnlyList<string> paths)
    {
        var dev = Find(id);
        var conn = dev?.Conn;
        if (dev == null || conn == null || !dev.Machine.IsPaired)
            L("outbound share to " + id + " REFUSED: " + (dev == null ? "unknown device" : conn == null ? "no live link" : "not paired"));
        if (dev == null || conn == null || !dev.Machine.IsPaired)
            throw new InvalidOperationException("Appareil non associé ou injoignable");
        var files = paths.Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p)).Select(p => new FileInfo(p)).Take(50).ToList();
        if (files.Count == 0)
            return;
        long total = files.Sum(f => f.Length);
        if (files.Count > 1)
            await SendAsync(conn, new KdePacket("kdeconnect.share.request.update", new JsonObject
            {
                ["numberOfFiles"] = files.Count, ["totalPayloadSize"] = total
            })).ConfigureAwait(false);
        foreach (var file in files)
            await SendOneAsync(dev, conn, file, files.Count, total).ConfigureAwait(false);
    }

    async Task SendOneAsync(KdeDevice dev, KdeConnection conn, FileInfo file, int count, long total)
    {
        var transfer = ctx.Transfers.Begin(dev.Id, file.Name, "out");
        TcpListener? server = null;
        try
        {
            server = BindPayload(out int port);
            L("outbound share to " + dev.Id + ": " + LinkLog.Clip(file.Name, 60) + " size=" + file.Length + " payload server on port " + port);
            var packet = new KdePacket("kdeconnect.share.request", new JsonObject
            {
                ["filename"] = file.Name,
                ["lastModified"] = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                ["numberOfFiles"] = count,
                ["totalPayloadSize"] = total
            }) { PayloadSize = file.Length, PayloadPort = port };
            await SendAsync(conn, packet).ConfigureAwait(false);
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, conn.Cts.Token);
            wait.CancelAfter(TimeSpan.FromSeconds(60));
            TcpClient client;
            while (true)
            {
                client = await server.AcceptTcpClientAsync(wait.Token).ConfigureAwait(false);
                if (client.Client.RemoteEndPoint is IPEndPoint remote && remote.Address.MapToIPv6().Equals(conn.Ip.MapToIPv6()))
                    break;
                L("outbound share: payload connection from " + client.Client.RemoteEndPoint + " DROPPED (not the phone " + conn.Ip + ")");
                client.Dispose();
            }
            using (client)
            using (var ssl = new SslStream(client.GetStream(), false))
            {
                using var hs = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                hs.CancelAfter(HandshakeTimeout);
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = cert,
                    ClientCertificateRequired = true,
                    EnabledSslProtocols = Protocols,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                    RemoteCertificateValidationCallback = (_, c, _, _) => c != null && Pinned(dev.Id, c)
                }, hs.Token).ConfigureAwait(false);
                using var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                var buffer = new byte[81920];
                long sent = 0;
                int n;
                while ((n = await input.ReadAsync(buffer.AsMemory(), cts.Token).ConfigureAwait(false)) > 0)
                {
                    await ssl.WriteAsync(buffer.AsMemory(0, n), cts.Token).ConfigureAwait(false);
                    sent += n;
                    ctx.Transfers.Progress(transfer, file.Length == 0 ? 1 : (double)sent / file.Length);
                }
                await ssl.FlushAsync(cts.Token).ConfigureAwait(false);
                await ssl.ShutdownAsync().ConfigureAwait(false);
            }
            L("outbound share to " + dev.Id + " done: " + LinkLog.Clip(file.Name, 60));
            ctx.Transfers.Finish(transfer);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            L("outbound share to " + dev.Id + " FAILED : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 200));
            ctx.Transfers.Finish(transfer, ex is OperationCanceledException ? "Délai dépassé" : ex.Message);
        }
        finally
        {
            try { server?.Stop(); } catch (SocketException) { }
        }
    }

    TcpListener BindPayload(out int port)
    {
        if (opt.PayloadPortStart == 0)
        {
            var l = new TcpListener(IPAddress.Any, 0);
            l.Start(1);
            port = ((IPEndPoint)l.LocalEndpoint).Port;
            return l;
        }
        for (int p = opt.PayloadPortStart; p <= opt.PayloadPortEnd; p++)
        {
            try
            {
                var l = new TcpListener(IPAddress.Any, p);
                l.Start(1);
                port = p;
                return l;
            }
            catch (SocketException ex) { L("payload port " + p + " unavailable (" + ex.SocketErrorCode + ")"); }
        }
        throw new IOException("Aucun port libre pour le transfert (1739-1764).");
    }

    // ---- état ----

    internal IReadOnlyList<KdeDevice> Devices => devices.Values.ToArray();

    internal List<JsonNode> Snapshot()
    {
        var list = new List<JsonNode>();
        foreach (var d in devices.Values.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            lock (d)
            {
                bool paired = d.Machine.IsPaired;
                list.Add(new JsonObject
                {
                    ["id"] = d.Id, ["name"] = d.Name, ["type"] = d.Type, ["protocol"] = "kdeconnect",
                    ["paired"] = paired, ["reachable"] = d.Conn != null,
                    ["battery"] = paired ? d.Battery : null, ["charging"] = paired && d.Charging
                });
            }
        }
        return list;
    }
}
