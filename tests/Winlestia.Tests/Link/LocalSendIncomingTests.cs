// Winlestia Link : carte de réception (liste de fichiers, progression limitée, fin/erreur), « toujours accepter » et annulation.
using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using PanneauxGlass.Link;
using PanneauxGlass.Link.LocalSend;
namespace Winlestia.Tests.Link;

public class LocalSendIncomingTests
{
    sealed class Rig : IDisposable
    {
        internal LinkSandbox Box = new();
        internal LinkContext Ctx;
        internal LocalSendService Server;
        internal HttpClient Http;

        internal Rig()
        {
            Ctx = Box.Context("in");
            Server = new LocalSendService(Ctx, new LocalSendOptions { Port = 0, Discovery = false });
            Server.Start();
            var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
            Http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:" + Server.TcpPort + "/api/localsend/v2/") };
        }

        internal Task<HttpResponseMessage> Prepare(byte[] data, string name = "photo.jpg", string fp = "peer-fp-1")
        {
            var file = new JsonObject { ["id"] = "f1", ["fileName"] = name, ["size"] = data.Length, ["fileType"] = "image/jpeg" };
            var body = new JsonObject
            {
                ["info"] = new JsonObject { ["alias"] = "Pixel", ["version"] = "2.0", ["deviceType"] = "mobile", ["fingerprint"] = fp },
                ["files"] = new JsonObject { ["f1"] = file }
            };
            return Http.PostAsync("prepare-upload", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        }

        internal static async Task<string> Url(HttpResponseMessage reply)
        {
            Assert.Equal(200, (int)reply.StatusCode);
            var plan = JsonNode.Parse(await reply.Content.ReadAsStringAsync())!;
            return $"upload?sessionId={(string)plan["sessionId"]!}&fileId=f1&token={(string)plan["files"]!["f1"]!}";
        }

        public void Dispose()
        {
            Http.Dispose();
            Server.Dispose();
            Box.Dispose();
        }
    }

    [Fact]
    public async Task PromptSnapshotCarriesDeviceTypeAndFileList()
    {
        using var rig = new Rig();
        var pending = rig.Prepare(new byte[10]);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Prompts.Snapshot() != null);
        var snap = rig.Ctx.Prompts.Snapshot()!.AsObject();
        Assert.Equal("phone", (string?)snap["deviceType"]);
        Assert.Equal(1, (int)snap["files"]!);
        var first = snap["fileList"]!.AsArray()[0]!;
        Assert.Equal("photo.jpg", (string?)first["name"]);
        Assert.Equal(10, (long)first["size"]!);
        Assert.Equal("image", (string?)first["fileType"]);
        rig.Ctx.Prompts.Resolve("peer-fp-1", false);
        await pending;
    }

    [Fact]
    public async Task FileListIsCappedAndKindsAreClassified()
    {
        var book = new PromptBook(() => { });
        var prompt = new PairPrompt { DeviceId = "d", Files = 30 };
        for (int i = 0; i < 30; i++)
            prompt.List.Add(new PairFile { Name = "f" + i, Size = i, Kind = "other" });
        book.Add(prompt);
        Assert.Equal(PromptBook.MaxListed, book.Snapshot()!["fileList"]!.AsArray().Count);
        Assert.Equal("pdf", LinkFiles.Kind("a.PDF", null));
        Assert.Equal("audio", LinkFiles.Kind("x", "audio/mpeg"));
        Assert.Equal("video", LinkFiles.Kind("a.mkv", ""));
        Assert.Equal("archive", LinkFiles.Kind("a.zip", "application/octet-stream"));
        Assert.Equal("other", LinkFiles.Kind("a.txt", "text/plain"));
        await Task.CompletedTask;
    }

