// language: C# 12, file: LocalSendService.cs, target: Windows 11 / .NET 8, LocalSend v2 (découverte multicast, serveur HTTPS minimal,
// client)
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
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
namespace PanneauxGlass.Link.LocalSend;

internal sealed class LocalSendOptions
{
    internal int Port = 53317, MulticastPort = 53317;
    internal bool Discovery = true;
    internal TimeSpan ApprovalTimeout = TimeSpan.FromSeconds(60);
    // Vrai : la carte est masquée (mode silencieux), le délai de réponse ne court pas ; il repart entier ensuite.
    internal Func<bool> HoldApproval = () => false;
    // Borne absolue d'une demande en attente, carte masquée comprise : à l'expiration elle est refusée.
    internal TimeSpan MaxApprovalWait = TimeSpan.FromMinutes(10);
    internal TimeSpan SessionIdle = TimeSpan.FromMinutes(2);
    // Délai de chaque requête (TLS, en-têtes, corps JSON) et d'inactivité pendant un envoi de fichier.
    internal TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    internal TimeSpan UploadIdle = TimeSpan.FromSeconds(60);
    internal TimeSpan Cooldown = TimeSpan.FromSeconds(30);
    // Envois de fichiers en parallèle, demande en attente et annulation compris.
    internal int ConnectionsPerAddress = 8;
}

// Freine une adresse qui insiste : après un refus, ou au-delà de trois abandons en une minute. Mémoire bornée, sans minuterie.
internal sealed class RequestCooldown
{
    internal const int MaxAddresses = 256, ToleratedDrops = 3;
    static readonly long DropWindow = 60_000;
    sealed class Entry
    {
        internal long Until, Seen;
        internal readonly Queue<long> Drops = new();
    }
    readonly Dictionary<IPAddress, Entry> entries = new();
    readonly long duration;
    internal Func<long> Clock = () => Environment.TickCount64;

    internal RequestCooldown(TimeSpan duration) => this.duration = (long)duration.TotalMilliseconds;

    internal int Count
    {
        get
        {
            lock (entries)
                return entries.Count;
        }
    }

    internal bool Blocked(IPAddress ip)
    {
        lock (entries)
            return entries.TryGetValue(ip, out var e) && Clock() < e.Until;
    }

    internal void Refused(IPAddress ip)
    {
        lock (entries)
            Touch(ip).Until = Clock() + duration;
    }

    internal void Dropped(IPAddress ip)
    {
        lock (entries)
        {
            var e = Touch(ip);
            long now = Clock();
            while (e.Drops.Count > 0 && now - e.Drops.Peek() >= DropWindow)
                e.Drops.Dequeue();
            e.Drops.Enqueue(now);
            if (e.Drops.Count <= ToleratedDrops)
                return;
            e.Drops.Dequeue();
            e.Until = now + duration;
        }
    }

    Entry Touch(IPAddress ip)
    {
        if (!entries.TryGetValue(ip, out var e))
        {
            if (entries.Count >= MaxAddresses)
                entries.Remove(entries.MinBy(p => p.Value.Seen).Key);
            entries[ip] = e = new Entry();
        }
        e.Seen = Clock();
        return e;
    }
}

internal sealed class LsDevice
{
    internal string Fingerprint = "", Alias = "", Model = "", Type = "mobile", Protocol = "https";
    internal IPAddress Ip = IPAddress.None;
    internal int Port = 53317;
}

internal sealed class LsFile
{
    internal string Id = "", Name = "", Token = "", Sha256 = "", Mime = "";
    internal long Size;
    internal bool Done, Active;
}

internal sealed class LsSession
{
    internal string Id = Guid.NewGuid().ToString("N"), Fingerprint = "", Alias = "";
    internal IPAddress Ip = IPAddress.None;
    internal Dictionary<string, LsFile> Files = new();
    internal long LastActivity = Environment.TickCount64;
    // Annulation décidée par l'utilisateur depuis la carte : interrompt l'envoi de fichier en cours.
    internal CancellationTokenSource Cts = new();
}

internal sealed class LocalSendService : IDisposable
{
    const string Api = "/api/localsend/v2/";
    static readonly IPAddress Group = IPAddress.Parse("224.0.0.167");
    readonly LinkContext ctx;
    readonly LocalSendOptions opt;
    readonly X509Certificate2 cert;
    readonly string fingerprint, alias;
    readonly ConcurrentDictionary<string, LsDevice> devices = new();
    readonly CancellationTokenSource cts = new();
    readonly object gate = new();
    readonly SemaphoreSlim connections = new(32, 32);
    readonly OutboundGate outbound = new();
    readonly Dictionary<IPAddress, int> perAddress = new();
    readonly RequestCooldown cooldown;
    TcpListener? listener;
    Socket? udp;
    LsSession? session;
    bool preparing, disposed;
    // Adresse de la demande en attente de l'utilisateur (null sinon) : elle seule peut l'annuler.
    IPAddress? asking;

