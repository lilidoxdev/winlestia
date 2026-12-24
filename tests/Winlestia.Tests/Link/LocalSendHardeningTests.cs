// Winlestia Link : réception durcie (fichier partiel, identifiant de demande, noms, abandon, rafales, connexions).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PanneauxGlass.Link;
using PanneauxGlass.Link.LocalSend;
namespace Winlestia.Tests.Link;

public class LocalSendHardeningTests
{
    sealed class Rig : IDisposable
    {
        internal LinkSandbox Box = new();
        internal LinkContext Ctx;
        internal LocalSendService Server;
        internal HttpClient Http;

        internal Rig(Action<LocalSendOptions>? tweak = null)
        {
            Ctx = Box.Context("hard");
            var options = new LocalSendOptions { Port = 0, Discovery = false };
            tweak?.Invoke(options);
            Server = new LocalSendService(Ctx, options);
            Server.Start();
            var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
            Http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:" + Server.TcpPort + "/api/localsend/v2/") };
        }

        internal Task<HttpResponseMessage> Prepare(int count = 1, int size = 4, CancellationToken abort = default)
        {
            var files = new JsonObject();
            for (int i = 1; i <= count; i++)
                files["f" + i] = new JsonObject { ["id"] = "f" + i, ["fileName"] = "f" + i + ".bin", ["size"] =
                    size, ["fileType"] = "x/y" };
            var body = new JsonObject
            {
                ["info"] = new JsonObject { ["alias"] = "Pixel", ["deviceType"] = "mobile", ["fingerprint"] = "peer-fp-1" },
                ["files"] = files
            };
            return Http.PostAsync("prepare-upload", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), abort);
        }

        internal string Id => (string?)Ctx.Incoming.Snapshot()?["requestId"] ?? "";

        internal Task Waiting() => LinkSandbox.WaitUntil(() => Ctx.Incoming.State == "request");

        internal async Task<List<string>> Accepted(int count = 1, int size = 4)
        {
            var pending = Prepare(count, size);
            await Waiting();
            Assert.True(Ctx.Incoming.Resolve(Id, true));
            var reply = await pending;
            Assert.Equal(200, (int)reply.StatusCode);
            var plan = JsonNode.Parse(await reply.Content.ReadAsStringAsync())!;
            return Enumerable.Range(1, count)
                .Select(i => $"upload?sessionId={(string)plan["sessionId"]!}&fileId=f{i}&token={(string)plan["files"]!["f" + i]!}")
                .ToList();
        }