    [Fact]
    public void ProgressIsThrottledAndOnlyWhileReceiving()
    {
        int pushes = 0;
        long now = 1000;
        var book = new IncomingBook(() => pushes++) { Clock = () => now };
        book.Progress(1, "a", 5);
        Assert.Equal(0, pushes);
        Assert.Null(book.Snapshot());
        book.Begin("d", "Pixel", "phone", 2, 1000);
        Assert.Equal(1, pushes);
        for (int i = 0; i < 10; i++)
        {
            now += 10;
            book.Progress(1, "a", 10 * (i + 1));
        }
        Assert.Equal(1, pushes);
        now += 200;
        book.Progress(1, "a", 500);
        Assert.Equal(2, pushes);
        var snap = book.Snapshot()!.AsObject();
        Assert.Equal("receiving", (string?)snap["state"]);
        Assert.Equal(500, (long)snap["received"]!);
        Assert.True((long)snap["speed"]! > 0);
        Assert.True((long)snap["eta"]! >= 0);
        book.Fail("interrupted");
        Assert.Equal("error", (string?)book.Snapshot()!["state"]);
        Assert.Equal("interrupted", (string?)book.Snapshot()!["error"]);
        now += 500;
        int before = pushes;
        book.Progress(1, "a", 900);
        Assert.Equal(before, pushes);
        Assert.False(book.Active);
        Assert.True(book.Dismiss());
        Assert.Null(book.Snapshot());
    }