    internal int TcpPort
    {
        get; private set;
    }
    internal string Fingerprint => fingerprint;

    internal LocalSendService(LinkContext ctx, LocalSendOptions options)
    {
        this.ctx = ctx;
        opt = options;
        cooldown = new RequestCooldown(options.Cooldown);
        alias = LinkContext.SafeName(ctx.DeviceName, "Winlestia");
        cert = LinkCertificates.LoadOrCreate(Path.Combine(ctx.Store.Dir, "localsend.pfx"), "CN=LocalSend User, O=Winlestia", _ => true);
        fingerprint = LinkCertificates.Fingerprint(cert);
    }

    void L(string message) => ctx.Log.Write("localsend", message);

    internal void Start()
    {
        FileNameSanitizer.RemoveLeftoverParts(ctx.Inbox);
        listener = new TcpListener(IPAddress.Any, opt.Port);
        listener.Start();
        TcpPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        L("start: HTTPS listener bound on 0.0.0.0:" + TcpPort + " fingerprint=" + fingerprint[..Math.Min(12, fingerprint.Length)]
            + " discovery=" + opt.Discovery);
        _ = Task.Run(() => AcceptLoopAsync(cts.Token));
        if (!opt.Discovery)
            return;
        try
        {
            udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            udp.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Bind(new IPEndPoint(IPAddress.Any, opt.MulticastPort));
            JoinGroups();
            var socket = udp;
            L("start: multicast UDP bound on port " + opt.MulticastPort);
            _ = Task.Run(() => UdpLoopAsync(socket, cts.Token));
        }
        catch (SocketException ex)
        {
            L("start: multicast UDP bind FAILED (" + ex.SocketErrorCode + ")");
            Store.Log("Link: multicast LocalSend indisponible (" + ex.SocketErrorCode + ")");
            udp?.Dispose();
            udp = null;
        }
        Announce();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        L("stop: service disposed");
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException) { }
        try
        {
            listener?.Stop();
        }
        catch (SocketException) { }
        udp?.Dispose();
        lock (gate)
            session = null;
        cert.Dispose();
    }

    readonly HashSet<IPAddress> joined = new();

    // Rejoint le groupe multicast sur les interfaces LAN réelles uniquement et quitte celles qui ont disparu (rappelé à chaque changement
    // réseau).
    void JoinGroups()
    {
        var socket = udp;
        if (socket == null)
            return;
        lock (joined)
        {
            var current = LocalSendInterfaces.Current();
            foreach (var gone in joined.Where(ip => !current.Any(n => n.Address.Equals(ip))).ToList())
            {
                try
                {
                    socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.DropMembership, new MulticastOption(Group, gone));
                }
                catch (SocketException) { }
                joined.Remove(gone);
                L("multicast group left on " + gone);
            }
            foreach (var nic in current)
            {
                if (joined.Contains(nic.Address))
                    continue;
                try
                {
                    socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group, nic.Address));
                    joined.Add(nic.Address);
                    L("multicast group joined on " + nic.Name + " " + nic.Address);
                }
                catch (SocketException ex)
                {
                    L("multicast join on " + nic.Name + " " + nic.Address + " failed (" + ex.SocketErrorCode
                    + ")");
                }
            }
        }
    }

    // ---- découverte ----

    internal JsonObject Info(bool? announce = null)
    {
        var info = new JsonObject
        {
            ["alias"] = alias,
            ["version"] = "2.0",
            ["deviceModel"] = "Windows",
            ["deviceType"] = "desktop",
            ["fingerprint"] = fingerprint,
            ["port"] = TcpPort,
            ["protocol"] = "https",
            ["download"] = false
        };
        if (announce != null)
            info["announce"] = announce;
        return info;
    }

    // Annonce au démarrage puis 1 s et 3 s plus tard (pas de minuterie permanente) ; relancée à chaque changement réseau.
    internal void Announce()
    {
        if (!opt.Discovery || disposed)
            return;
        byte[] payload = Encoding.UTF8.GetBytes(Info(true).ToJsonString());
        _ = Task.Run(async () =>
        {
            try
            {
                int previous = 0;
                foreach (int at in new[] { 0, 1000, 3000 })
                {
                    if (at > previous)
                        await Task.Delay(at - previous, cts.Token).ConfigureAwait(false);
                    previous = at;
                    SendMulticast(payload, LocalSendInterfaces.Current(), "announce");
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        });
    }

    // Envoie un datagramme au groupe 224.0.0.167 depuis chacune des interfaces données (IP_MULTICAST_IF positionné par socket).
    void SendMulticast(byte[] payload, IEnumerable<LanInterface> ifaces, string what)
    {
        bool any = false;
        foreach (var nic in ifaces)
        {
            any = true;
            try
            {
                using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                s.Bind(new IPEndPoint(nic.Address, 0));
                s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, nic.Address.GetAddressBytes());
                s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
                s.SendTo(payload, new IPEndPoint(Group, opt.MulticastPort));
                L("multicast " + what + " sent on " + nic.Name + " " + nic.Address);
            }
            catch (SocketException ex)
            {
                L("multicast " + what + " on " + nic.Name + " " + nic.Address + " FAILED (" + ex.SocketErrorCode
                + ")");
            }
        }
        if (!any)
            L("multicast " + what + " skipped: no LAN interface up");
    }

    // Changement de réseau : les appareils vus ne sont plus garantis, on les oublie et on ré-annonce.
    internal void NetworkChanged()
    {
        devices.Clear();
        ctx.Changed();
        JoinGroups();
        Announce();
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
                var dev = ParseDevice(Encoding.UTF8.GetString(buffer, 0, r.ReceivedBytes), from.Address, out bool announce);
                if (dev == null || !Remember(dev))
                    continue;
                L("announce received from " + dev.Ip + ":" + dev.Port + " alias=" + dev.Alias + " announce=" + announce);
                if (announce && outbound.TryEnter(dev.Ip))
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await AnswerAnnounceAsync(dev).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is not OutOfMemoryException)
                        {
                            L("answer announce to " + dev.Ip + " FAILED : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 160));
                        }
                        finally { outbound.Leave(); }
                    });
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { if (ct.IsCancellationRequested || disposed) break; }
        }
    }

    LsDevice? ParseDevice(string json, IPAddress ip, out bool announce)
    {
        announce = false;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o)
                return null;
            string? fp = o["fingerprint"]?.GetValue<string>(), al = o["alias"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(fp) || fp.Length > 128 || fp == fingerprint || string.IsNullOrWhiteSpace(al))
                return null;
            string version = o["version"] is JsonValue v && v.TryGetValue(out string? vs) ? vs ?? "2.0" : "2.0";
            if (!version.StartsWith("2", StringComparison.Ordinal))
                return null;
            int port = o["port"] is JsonValue pv && pv.TryGetValue(out int p) ? p : 53317;
            // Jamais de transport en clair : une annonce « http » est ignorée.
            if (o["protocol"] is JsonValue sv && sv.TryGetValue(out string? s) && s == "http")
                return null;
            string protocol = "https";
            announce = o["announce"] is JsonValue av && av.TryGetValue(out bool a) && a;
            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();
            return new LsDevice
            {
                Fingerprint = fp,
                Alias = LinkContext.SafeName(al, "Appareil"),
                Port = port is > 0 and <= 65535 ? port : 53317,
                Model = o["deviceModel"] is JsonValue m && m.TryGetValue(out string? ms) ? ms ?? "" : "",
                Type = o["deviceType"] is JsonValue t && t.TryGetValue(out string? ts) ? ts ?? "mobile" : "mobile",
                Protocol = protocol,
                Ip = ip
            };
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    bool Remember(LsDevice dev)
    {
        if (devices.Count >= 64 && !devices.ContainsKey(dev.Fingerprint))
            return false;
        bool same = devices.TryGetValue(dev.Fingerprint, out var old) && old.Alias == dev.Alias && old.Type == dev.Type
            && old.Port == dev.Port && old.Ip.Equals(dev.Ip);
        devices[dev.Fingerprint] = dev;
        if (!same)
            ctx.Changed();
        return true;
    }

    HttpClient Client(string pinnedFingerprint, TimeSpan connectTimeout)
    {
        var handler = new SocketsHttpHandler { ConnectTimeout = connectTimeout, UseProxy = false };
        // Certificat auto-signé : l'empreinte connue de l'appareil fait foi (SHA-256 du DER).
        handler.SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = (_, c, _, _) =>
                c != null && string.Equals(LinkCertificates.Fingerprint(c), pinnedFingerprint, StringComparison.OrdinalIgnoreCase),
            // Le téléphone peut exiger un certificat client : on présente celui dont l'empreinte est annoncée.
            LocalCertificateSelectionCallback = (_, _, _, _, _) => cert
        };
        return new HttpClient(handler, true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    static string HostOf(IPAddress ip) => ip.AddressFamily == AddressFamily.InterNetworkV6 ? "[" + ip + "]" : ip.ToString();

    async Task AnswerAnnounceAsync(LsDevice dev)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var result = await LocalSendRegister.PostAsync(dev.Ip, dev.Port, Info().ToJsonString(), dev.Fingerprint, cert,
            timeout.Token).ConfigureAwait(false);
        if (result.Ok)
        {
            L("register reply to " + dev.Ip + ":" + dev.Port + " ok (" + result.Reason + ")");
            return;
        }
        L("register reply to " + dev.Ip + ":" + dev.Port + " FAILED : " + result.Reason + " (falling back to multicast reply)");
        // Repli prévu par le protocole : réponse multicast avec announce = false, depuis l'interface du sous-réseau de l'appareil.
        var all = LocalSendInterfaces.Current();
        var via = LocalSendInterfaces.For(all, dev.Ip);
        SendMulticast(Encoding.UTF8.GetBytes(Info(false).ToJsonString()), via != null ? new[] { via } : all,
            "fallback reply (announce=false)");
    }

    // ---- serveur ----

    async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var tcp = await listener!.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                EnableKeepAlive(tcp.Client);
                if (!await connections.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
                {
                    tcp.Dispose();
                    continue;
                }
                var from = (tcp.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;
                if (!Enter(from))
                {
                    connections.Release();
                    tcp.Dispose();
                    continue;
                }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await HandleClientAsync(tcp, ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        Leave(from);
                        connections.Release();
                    }
                });
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { if (ct.IsCancellationRequested || disposed) break; }
        }
    }

    // Un appareil parti sans fermer TCP (Wi-Fi coupé, veille) est détecté en une minute environ : la lecture en attente échoue.
    internal static void EnableKeepAlive(Socket socket)
    {
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    bool Enter(IPAddress from)
    {
        lock (perAddress)
        {
            perAddress.TryGetValue(from, out int open);
            if (open >= opt.ConnectionsPerAddress)
                return false;
            perAddress[from] = open + 1;
            return true;
        }
    }

    void Leave(IPAddress from)
    {
        lock (perAddress)
        {
            if (--perAddress[from] <= 0)
                perAddress.Remove(from);
        }
    }

    async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
    {
        using (tcp)
        {
            string peer = tcp.Client.RemoteEndPoint?.ToString() ?? "?";
            try
            {
                using var ssl = new SslStream(tcp.GetStream(), false);
                using var hs = CancellationTokenSource.CreateLinkedTokenSource(ct);
                hs.CancelAfter(opt.RequestTimeout);
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = cert,
                    ClientCertificateRequired = false,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck
                }, hs.Token).ConfigureAwait(false);
                var reader = new LineReader(ssl);
                var req = await MiniHttpRequest.ParseAsync(reader, hs.Token).ConfigureAwait(false);
                if (req == null)
                    return;
                var remote = ((IPEndPoint)tcp.Client.RemoteEndPoint!).Address;
                if (remote.IsIPv4MappedToIPv6)
                    remote = remote.MapToIPv4();
                int status;
                string? body;
                // Délai propre à la requête : un client qui n'envoie plus rien est lâché, sans bloquer le service.
                using var rt = CancellationTokenSource.CreateLinkedTokenSource(ct);
                rt.CancelAfter(opt.RequestTimeout);
                try
                {
                    (status, body) = await RouteAsync(req, remote, ct, rt.Token).ConfigureAwait(false);
                }
                catch (InvalidDataException) { (status, body) = (400, null); }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or System.Text.Json
                    .JsonException or FormatException)
                {
                    L("request from " + remote + " FAILED : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 120));
                    Store.Log("Link: requête LocalSend en échec : " + ex.GetType().Name);
                    (status, body) = (500, null);
                }
                L("inbound " + req.Method + " " + (req.Path.StartsWith(Api, StringComparison.Ordinal) ? req.Path[Api.Length..].TrimEnd('/')
                    : "(other)")
                    + " from " + remote + " -> " + status);
                using var wt = CancellationTokenSource.CreateLinkedTokenSource(ct);
                wt.CancelAfter(opt.RequestTimeout);
                await MiniHttp.WriteAsync(ssl, status, body, wt.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or AuthenticationException or OperationCanceledException or InvalidDataException
                or SocketException or ObjectDisposedException)
            {
                L("connection from " + peer + " ended : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 120));
            }
        }
    }

    async Task<(int, string?)> RouteAsync(MiniHttpRequest req, IPAddress remote, CancellationToken ct, CancellationToken rt)
    {
        if (!req.Path.StartsWith(Api, StringComparison.Ordinal))
            return (404, null);
        string route = req.Path[Api.Length..].TrimEnd('/');
        switch (req.Method + " " + route)
        {
            case "GET info":
                return (200, Info().ToJsonString());
            case "POST register":
                {
                    var body = JsonNode.Parse(await req.ReadAllAsync(65536, rt).ConfigureAwait(false));
                    var dev = body == null ? null : ParseDevice(body.ToJsonString(), remote, out _);
                    if (dev != null)
                        Remember(dev);
                    return (200, Info().ToJsonString());
                }
            case "POST prepare-upload":
                return await PrepareUploadAsync(req, remote, ct, rt).ConfigureAwait(false);
            case "POST upload":
                return await UploadAsync(req, remote, ct).ConfigureAwait(false);
            case "POST cancel":
                return Cancel(req, remote);
            default:
                return (404, null);
        }
    }

    async Task<(int, string?)> PrepareUploadAsync(MiniHttpRequest req, IPAddress remote, CancellationToken ct, CancellationToken rt)
    {
        var root = JsonNode.Parse(await req.ReadAllAsync(4 << 20, rt).ConfigureAwait(false)) as JsonObject;
        if (root?["info"] is not JsonObject info || root["files"] is not JsonObject files || files.Count is 0 or > 1000)
            return (400, null);
        string? fp = info["fingerprint"] is JsonValue fv && fv.TryGetValue(out string? f) ? f : null;
        if (string.IsNullOrWhiteSpace(fp) || fp.Length > 128 || fp == fingerprint)
            return (400, null);
        string from = LinkContext.SafeName(info["alias"] is JsonValue av && av.TryGetValue(out string? a) ? a : "", "Appareil");
        string kind = DeviceKind(info["deviceType"] is JsonValue dv && dv.TryGetValue(out string? dt) ? dt : null,
            info["deviceModel"] is JsonValue mv && mv.TryGetValue(out string? dm) ? dm : null);
        var parsed = new Dictionary<string, LsFile>();
        long total = 0;
        foreach (var (key, node) in files)
        {
            if (node is not JsonObject fo || fo["size"] is not JsonValue sv || !sv.TryGetValue(out long size) || size < 0
                || key.Length > 128)
                return (400, null);
            string name = fo["fileName"] is JsonValue nv && nv.TryGetValue(out string? n) ? n ?? "" : "";
            string mime = fo["fileType"] is JsonValue tv && tv.TryGetValue(out string? t) ? t ?? "" : "";
            string sha = fo["sha256"] is JsonValue hv && hv.TryGetValue(out string? h) ? h ?? "" : "";
            if (sha.Length != 0 && (sha.Length != 64 || !sha.All(Uri.IsHexDigit)))
                sha = "";
            if (size > long.MaxValue - total)
                return (400, null);
            total += size;
            parsed[key] = new LsFile
            {
                Id = key,
                Name = FileNameSanitizer.Clean(name),
                Size = size,
                Sha256 = sha.ToLowerInvariant(),
                Mime = mime.Length > 100 ? "" : mime,
                Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()
            };
        }
        if (cooldown.Blocked(remote))
            return (429, null);
        lock (gate)
        {
            // Une session abandonnée (plus aucune activité depuis SessionIdle) ne bloque pas la suivante : pas de minuterie, test à la
            // demande.
            if (preparing || session != null && Environment.TickCount64 - session.LastActivity < opt.SessionIdle.TotalMilliseconds)
                return (409, null);
            session = null;
            preparing = true;
        }
        try
        {
            try
            {
                ctx.EnsureRoom(total);
            }
            catch (IOException)
            {
                // Après le contrôle d'occupation : un prepare-upload non sollicité ne remplace pas la carte d'une réception en cours.
                if (!ctx.Incoming.Active)
                {
                    _ = ctx.Incoming.Request(fp, from, kind, parsed.Count, total, Array.Empty<PairFile>());
                    ctx.Incoming.Fail("disk_full");
                }
                return (507, null);
            }
            // Empreinte et adresse viennent du client et rien ne lie une preuve à cette connexion : chaque envoi est confirmé
            // par l'utilisateur. (Sonder l'adresse annoncée sur une autre connexion se détourne en relayant vers le vrai téléphone.)
            var gone = req.WaitForDisconnectAsync();
            lock (gate)
                asking = remote;
            var decision = ctx.Incoming.Request(fp, from, kind, parsed.Count, total,
                parsed.Values.Take(IncomingBook.MaxListed).Select(f => new PairFile
                {
                    Name = f.Name,
                    Size = f.Size,
                    Kind = LinkFiles.Kind(f.Name, f.Mime)
                }));
            string requestId = ctx.Incoming.RequestId;
            ctx.Notify("Winlestia Link", from + " — " + parsed.Count);
            using (var wait = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var limit = ApprovalLimitAsync(wait.Token);
                await Task.WhenAny(decision, gone, limit).ConfigureAwait(false);
                wait.Cancel();
            }
            if (gone.IsCompleted)
            {
                L("request from " + remote + " dropped by the sender");
                ctx.Incoming.Cancel();
                cooldown.Dropped(remote);
                return (403, null);
            }
            if (!decision.IsCompleted)
                ctx.Incoming.Resolve(requestId, false);
            if (!await decision.ConfigureAwait(false))
            {
                // Refusée (ou laissée sans réponse) : attente. Annulée par le téléphone : tolérée tant que cela reste rare.
                string outcome = ctx.Incoming.State;
                if (outcome == "refused")
                    cooldown.Refused(remote);
                else if (outcome == "cancelled")
                    cooldown.Dropped(remote);
                return (403, null);
            }
            ctx.Store.RememberLocalSend(fp, from);
            var created = new LsSession { Fingerprint = fp, Alias = from, Ip = remote, Files = parsed };
            lock (gate)
            {
                // Annulée depuis la carte ou par le téléphone juste après l'acceptation : pas de session.
                if (ctx.Incoming.State != "accepted")
                    return (403, null);
                session = created;
            }
            _ = ExpireAsync(created);
            var tokens = new JsonObject();
            foreach (var file in parsed.Values)
                tokens[file.Id] = file.Token;
            return (200, new JsonObject { ["sessionId"] = created.Id, ["files"] = tokens }.ToJsonString());
        }
        finally
        {
            lock (gate)
            {
                preparing = false;
                asking = null;
            }
        }
    }

    // Une réception en erreur met fin à la session : plus de fichiers acceptés ensuite, la carte garde l'erreur.
    void EndSession(LsSession s)
    {
        lock (gate)
        {
            if (session == s)
                session = null;
        }
        try
        {
            s.Cts.Cancel();
        }
        catch (ObjectDisposedException) { }
    }

    // Le téléphone disparaît après l'acceptation : un seul délai, réarmé tant qu'un fichier est en cours ou récent, puis échec.
    // Délai de réponse de la carte. Minuterie bornée à la durée d'une demande en attente.
    async Task ApprovalLimitAsync(CancellationToken ct)
    {
        var deadline = Task.Delay(opt.MaxApprovalWait, ct);
        var slice = TimeSpan.FromTicks(Math.Max(1, opt.ApprovalTimeout.Ticks / 12));
        var left = opt.ApprovalTimeout;
        while (left > TimeSpan.Zero)
        {
            bool held = opt.HoldApproval();
            await await Task.WhenAny(Task.Delay(slice, ct), deadline).ConfigureAwait(false);
            if (deadline.IsCompleted)
                return;
            left = held || opt.HoldApproval() ? opt.ApprovalTimeout : left - slice;
        }
    }

    async Task ExpireAsync(LsSession s)
    {
        try
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, s.Cts.Token);
            var delay = opt.UploadIdle;
            while (true)
            {
                await Task.Delay(delay, wait.Token).ConfigureAwait(false);
                lock (gate)
                {
                    if (session != s)
                        return;
                    delay = s.Files.Values.Any(f => f.Active)
                        ? opt.UploadIdle
                        : opt.UploadIdle - TimeSpan.FromMilliseconds(Environment.TickCount64 - s.LastActivity);
                    if (delay > TimeSpan.Zero)
                        continue;
                    session = null;
                }
                L("session from " + s.Ip + " abandoned by the sender");
                ctx.Incoming.Fail("interrupted");
                s.Cts.Cancel();
                return;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
    }

    async Task<(int, string?)> UploadAsync(MiniHttpRequest req, IPAddress remote, CancellationToken ct)
    {
        if (!req.Query.TryGetValue("sessionId", out string? sid) || !req.Query.TryGetValue("fileId", out string? fid)
            || !req.Query.TryGetValue("token", out string? token))
            return (400, null);
        LsSession? s;
        LsFile? file;
        lock (gate)
        {
            s = session;
            file = null;
            if (s == null || s.Id != sid || !s.Ip.Equals(remote))
                return (403, null);
            if (!s.Files.TryGetValue(fid, out file) || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(file.Token),
                Encoding.ASCII.GetBytes(token)))
                return (403, null);
            if (file.Done || file.Active)
                return (409, null);
            file.Active = true;
            s.LastActivity = Environment.TickCount64;
        }
        if (req.HasContentLength && req.ContentLength != file.Size)
        {
            lock (gate)
                file.Active = false;
            return (400, null);
        }
        var transfer = ctx.Transfers.Begin(s.Fingerprint, file.Name, "in");
        int index = s.Files.Values.ToList().IndexOf(file) + 1;
        string? path = null;
        try
        {
            using var output = FileNameSanitizer.CreatePart(ctx.Inbox, out path, out bool marked);
            if (!marked)
                L("received file not marked as coming from the Internet (no alternate data streams?)");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received = 0;
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct, s.Cts.Token);
            idle.CancelAfter(opt.UploadIdle);
            await req.ReadBodyAsync(async chunk =>
            {
                idle.CancelAfter(opt.UploadIdle);
                hash.AppendData(chunk.Span);
                await output.WriteAsync(chunk, idle.Token).ConfigureAwait(false);
                received += chunk.Length;
                s.LastActivity = Environment.TickCount64;
                ctx.Transfers.Progress(transfer, file.Size == 0 ? 1 : (double)received / file.Size);
                ctx.Incoming.Progress(index, file.Name, received);
            }, file.Size, idle.Token).ConfigureAwait(false);
            if (received != file.Size)
            {
                await output.DisposeAsync().ConfigureAwait(false);
                File.Delete(path!);
                ctx.Transfers.Finish(transfer, "Taille reçue incorrecte");
                ctx.Incoming.Fail("interrupted");
                EndSession(s);
                lock (gate)
                    file.Active = false;
                return (400, null);
            }
            string digest = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            await output.DisposeAsync().ConfigureAwait(false);
            if (file.Sha256.Length != 0 && digest != file.Sha256)
            {
                File.Delete(path!);
                ctx.Transfers.Finish(transfer, "Somme de contrôle incorrecte");
                ctx.Incoming.Fail("checksum");
                EndSession(s);
                lock (gate)
                    file.Active = false;
                return (422, null);
            }
            path = FileNameSanitizer.MoveToUnique(path, ctx.Inbox, file.Name);
            string saved = path;
            // Complet : une erreur ultérieure (notification...) ne doit plus le supprimer.
            path = null;
            string finalName = Path.GetFileName(saved);
            bool allDone;
            lock (gate)
            {
                file.Done = true;
                file.Active = false;
                s.LastActivity = Environment.TickCount64;
                // Sous le même verrou que Done : l'envoi parallèle qui voit « tout reçu » a déjà tous les fichiers dans la carte.
                ctx.Incoming.FileDone(saved, file.Size);
                allDone = s.Files.Values.All(x => x.Done);
                if (session == s && allDone)
                    session = null;
            }
            ctx.Transfers.Finish(transfer);
            if (allDone)
            {
                ctx.Incoming.Finish(ctx.Inbox);
                s.Cts.Cancel();
            }
            ctx.Transfers.Received(saved, finalName, file.Size, s.Alias);
            ctx.Notify("Winlestia Link", finalName + " — " + s.Alias);
            return (200, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (path != null)
                try
                {
                    File.Delete(path);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            lock (gate)
                file.Active = false;
            L("receive file FAILED : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 160));
            ctx.Transfers.Finish(transfer, ex is OperationCanceledException ? "Délai dépassé" : ex.Message);
            ctx.Incoming.Fail(ex is IOException io && (io.HResult & 0xFFFF) is 0x70 or 0x27 ? "disk_full" : "interrupted");
            EndSession(s);
            if (ex is InvalidDataException)
                return (400, null);
            if (ex is IOException or OperationCanceledException)
                throw;
            return (500, null);
        }
    }

    (int, string?) Cancel(MiniHttpRequest req, IPAddress remote)
    {
        req.Query.TryGetValue("sessionId", out string? sid);
        LsSession? ended = null;
        bool request;
        lock (gate)
        {
            // Avant l'acceptation, le téléphone n'a pas encore d'identifiant de session : l'adresse fait foi.
            request = asking != null && asking.Equals(remote);
            if (session != null && session.Id == sid && session.Ip.Equals(remote))
            {
                ended = session;
                session = null;
            }
        }
        if (request || ended != null)
            ctx.Incoming.Cancel();
        ended?.Cts.Cancel();
        ctx.Changed();
        return (200, null);
    }

    // Annulation depuis la carte : la session est abandonnée, l'envoi en cours est interrompu (le fichier partiel est supprimé
    // par le chemin d'erreur d'UploadAsync) et la carte disparaît.
    internal void CancelIncoming()
    {
        LsSession? s;
        lock (gate)
        {
            s = session;
            session = null;
        }
        ctx.Incoming.Clear();
        s?.Cts.Cancel();
        ctx.Changed();
    }

    static string DeviceKind(string? type, string? model)
    {
        if (model != null && (model.Contains("ipad", StringComparison.OrdinalIgnoreCase)
            || model.Contains("tablet", StringComparison.OrdinalIgnoreCase)))
            return "tablet";
        return type == "mobile" ? "phone" : "computer";
    }

    // ---- client : envoi vers un téléphone ----

    internal async Task SendFilesAsync(string deviceFingerprint, IReadOnlyList<string> paths)
    {
        if (!devices.TryGetValue(deviceFingerprint, out var dev))
            throw new InvalidOperationException("Appareil injoignable");
        var files = paths.Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p)).Select(p => new FileInfo(p)).Take(100).ToList();
        if (files.Count == 0)
            return;
        // Toujours https, certificat épinglé sur l'empreinte de l'appareil choisi par l'utilisateur (la clé demandée, pas l'annonce).
        string baseUrl = "https://" + HostOf(dev.Ip) + ":" + dev.Port + Api;
        using var http = Client(deviceFingerprint, TimeSpan.FromSeconds(10));
        var transfers = new Dictionary<string, LinkTransfer>();
        var ids = new Dictionary<string, FileInfo>();
        var manifest = new JsonObject();
        foreach (var f in files)
        {
            string id = Guid.NewGuid().ToString("N");
            ids[id] = f;
            manifest[id] = new JsonObject
            {
                ["id"] = id,
                ["fileName"] = f.Name,
                ["size"] = f.Length,
                ["fileType"] = MimeType(f.Extension),
                ["metadata"] = new JsonObject { ["modified"] = f.LastWriteTimeUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") }
            };
            transfers[id] = ctx.Transfers.Begin(dev.Fingerprint, f.Name, "out");
        }
        string? sessionId = null;
        try
        {
            using var prepare = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            prepare.CancelAfter(TimeSpan.FromMinutes(2));
            using var content = new StringContent(new JsonObject { ["info"] = Info(), ["files"] = manifest }.ToJsonString(), Encoding.UTF8,
                "application/json");
            using var answer = await http.PostAsync(baseUrl + "prepare-upload", content, prepare.Token).ConfigureAwait(false);
            if ((int)answer.StatusCode == 204)
            {
                foreach (var t in transfers.Values)
                    ctx.Transfers.Finish(t);
                return;
            }
            if (!answer.IsSuccessStatusCode)
                throw new IOException((int)answer.StatusCode switch
                {
                    403 => "Refusé par l'appareil",
                    409 => "Appareil occupé",
                    401 => "Code PIN requis",
                    429 => "Trop de demandes",
                    var c => "Erreur " + c
                });
            var reply = JsonNode.Parse(await answer.Content.ReadAsStringAsync(prepare.Token).ConfigureAwait(false)) as JsonObject;
            sessionId = reply?["sessionId"]?.GetValue<string>();
            var tokens = reply?["files"] as JsonObject;
            if (sessionId == null || tokens == null)
                throw new IOException("Réponse invalide");
            foreach (var (id, file) in ids)
            {
                // Un fichier absent de la réponse a été écarté par le téléphone.
                if (tokens[id]?.GetValue<string>() is not { } token)
                {
                    ctx.Transfers.Finish(transfers[id], "Ignoré par l'appareil");
                    continue;
                }
                var transfer = transfers[id];
                try
                {
                    using var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
                        FileOptions.Asynchronous | FileOptions.SequentialScan);
                    using var body = new StreamContent(new ProgressStream(input,
                        v => ctx.Transfers.Progress(transfer, file.Length == 0 ? 1 : (double)v / file.Length)));
                    body.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
                    body.Headers.ContentLength = file.Length;
                    string url = baseUrl + "upload?sessionId=" + Uri.EscapeDataString(sessionId) + "&fileId=" + Uri.EscapeDataString(id)
                        + "&token=" + Uri.EscapeDataString(token);
                    using var up = await http.PostAsync(url, body, cts.Token).ConfigureAwait(false);
                    if (!up.IsSuccessStatusCode)
                        throw new IOException("Erreur " + (int)up.StatusCode);
                    ctx.Transfers.Finish(transfer);
                }
                catch (Exception ex) when (ex is IOException or HttpRequestException)
                {
                    ctx.Transfers.Finish(transfer, ex.Message);
                    throw;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException or System.Text.Json
            .JsonException)
        {
            L("send FAILED : " + ex.GetType().Name + " " + LinkLog.Clip(ex.Message, 160));
            foreach (var t in transfers.Values.Where(t => !t.Done))
                ctx.Transfers.Finish(t, ex is OperationCanceledException ? "Délai dépassé" : ex.Message);
            if (sessionId != null)
                try
                {
                    using var bye = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    using var _ = await http.PostAsync(baseUrl + "cancel?sessionId=" + Uri.EscapeDataString(sessionId), null,
                        bye.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
        }
    }

    static string MimeType(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        ".mp4" => "video/mp4",
        ".mov" => "video/quicktime",
        ".mp3" => "audio/mpeg",
        ".pdf" => "application/pdf",
        ".txt" => "text/plain",
        ".zip" => "application/zip",
        _ => "application/octet-stream"
    };

    sealed class ProgressStream : Stream
    {
        readonly Stream inner;
        readonly Action<long> report;
        long read;
        internal ProgressStream(Stream inner, Action<long> report)
        {
            this.inner = inner;
            this.report = report;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position
        {
            get => read; set => throw new NotSupportedException();
        }
        public override void Flush()
        {
        }
        public override int Read(byte[] buffer, int offset, int count) => Track(inner.Read(buffer, offset, count));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            => Track(await inner.ReadAsync(buffer, ct).ConfigureAwait(false));
        int Track(int n)
        {
            read += n;
            report(read);
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // ---- appareils ----

    internal void Trust(string deviceFingerprint)
    {
        if (devices.TryGetValue(deviceFingerprint, out var dev))
            ctx.Store.RememberLocalSend(deviceFingerprint, dev.Alias);
        ctx.Changed();
    }

    internal void Forget(string deviceFingerprint)
    {
        ctx.Store.ForgetLocalSend(deviceFingerprint);
        ctx.Store.ForgetTrusted(deviceFingerprint);
        ctx.Changed();
    }

    internal List<JsonNode> Snapshot()
    {
        var list = new List<JsonNode>();
        var known = ctx.Store.KnownLocalSend;
        foreach (var d in devices.Values)
            list.Add(Describe(d.Fingerprint, d.Alias, d.Type, known.ContainsKey(d.Fingerprint), true));
        foreach (var (fp, name) in known)
            if (!devices.ContainsKey(fp))
                list.Add(Describe(fp, name, "mobile", true, false));
        return list;
    }

    static JsonNode Describe(string id, string name, string type, bool paired, bool reachable) => new JsonObject
    {
        ["id"] = id,
        ["name"] = name,
        ["type"] = type == "mobile" ? "phone" : type,
        ["protocol"] = "localsend",
        ["paired"] = paired,
        ["reachable"] = reachable
    };
}
