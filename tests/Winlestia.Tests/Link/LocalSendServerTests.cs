// Winlestia Link : serveur LocalSend (prepare-upload, upload, 422, 403) interrogé avec HttpClient, certificat auto-signé accepté.
using System;
using System.IO;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PanneauxGlass.Link.LocalSend;
namespace Winlestia.Tests.Link;

public class LocalSendServerTests
{
    sealed class Rig : IDisposable
    {
        internal LinkSandbox Box = new();
        internal PanneauxGlass.Link.LinkContext Ctx;
        internal LocalSendService Server;
        internal HttpClient Http;

        internal Rig(Action<LocalSendOptions>? tweak = null)
        {
            Ctx = Box.Context("ls");
            var options = new LocalSendOptions { Port = 0, Discovery = false };
            tweak?.Invoke(options);
            Server = new LocalSendService(Ctx, options);
            Server.Start();
            var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
            Http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:" + Server.TcpPort + "/api/localsend/v2/") };
        }

        internal Task<HttpResponseMessage> Prepare(byte[] data, string name = "a.txt", string? sha = null, string fp = "peer-fp-1")
        {
            var file = new JsonObject { ["id"] = "f1", ["fileName"] = name, ["size"] = data.Length, ["fileType"] = "text/plain" };
            if (sha != null)
                file["sha256"] = sha;
            var body = new JsonObject
            {
                ["info"] = new JsonObject { ["alias"] = "Phone", ["version"] = "2.0", ["deviceType"] = "mobile", ["fingerprint"] = fp },
                ["files"] = new JsonObject { ["f1"] = file }
            };
            return Http.PostAsync("prepare-upload", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        }

        internal async Task<JsonObject> Accepted(byte[] data, string? sha = null, string name = "a.txt")
        {
            var pending = Prepare(data, name, sha);
            await LinkSandbox.WaitUntil(() => Ctx.Incoming.State == "request");
            Ctx.Incoming.Resolve(Ctx.Incoming.RequestId, true);
            var reply = await pending;
            Assert.Equal(200, (int)reply.StatusCode);
            return JsonNode.Parse(await reply.Content.ReadAsStringAsync())!.AsObject();
        }

        public void Dispose()
        {
            Http.Dispose();
            Server.Dispose();
            Box.Dispose();
        }
    }

    static string Sha(byte[] d) => Convert.ToHexString(SHA256.HashData(d)).ToLowerInvariant();

    [Fact]
    public async Task InfoIsServedOverTlsWithCertificateFingerprint()
    {
        using var rig = new Rig();
        var info = JsonNode.Parse(await rig.Http.GetStringAsync("info"))!;
        Assert.Equal(rig.Server.Fingerprint, (string?)info["fingerprint"]);
        Assert.Equal("https", (string?)info["protocol"]);
    }

    [Fact]
    public async Task PrepareThenUploadStoresTheFileAfterUserApproval()
    {
        using var rig = new Rig();
        byte[] data = Encoding.UTF8.GetBytes("bonjour winlestia");
        var plan = await rig.Accepted(data, Sha(data), "../../a.txt");
        string sid = (string)plan["sessionId"]!, token = (string)plan["files"]!["f1"]!;
        var up = await rig.Http.PostAsync($"upload?sessionId={sid}&fileId=f1&token={token}", new ByteArrayContent(data));
        Assert.Equal(200, (int)up.StatusCode);
        string path = Path.Combine(rig.Ctx.Inbox, "a.txt");
        await LinkSandbox.WaitUntil(() => File.Exists(path));
        Assert.Equal(data, File.ReadAllBytes(path));
        Assert.Equal("a.txt", (string?)rig.Ctx.Transfers.LastReceived!["name"]);
    }

    [Fact]
    public async Task ShaMismatchGives422AndLeavesNoFile()
    {
        using var rig = new Rig();
        byte[] data = Encoding.UTF8.GetBytes("contenu");
        var plan = await rig.Accepted(data, new string('0', 64));
        string sid = (string)plan["sessionId"]!, token = (string)plan["files"]!["f1"]!;
        var up = await rig.Http.PostAsync($"upload?sessionId={sid}&fileId=f1&token={token}", new ByteArrayContent(data));
        Assert.Equal(422, (int)up.StatusCode);
        Assert.False(File.Exists(Path.Combine(rig.Ctx.Inbox, "a.txt")));
    }

    [Fact]
    public async Task RejectedTransferGives403()
    {
        using var rig = new Rig();
        var pending = rig.Prepare(new byte[4]);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, false);
        Assert.Equal(403, (int)(await pending).StatusCode);
    }

    [Fact]
    public async Task WrongTokenOrSessionGives403()
    {
        using var rig = new Rig();
        byte[] data = new byte[8];
        var plan = await rig.Accepted(data);
        string sid = (string)plan["sessionId"]!;
        var bad = await rig.Http.PostAsync($"upload?sessionId={sid}&fileId=f1&token=nope", new ByteArrayContent(data));
        Assert.Equal(403, (int)bad.StatusCode);
        var badSession = await rig.Http.PostAsync("upload?sessionId=zzz&fileId=f1&token=nope", new ByteArrayContent(data));
        Assert.Equal(403, (int)badSession.StatusCode);
    }