    [Fact]
    public async Task UploadPublishesProgressThenDoneWithFolderAndPaths()
    {
        using var rig = new Rig();
        byte[] data = Encoding.UTF8.GetBytes("bonjour");
        var pending = rig.Prepare(data);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Prompts.Snapshot() != null);
        rig.Ctx.Prompts.Resolve("peer-fp-1", true);
        string url = await Rig.Url(await pending);
        var snap = rig.Ctx.Incoming.Snapshot()!.AsObject();
        Assert.Equal("receiving", (string?)snap["state"]);
        Assert.Equal(1, (int)snap["fileCount"]!);
        Assert.Equal("phone", (string?)snap["deviceType"]);
        Assert.Equal(200, (int)(await rig.Http.PostAsync(url, new ByteArrayContent(data))).StatusCode);
        var done = rig.Ctx.Incoming.Snapshot()!.AsObject();
        Assert.Equal("done", (string?)done["state"]);
        Assert.Equal(rig.Ctx.Inbox, (string?)done["folder"]);
        Assert.Equal(Path.Combine(rig.Ctx.Inbox, "photo.jpg"), (string?)done["paths"]![0]);
        Assert.Equal(1.0, (double)done["progress"]!);
    }

    // Annonce `fingerprint` à l'adresse 127.0.0.1, port `port` (comme le ferait la découverte).
    static async Task Announce(Rig rig, string fingerprint, int port)
    {
        var body = new JsonObject
        {
            ["alias"] = "Pixel", ["version"] = "2.0", ["deviceType"] = "mobile", ["fingerprint"] = fingerprint, ["port"] = port,
            ["protocol"] = "https", ["download"] = false
        };
        var reply = await rig.Http.PostAsync("register", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(200, (int)reply.StatusCode);
    }

    [Fact]
    public async Task AlwaysAcceptTrustsTheDeviceAndSkipsTheNextPromptWhenItsCertificateMatches()
    {
        using var rig = new Rig();
        using var phone = new Rig();
        string fp = phone.Server.Fingerprint;
        await Announce(rig, fp, phone.Server.TcpPort);
        var first = rig.Prepare(new byte[4], fp: fp);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Prompts.Snapshot() != null);
        rig.Ctx.Prompts.Resolve(fp, true, always: true);
        string url = await Rig.Url(await first);
        Assert.True(rig.Ctx.Store.IsTrusted(fp));
        Assert.Equal(200, (int)(await rig.Http.PostAsync(url, new ByteArrayContent(new byte[4]))).StatusCode);

        var second = await rig.Prepare(new byte[4], "b.jpg", fp);
        Assert.Equal(200, (int)second.StatusCode);
        Assert.Null(rig.Ctx.Prompts.Snapshot());
        Assert.Equal("receiving", (string?)rig.Ctx.Incoming.Snapshot()!["state"]);

        Assert.True(rig.Ctx.Store.ForgetTrusted(fp));
        Assert.False(rig.Ctx.Store.IsTrusted(fp));
    }

    [Fact]
    public async Task TrustedFingerprintWithAnotherCertificateStillPrompts()
    {
        using var rig = new Rig();
        using var impostor = new Rig();
        // L'adresse annoncée répond avec un certificat qui n'a pas l'empreinte « de confiance » : la confirmation reste demandée.
        await Announce(rig, "trusted-fp", impostor.Server.TcpPort);
        rig.Ctx.Store.RememberTrusted("trusted-fp", "Pixel");
        var pending = rig.Prepare(new byte[4], fp: "trusted-fp");
        await LinkSandbox.WaitUntil(() => rig.Ctx.Prompts.Snapshot() != null);
        Assert.Equal("trusted-fp", (string?)rig.Ctx.Prompts.Snapshot()!["deviceId"]);
        rig.Ctx.Prompts.Resolve("trusted-fp", false);
        Assert.Equal(403, (int)(await pending).StatusCode);
    }

    [Fact]
    public async Task TrustedFingerprintThatCannotBeVerifiedStillPrompts()
    {
        using var rig = new Rig();
        // Inconnu des appareils découverts, puis annoncé sur un port fermé : dans les deux cas, confirmation normale.
        rig.Ctx.Store.RememberTrusted("trusted-fp", "Pixel");
        var unknown = rig.Prepare(new byte[4], fp: "trusted-fp");
        await LinkSandbox.WaitUntil(() => rig.Ctx.Prompts.Snapshot() != null);
        rig.Ctx.Prompts.Resolve("trusted-fp", false);
        Assert.Equal(403, (int)(await unknown).StatusCode);

        var closed = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        closed.Start();
        int port = ((System.Net.IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        await Announce(rig, "trusted-fp", port);
        var unreachable = rig.Prepare(new byte[4], fp: "trusted-fp");
        await LinkSandbox.WaitUntil(() => rig.Ctx.Prompts.Snapshot() != null);
        rig.Ctx.Prompts.Resolve("trusted-fp", false);
        Assert.Equal(403, (int)(await unreachable).StatusCode);
    }

    [Fact]
    public async Task OversizedPrepareDoesNotReplaceTheCardOfAReceptionInProgress()
    {
        using var rig = new Rig();
        var first = rig.Prepare(new byte[4]);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Prompts.Snapshot() != null);
        rig.Ctx.Prompts.Resolve("peer-fp-1", true);
        await Rig.Url(await first);
        var huge = new JsonObject { ["id"] = "f1", ["fileName"] = "big.bin", ["size"] = long.MaxValue / 2, ["fileType"] = "application/octet-stream" };
        var body = new JsonObject
        {
            ["info"] = new JsonObject { ["alias"] = "Evil", ["version"] = "2.0", ["deviceType"] = "mobile", ["fingerprint"] = "other-fp" },
            ["files"] = new JsonObject { ["f1"] = huge }
        };
        var reply = await rig.Http.PostAsync("prepare-upload", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(409, (int)reply.StatusCode);
        var snap = rig.Ctx.Incoming.Snapshot()!.AsObject();
        Assert.Equal("receiving", (string?)snap["state"]);
        Assert.Equal("Pixel", (string?)snap["name"]);
    }

    [Fact]
    public async Task PlainAcceptDoesNotTrust()
    {
        using var rig = new Rig();
        var first = rig.Prepare(new byte[4]);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Prompts.Snapshot() != null);
        rig.Ctx.Prompts.Resolve("peer-fp-1", true);
        await first;
        Assert.False(rig.Ctx.Store.IsTrusted("peer-fp-1"));
    }

    [Fact]
    public async Task CancelFromTheCardDropsTheSessionAndRefusesFurtherUploads()
    {
        using var rig = new Rig();
        byte[] data = new byte[8];
        var pending = rig.Prepare(data);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Prompts.Snapshot() != null);
        rig.Ctx.Prompts.Resolve("peer-fp-1", true);
        string url = await Rig.Url(await pending);
        rig.Server.CancelIncoming();
        Assert.Null(rig.Ctx.Incoming.Snapshot());
        Assert.Equal(403, (int)(await rig.Http.PostAsync(url, new ByteArrayContent(data))).StatusCode);
        Assert.False(File.Exists(Path.Combine(rig.Ctx.Inbox, "photo.jpg")));
    }

    [Fact]
    public void TrustedDevicesPersistAndCanBeRemoved()
    {
        using var box = new LinkSandbox();
        string dir = box.Dir.Combine("link-trust");
        var store = new LinkStore(dir);
        store.RememberTrusted("fp", "Pixel");
        Assert.Equal("Pixel", new LinkStore(dir).TrustedDevices["fp"]);
        Assert.True(store.ForgetTrusted("fp"));
        Assert.Empty(new LinkStore(dir).TrustedDevices);
    }
}
