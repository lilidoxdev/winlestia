// Winlestia Link : carte de réception (liste de fichiers, progression limitée, fin/erreur), confirmation de chaque envoi et annulation.
using System;
using System.IO;
using System.Linq;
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

        internal Rig(LinkContext? context = null, LocalSendOptions? options = null)
        {
            Ctx = context ?? Box.Context("in");
            options ??= new LocalSendOptions();
            options.Port = 0;
            options.Discovery = false;
            Server = new LocalSendService(Ctx, options);
            Server.Start();
            var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
            Http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:" + Server.TcpPort + "/api/localsend/v2/") };
        }

        internal Task<HttpResponseMessage> Prepare(byte[] data, string name = "photo.jpg", string fp = "peer-fp-1",
            System.Threading.CancellationToken abort = default)
        {
            var file = new JsonObject { ["id"] = "f1", ["fileName"] = name, ["size"] = data.Length, ["fileType"] = "image/jpeg" };
            var body = new JsonObject
            {
                ["info"] = new JsonObject { ["alias"] = "Pixel", ["version"] = "2.0", ["deviceType"] = "mobile", ["fingerprint"] = fp },
                ["files"] = new JsonObject { ["f1"] = file }
            };
            return Http.PostAsync("prepare-upload", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), abort);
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
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        var snap = rig.Ctx.Incoming.Snapshot()!.AsObject();
        Assert.Equal("phone", (string?)snap["deviceType"]);
        Assert.Equal(1, (int)snap["fileCount"]!);
        var first = snap["fileList"]!.AsArray()[0]!;
        Assert.Equal("photo.jpg", (string?)first["name"]);
        Assert.Equal(10, (long)first["size"]!);
        Assert.Equal("image", (string?)first["fileType"]);
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, false);
        await pending;
    }

    [Fact]
    public async Task HeldRequestIsRefusedAtTheAbsoluteLimitAndFreesTheReceiver()
    {
        using var rig = new Rig(options: new LocalSendOptions
        {
            HoldApproval = () => true, ApprovalTimeout = TimeSpan.FromMilliseconds(120),
            MaxApprovalWait = TimeSpan.FromMilliseconds(600), Cooldown = TimeSpan.Zero
        });
        Assert.Equal(403, (int)(await rig.Prepare(new byte[4])).StatusCode);
        Assert.Equal("refused", rig.Ctx.Incoming.State);
        var next = rig.Prepare(new byte[4], fp: "peer-fp-2");
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        Assert.True(rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, true));
        Assert.Equal(200, (int)(await next).StatusCode);
    }

    [Fact]
    public async Task SenderLeavingAHeldRequestFreesTheReceiver()
    {
        using var rig = new Rig(options: new LocalSendOptions { HoldApproval = () => true, Cooldown = TimeSpan.Zero });
        using var abort = new System.Threading.CancellationTokenSource();
        var first = rig.Prepare(new byte[4], abort: abort.Token);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        abort.Cancel();
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "cancelled");
        var next = rig.Prepare(new byte[4], fp: "peer-fp-2");
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, false);
        Assert.Equal(403, (int)(await next).StatusCode);
    }

    [Fact]
    public void AcceptedSocketsUseTcpKeepAlive()
    {
        using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
        LocalSendService.EnableKeepAlive(socket);
        Assert.NotEqual(0, (int)socket.GetSocketOption(System.Net.Sockets.SocketOptionLevel.Socket,
            System.Net.Sockets.SocketOptionName.KeepAlive)!);
        Assert.Equal(30, (int)socket.GetSocketOption(System.Net.Sockets.SocketOptionLevel.Tcp,
            System.Net.Sockets.SocketOptionName.TcpKeepAliveTime)!);
    }

    [Fact]
    public void FileListIsCappedAndKindsAreClassified()
    {
        var book = new IncomingBook(() => { });
        _ = book.Request("d", "Pixel", "phone", 30, 30, Enumerable.Range(0, 30).Select(i => new PairFile { Name = "f" + i, Size = i }));
        Assert.Equal(IncomingBook.MaxListed, book.Snapshot()!["fileList"]!.AsArray().Count);
        Assert.Equal("pdf", LinkFiles.Kind("a.PDF", null));
        Assert.Equal("audio", LinkFiles.Kind("x", "audio/mpeg"));
        Assert.Equal("video", LinkFiles.Kind("a.mkv", ""));
        Assert.Equal("archive", LinkFiles.Kind("a.zip", "application/octet-stream"));
        Assert.Equal("other", LinkFiles.Kind("a.txt", "text/plain"));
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
        _ = book.Request("d", "Pixel", "phone", 2, 1000, Array.Empty<PairFile>());
        Assert.True(book.Resolve(book.RequestId, true));
        Assert.Equal("accepted", book.State);
        Assert.False(book.Dismiss());
        // Le premier octet fait passer à « receiving » sans attendre.
        book.Progress(1, "a", 1);
        Assert.Equal("receiving", book.State);
        pushes = 1;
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
        Assert.Equal("failed", (string?)book.Snapshot()!["state"]);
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
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, true);
        string url = await Rig.Url(await pending);
        var snap = rig.Ctx.Incoming.Snapshot()!.AsObject();
        Assert.Equal("accepted", (string?)snap["state"]);
        Assert.Equal(1, (int)snap["fileCount"]!);
        Assert.Equal("phone", (string?)snap["deviceType"]);
        Assert.Equal(200, (int)(await rig.Http.PostAsync(url, new ByteArrayContent(data))).StatusCode);
        var done = rig.Ctx.Incoming.Snapshot()!.AsObject();
        Assert.Equal("done", (string?)done["state"]);
        Assert.Equal(rig.Ctx.Inbox, (string?)done["folder"]);
        Assert.Equal(Path.Combine(rig.Ctx.Inbox, "photo.jpg"), (string?)done["paths"]![0]);
        Assert.Equal(1.0, (double)done["progress"]!);
    }

    [Fact]
    public async Task ParallelUploadsAreAllListedOnTheFinishedCard()
    {
        for (int round = 0; round < 15; round++)
        {
            using var rig = new Rig();
            var files = new JsonObject();
            for (int i = 0; i < 6; i++)
                files["f" + i] = new JsonObject { ["id"] = "f" + i, ["fileName"] = i + ".txt", ["size"] = 1, ["fileType"] = "text/plain" };
            var body = new JsonObject
            {
                ["info"] = new JsonObject { ["alias"] = "Pixel", ["version"] = "2.0", ["deviceType"] = "mobile",
                    ["fingerprint"] = "peer-par" },
                ["files"] = files
            };
            var pending = rig.Http.PostAsync("prepare-upload", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
            await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
            rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, true);
            var plan = JsonNode.Parse(await (await pending).Content.ReadAsStringAsync())!;
            var uploads = new System.Collections.Generic.List<Task<HttpResponseMessage>>();
            for (int i = 0; i < 6; i++)
                uploads.Add(rig.Http.PostAsync(
                    $"upload?sessionId={(string)plan["sessionId"]!}&fileId=f{i}&token={(string)plan["files"]!["f" + i]!}",
                    new ByteArrayContent(new byte[] { 1 })));
            foreach (var reply in await Task.WhenAll(uploads))
                Assert.Equal(200, (int)reply.StatusCode);
            await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "done");
            Assert.Equal(6, rig.Ctx.Incoming.Snapshot()!["paths"]!.AsArray().Count);
        }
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
    public async Task OversizedPrepareDoesNotReplaceTheCardOfAReceptionInProgress()
    {
        using var rig = new Rig();
        var first = rig.Prepare(new byte[4]);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, true);
        await Rig.Url(await first);
        var huge = new JsonObject { ["id"] = "f1", ["fileName"] = "big.bin", ["size"] = long.MaxValue / 2,
            ["fileType"] = "application/octet-stream" };
        var body = new JsonObject
        {
            ["info"] = new JsonObject { ["alias"] = "Evil", ["version"] = "2.0", ["deviceType"] = "mobile", ["fingerprint"] = "other-fp" },
            ["files"] = new JsonObject { ["f1"] = huge }
        };
        var reply = await rig.Http.PostAsync("prepare-upload", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(409, (int)reply.StatusCode);
        var snap = rig.Ctx.Incoming.Snapshot()!.AsObject();
        Assert.Equal("accepted", (string?)snap["state"]);
        Assert.Equal("Pixel", (string?)snap["name"]);
    }

    [Fact]
    public async Task TrustedDeviceIsStillAskedBecauseNothingBindsTheSender()
    {
        using var rig = new Rig();
        using var phone = new Rig();
        string fp = phone.Server.Fingerprint;
        // Le vrai téléphone répond à l'adresse annoncée : une machine qui relaie vers lui obtenait l'acceptation automatique.
        await Announce(rig, fp, phone.Server.TcpPort);
        rig.Ctx.Store.RememberTrusted(fp, "Pixel");
        var pending = rig.Prepare(new byte[4], fp: fp);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request" || pending.IsCompleted);
        Assert.False(pending.IsCompleted);
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, false);
        Assert.Equal(403, (int)(await pending).StatusCode);
        Assert.True(rig.Ctx.Store.IsTrusted(fp));
    }

    [Fact]
    public async Task ReceivedFileCarriesMarkOfTheWeb()
    {
        using var rig = new Rig();
        var pending = rig.Prepare(new byte[4]);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, true);
        string url = await Rig.Url(await pending);
        Assert.Equal(200, (int)(await rig.Http.PostAsync(url, new ByteArrayContent(new byte[4]))).StatusCode);
        Assert.Contains("ZoneId=3", File.ReadAllText(Path.Combine(rig.Ctx.Inbox, "photo.jpg") + ":Zone.Identifier"));
    }

    [Fact]
    public async Task CardNeverDisappearsBetweenAcceptanceAndReception()
    {
        using var box = new LinkSandbox();
        LinkContext? ctx = null;
        var gaps = 0;
        ctx = new LinkContext(new LinkStore(box.Dir.Combine("s")), "pc", box.Dir.Combine("in"),
            () => { if (ctx!.Incoming.Snapshot() == null) gaps++; }, (_, _) => { });
        using var rig = new Rig(ctx);
        var pending = rig.Prepare(new byte[4]);
        await LinkSandbox.WaitUntil(() => ctx.Incoming.State == "request");
        ctx.Incoming.Resolve(ctx.Incoming.RequestId, true);
        await pending;
        Assert.Equal(0, gaps);
    }

    [Fact]
    public async Task PhoneDroppingItsRequestLeavesNoGhostSession()
    {
        using var rig = new Rig();
        using var abort = new System.Threading.CancellationTokenSource();
        var pending = rig.Prepare(new byte[4], abort: abort.Token);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        abort.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await Task.Delay(300);
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, true);
        await Task.Delay(300);
        var next = rig.Prepare(new byte[4], fp: "peer-fp-2");
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request" || next.IsCompleted);
        Assert.False(next.IsCompleted);
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, false);
        await next;
    }

    [Fact]
    public async Task CancelFromThePhoneBeforeAcceptanceRefusesTheRequest()
    {
        using var rig = new Rig();
        var pending = rig.Prepare(new byte[4]);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        Assert.Equal(200, (int)(await rig.Http.PostAsync("cancel", null)).StatusCode);
        Assert.Equal(403, (int)(await pending).StatusCode);
        Assert.Equal("cancelled", rig.Ctx.Incoming.State);
        Assert.False(rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, true));
        Assert.True(rig.Ctx.Incoming.Dismiss());
    }

    [Fact]
    public async Task CancelFromThePhoneDuringReceptionIsReportedAsCancelled()
    {
        using var rig = new Rig();
        var pending = rig.Prepare(new byte[4]);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, true);
        string url = await Rig.Url(await pending);
        string sid = url.Split("sessionId=")[1].Split('&')[0];
        await rig.Http.PostAsync("cancel?sessionId=" + sid, null);
        Assert.Equal("cancelled", rig.Ctx.Incoming.State);
        Assert.Equal(403, (int)(await rig.Http.PostAsync(url, new ByteArrayContent(new byte[4]))).StatusCode);
    }

    [Fact]
    public async Task RefusedRequestEndsInTheRefusedState()
    {
        using var rig = new Rig();
        var pending = rig.Prepare(new byte[4]);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, false);
        Assert.Equal(403, (int)(await pending).StatusCode);
        Assert.Equal("refused", rig.Ctx.Incoming.State);
    }

    [Fact]
    public void MarkOfTheWebFailureKeepsTheFile()
    {
        using var dir = new TempDir();
        string path = dir.Combine("a.bin");
        File.WriteAllText(path, "data");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.False(FileNameSanitizer.MarkFromInternet(path));
            Assert.Equal("data", File.ReadAllText(path));
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    }

    [Fact]
    public async Task PlainAcceptDoesNotTrust()
    {
        using var rig = new Rig();
        var first = rig.Prepare(new byte[4]);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, true);
        await first;
        Assert.False(rig.Ctx.Store.IsTrusted("peer-fp-1"));
    }

    [Fact]
    public async Task CancelFromTheCardDropsTheSessionAndRefusesFurtherUploads()
    {
        using var rig = new Rig();
        byte[] data = new byte[8];
        var pending = rig.Prepare(data);
        await LinkSandbox.WaitUntil(() => rig.Ctx.Incoming.State == "request");
        rig.Ctx.Incoming.Resolve(rig.Ctx.Incoming.RequestId, true);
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