    [Fact]
    public async Task SecondSessionWhileBusyGives409()
    {
        using var rig = new Rig();
        await rig.Accepted(new byte[8]);
        var again = await rig.Prepare(new byte[8], "b.txt", null, "other-fp");
        Assert.Equal(409, (int)again.StatusCode);
    }

    [Fact]
    public async Task ChunkedUploadWithoutContentLengthIsStored()
    {
        using var rig = new Rig();
        byte[] data = new byte[5000];
        new Random(7).NextBytes(data);
        var plan = await rig.Accepted(data, Sha(data), "c.bin");
        string url = $"/api/localsend/v2/upload?sessionId={(string)plan["sessionId"]!}&fileId=f1&token={(string)plan["files"]!["f1"]!}";
        using (var ssl = await RawTls(rig.Server.TcpPort))
        {
            var ms = new MemoryStream();
            ms.Write(Encoding.ASCII.GetBytes("POST " + url + " HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n"));
            foreach (var part in new[] { data[..2000], data[2000..] })
            {
                ms.Write(Encoding.ASCII.GetBytes(part.Length.ToString("x") + "\r\n"));
                ms.Write(part);
                ms.Write("\r\n"u8);
            }
            ms.Write("0\r\n\r\n"u8);
            await ssl.WriteAsync(ms.ToArray());
            var buf = new byte[256];
            int n = await ssl.ReadAsync(buf);
            Assert.StartsWith("HTTP/1.1 200", Encoding.ASCII.GetString(buf, 0, n));
        }
        string path = Path.Combine(rig.Ctx.Inbox, "c.bin");
        await LinkSandbox.WaitUntil(() => File.Exists(path));
        Assert.Equal(data, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task ChunkedUploadOfWrongSizeGives400AndLeavesNoFile()
    {
        using var rig = new Rig();
        byte[] data = new byte[100];
        var plan = await rig.Accepted(data, null, "d.bin");
        string url = $"/api/localsend/v2/upload?sessionId={(string)plan["sessionId"]!}&fileId=f1&token={(string)plan["files"]!["f1"]!}";
        using var ssl = await RawTls(rig.Server.TcpPort);
        await ssl.WriteAsync(Encoding.ASCII.GetBytes("POST " + url
            + " HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n10\r\n0123456789abcdef\r\n0\r\n\r\n"));
        var buf = new byte[256];
        int n = await ssl.ReadAsync(buf);
        Assert.StartsWith("HTTP/1.1 400", Encoding.ASCII.GetString(buf, 0, n));
        Assert.False(File.Exists(Path.Combine(rig.Ctx.Inbox, "d.bin")));
    }

    static async Task<SslStream> RawTls(int port)
    {
        var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", port);
        var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync("localhost");
        return ssl;
    }

    static async Task<bool> EndsWithin(SslStream ssl, int milliseconds)
    {
        var buffer = new byte[4096];
        var done = Task.Run(async () =>
        {
            try { while (await ssl.ReadAsync(buffer) > 0) { } }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        });
        return await Task.WhenAny(done, Task.Delay(milliseconds)) == done;
    }

    [Fact]
    public async Task EveryPrepareUploadPromptsEvenForARememberedDevice()
    {
        using var rig = new Rig();
        byte[] data = Encoding.UTF8.GetBytes("un");
        var plan = await rig.Accepted(data);
        var up = await rig.Http.PostAsync($"upload?sessionId={(string)plan["sessionId"]!}&fileId=f1&token={(string)plan["files"]!["f1"]!}",
            new ByteArrayContent(data));
        Assert.Equal(200, (int)up.StatusCode);
        Assert.True(rig.Ctx.Store.IsKnownLocalSend("peer-fp-1"));
        var again = rig.Prepare(new byte[5], "b.txt");
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        var prompt = rig.Ctx.Incoming.Snapshot()!;
        Assert.Equal(1, (int)prompt["fileCount"]!);
        Assert.Equal(5, (long)prompt["total"]!);
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, false);
        Assert.Equal(403, (int)(await again).StatusCode);
    }

    [Fact]
    public async Task TotalSizeOverflowIsRejected()
    {
        using var rig = new Rig();
        var files = new JsonObject();
        foreach (string id in new[] { "f1", "f2" })
            files[id] = new JsonObject { ["id"] = id, ["fileName"] = id, ["size"] = long.MaxValue, ["fileType"] = "x" };
        var body = new JsonObject { ["info"] = new JsonObject { ["alias"] = "P", ["fingerprint"] = "fp-x" }, ["files"] = files };
        var reply = await rig.Http.PostAsync("prepare-upload", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(400, (int)reply.StatusCode);
        Assert.NotEqual("request", rig.Ctx.Incoming.State);
    }

    [Fact]
    public async Task StalledHeadersAreDroppedAfterTheRequestTimeout()
    {
        using var rig = new Rig(o => o.RequestTimeout = TimeSpan.FromMilliseconds(600));
        using var ssl = await RawTls(rig.Server.TcpPort);
        await ssl.WriteAsync(Encoding.ASCII.GetBytes("POST /api/localsend/v2/prepare-upload HTTP/1.1\r\nContent-Le"));
        Assert.True(await EndsWithin(ssl, 6000));
    }

    [Fact]
    public async Task StalledPrepareBodyIsDroppedAndDoesNotBlockTheNextOne()
    {
        using var rig = new Rig(o => o.RequestTimeout = TimeSpan.FromMilliseconds(600));
        using (var ssl = await RawTls(rig.Server.TcpPort))
        {
            await ssl.WriteAsync(Encoding.ASCII.GetBytes(
                "POST /api/localsend/v2/prepare-upload HTTP/1.1\r\nContent-Length: 500\r\n\r\n{\"info\":"));
            Assert.True(await EndsWithin(ssl, 6000));
        }
        await rig.Accepted(new byte[3]);
    }

    [Fact]
    public async Task StalledUploadIsDroppedAndLeavesNoFile()
    {
        using var rig = new Rig(o => o.UploadIdle = TimeSpan.FromMilliseconds(600));
        byte[] data = new byte[1000];
        var plan = await rig.Accepted(data);
        string url = $"/api/localsend/v2/upload?sessionId={(string)plan["sessionId"]!}&fileId=f1&token={(string)plan["files"]!["f1"]!}";
        using (var ssl = await RawTls(rig.Server.TcpPort))
        {
            await ssl.WriteAsync(Encoding.ASCII.GetBytes("POST " + url + " HTTP/1.1\r\nContent-Length: 1000\r\n\r\nabc"));
            Assert.True(await EndsWithin(ssl, 6000));
        }
        Assert.False(File.Exists(Path.Combine(rig.Ctx.Inbox, "a.txt")));
        // La carte est en erreur : la session est terminée proprement, l'expéditeur doit refaire un prepare-upload.
        var retry = await rig.Http.PostAsync(url.Replace("/api/localsend/v2/", ""), new ByteArrayContent(data));
        Assert.Equal(403, (int)retry.StatusCode);
        Assert.Equal("failed", (string?)rig.Ctx.Incoming.Snapshot()!["state"]);
    }

    static async Task<JsonObject> Register(Rig rig, string fingerprint, int port, string protocol = "https")
    {
        var body = new JsonObject
        {
            ["alias"] = "Phone", ["version"] = "2.0", ["deviceType"] = "mobile", ["fingerprint"] = fingerprint, ["port"] = port,
            ["protocol"] = protocol, ["download"] = false
        };
        var reply = await rig.Http.PostAsync("register", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(200, (int)reply.StatusCode);
        return JsonNode.Parse(await reply.Content.ReadAsStringAsync())!.AsObject();
    }

    [Fact]
    public async Task OutgoingTransferRefusesACertificateThatDoesNotMatchTheStoredFingerprint()
    {
        using var sender = new Rig();
        using var receiver = new Rig();
        string file = sender.Box.Dir.Combine("x.txt");
        File.WriteAllText(file, "hello");
        // L'annonce prétend une autre empreinte que le certificat réel du récepteur.
        await Register(sender, "00" + receiver.Server.Fingerprint[2..], receiver.Server.TcpPort);
        await sender.Server.SendFilesAsync("00" + receiver.Server.Fingerprint[2..], new[] { file });
        Assert.NotEqual("request", receiver.Ctx.Incoming.State);
        Assert.False(File.Exists(Path.Combine(receiver.Ctx.Inbox, "x.txt")));
        Assert.Contains("\"error\":\"", sender.Ctx.Transfers.Snapshot().ToJsonString());
    }

    [Fact]
    public async Task OutgoingTransferWorksWhenTheFingerprintMatches()
    {
        using var sender = new Rig();
        using var receiver = new Rig();
        string file = sender.Box.Dir.Combine("y.txt");
        File.WriteAllText(file, "hello");
        await Register(sender, receiver.Server.Fingerprint, receiver.Server.TcpPort);
        var send = sender.Server.SendFilesAsync(receiver.Server.Fingerprint, new[] { file });
        await LinkSandbox.WaitUntil(() => receiver.Ctx.Incoming.State == "request");
        receiver.Ctx.Incoming.Resolve(receiver.Ctx.Incoming.RequestId, true);
        await send;
        await LinkSandbox.WaitUntil(() => File.Exists(Path.Combine(receiver.Ctx.Inbox, "y.txt")));
    }

    [Fact]
    public async Task PlainHttpAnnouncesAreIgnored()
    {
        using var rig = new Rig();
        await Register(rig, "fp-http", 53317, "http");
        Assert.Empty(rig.Server.Snapshot());
    }
}