        internal async Task<SslStream> Raw(string url, int length)
        {
            var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, Server.TcpPort);
            var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
            await ssl.AuthenticateAsClientAsync("127.0.0.1");
            await ssl.WriteAsync(Encoding.ASCII.GetBytes($"POST /api/localsend/v2/{url} HTTP/1.1\r\nContent-Length: {length}\r\n\r\nab"));
            await ssl.FlushAsync();
            return ssl;
        }

        internal string[] Inbox() => Directory.Exists(Ctx.Inbox) ? Directory.GetFiles(Ctx.Inbox) : Array.Empty<string>();

        public void Dispose()
        {
            Http.Dispose();
            Server.Dispose();
            Box.Dispose();
        }
    }

    [Fact]
    public async Task FileStaysAMarkedPartFileUntilItIsComplete()
    {
        using var rig = new Rig();
        string url = (await rig.Accepted())[0];
        using var ssl = await rig.Raw(url, 4);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "receiving");
        string part = Assert.Single(rig.Inbox());
        Assert.EndsWith(".part", part);
        Assert.Contains("ZoneId=3", File.ReadAllText(part + ":Zone.Identifier"));
        await ssl.WriteAsync(Encoding.ASCII.GetBytes("cd"));
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "done");
        string final = Assert.Single(rig.Inbox());
        Assert.Equal("f1.bin", Path.GetFileName(final));
        Assert.Contains("ZoneId=3", File.ReadAllText(final + ":Zone.Identifier"));
    }

    [Fact]
    public async Task CancelledReceptionLeavesNoPartFileAndAnExistingFileIsNotOverwritten()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.Ctx.Inbox);
        File.WriteAllText(Path.Combine(rig.Ctx.Inbox, "f1.bin"), "mine");
        string url = (await rig.Accepted())[0];
        Assert.Equal(200, (int)(await rig.Http.PostAsync(url, new ByteArrayContent(new byte[4]))).StatusCode);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(rig.Ctx.Inbox, "f1.bin")));
        Assert.True(File.Exists(Path.Combine(rig.Ctx.Inbox, "f1 (2).bin")));

        url = (await rig.Accepted())[0];
        using var ssl = await rig.Raw(url, 4);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "receiving");
        rig.Server.CancelIncoming();
        await LinkSandbox.WaitUntil(() => rig.Inbox().Length == 2);
    }

    [Fact]
    public async Task AnswerForAnOlderRequestIsIgnored()
    {
        using var rig = new Rig();
        using var abort = new CancellationTokenSource();
        _ = rig.Prepare(abort: abort.Token);
        await rig.Waiting();
        string first = rig.Id;
        Assert.NotEqual("", first);
        abort.Cancel();
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "cancelled");
        // La session de préparation précédente doit être libérée avant la demande suivante.
        await Task.Delay(200);
        var second = rig.Prepare();
        await rig.Waiting();
        Assert.NotEqual(first, rig.Id);
        Assert.False(rig.Ctx.Incoming.Resolve(first, true));
        Assert.False(rig.Ctx.Incoming.Resolve("peer-fp-1", true));
        Assert.Equal("request", rig.Ctx.Incoming.State);
        Assert.True(rig.Ctx.Incoming.Resolve(rig.Id, false));
        Assert.Equal(403, (int)(await second).StatusCode);
    }

    [Theory]
    [InlineData("photo\u202Egpj.exe", "photogpj.exe")]
    [InlineData("a\u2028b\u2029c\u0085d\te\u200Bf.txt", "abcdef.txt")]
    [InlineData("a\U000E0041b.txt", "ab.txt")]
    [InlineData("\U0001F600.jpg", "\U0001F600.jpg")]
    public void InvisibleCharactersAreDroppedFromNames(string raw, string expected)
    {
        Assert.Equal(expected, FileNameSanitizer.Clean(raw));
        Assert.Equal(expected.Replace(".", ""), LinkContext.SafeName(raw, "x"));
    }

    [Fact]
    public async Task PhoneVanishingAfterAcceptanceEndsTheSession()
    {
        using var rig = new Rig(o => o.UploadIdle = TimeSpan.FromMilliseconds(500));
        var urls = await rig.Accepted(2);
        Assert.Equal(200, (int)(await rig.Http.PostAsync(urls[0], new ByteArrayContent(new byte[4]))).StatusCode);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "failed", 5000);
        Assert.Equal("interrupted", (string?)rig.Ctx.Incoming.Snapshot()!["error"]);
        Assert.Equal(403, (int)(await rig.Http.PostAsync(urls[1], new ByteArrayContent(new byte[4]))).StatusCode);
    }

    [Fact]
    public async Task SlowButActiveUploadOutlivesTheIdleDelay()
    {
        using var rig = new Rig(o => o.UploadIdle = TimeSpan.FromMilliseconds(600));
        string url = (await rig.Accepted(1, 8))[0];
        using var ssl = await rig.Raw(url, 8);
        for (int i = 0; i < 6; i++)
        {
            await Task.Delay(200);
            await ssl.WriteAsync(Encoding.ASCII.GetBytes("x"));
            await ssl.FlushAsync();
        }
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "done", 5000);
    }

    static async Task Drop(Rig rig)
    {
        using var abort = new CancellationTokenSource();
        var pending = rig.Prepare(abort: abort.Token);
        await rig.Waiting();
        abort.Cancel();
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "cancelled");
        await Task.Delay(200);
    }

    [Fact]
    public async Task RefusedSenderMustWaitBeforeAskingAgain()
    {
        using var rig = new Rig();
        var pending = rig.Prepare();
        await rig.Waiting();
        rig.Ctx.Incoming.Resolve(rig.Id, false);
        Assert.Equal(403, (int)(await pending).StatusCode);
        Assert.Equal(429, (int)(await rig.Prepare()).StatusCode);
        Assert.Equal("refused", rig.Ctx.Incoming.State);
    }

    [Fact]
    public async Task ThreeDropsAreToleratedAndRepeatedDropsAreThrottled()
    {
        using var rig = new Rig();
        for (int i = 0; i < 4; i++)
            await Drop(rig);
        Assert.Equal(429, (int)(await rig.Prepare()).StatusCode);
    }

    [Fact]
    public async Task OneAddressCannotHoldMoreThanEightConnections()
    {
        using var rig = new Rig();
        var held = new List<TcpClient>();
        try
        {
            for (int i = 0; i < 9; i++)
            {
                var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, rig.Server.TcpPort);
                held.Add(tcp);
            }
            using var limit = new CancellationTokenSource(3000);
            int read;
            try { read = await held[8].GetStream().ReadAsync(new byte[1], limit.Token); }
            catch (IOException) { read = 0; }
            Assert.Equal(0, read);
            Assert.False(held[7].Client.Poll(0, SelectMode.SelectRead));
        }
        finally { held.ForEach(t => t.Dispose()); }
    }

    [Fact]
    public async Task SeveralFilesSentInParallelAllArrive()
    {
        using var rig = new Rig();
        var urls = await rig.Accepted(6);
        var replies = await Task.WhenAll(urls.Select(u => rig.Http.PostAsync(u, new ByteArrayContent(new byte[4]))));
        Assert.All(replies, r => Assert.Equal(200, (int)r.StatusCode));
        Assert.Equal(6, rig.Inbox().Length);
    }
}

public class RequestCooldownTests
{
    [Fact]
    public void CooldownExpiresAndTheTableStaysBounded()
    {
        long now = 0;
        var cooldown = new RequestCooldown(TimeSpan.FromSeconds(30)) { Clock = () => now };
        var ip = IPAddress.Parse("192.0.2.1");
        cooldown.Refused(ip);
        Assert.True(cooldown.Blocked(ip));
        now += 30_000;
        Assert.False(cooldown.Blocked(ip));
        for (int i = 0; i < 1000; i++)
        {
            now++;
            cooldown.Refused(new IPAddress(new byte[] { 10, 0, (byte)(i >> 8), (byte)i }));
        }
        Assert.Equal(RequestCooldown.MaxAddresses, cooldown.Count);
    }
}
