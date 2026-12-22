// Winlestia Link : analyseur HTTP (morceaux), certificats protégés au repos, plafond des demandes en attente.
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PanneauxGlass.Link;
using PanneauxGlass.Link.LocalSend;
namespace Winlestia.Tests.Link;

public class MiniHttpChunkTests
{
    static async Task<MiniHttpRequest> Parse(string raw)
    {
        var req = await MiniHttpRequest.ParseAsync(new LineReader(new MemoryStream(Encoding.ASCII.GetBytes(raw))), CancellationToken.None);
        return req!;
    }

    [Fact]
    public async Task ChunkedBodyIsReassembled()
    {
        var req = await Parse("POST /x HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n3\r\nabc\r\n2\r\nde\r\n0\r\n\r\n");
        Assert.Equal("abcde", Encoding.ASCII.GetString(await req.ReadAllAsync(100, CancellationToken.None)));
    }

    [Fact]
    public async Task ChunkSizesThatOverflowTheRunningTotalAreRefused()
    {
        var req = await Parse("POST /x HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n7fffffffffffffff\r\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => req.ReadAllAsync(1000, CancellationToken.None));
        var two = await Parse("POST /x HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n1\r\na\r\n7fffffffffffffff\r\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => two.ReadAllAsync(long.MaxValue > int.MaxValue ? int.MaxValue : 1, CancellationToken.None));
    }

    [Fact]
    public async Task ChunkWithoutTrailingCrlfIsRefused()
    {
        var req = await Parse("POST /x HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n3\r\nabcXY\r\n0\r\n\r\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => req.ReadAllAsync(100, CancellationToken.None));
    }
}

public class LinkCertificateStorageTests
{
    [Fact]
    public void PfxIsProtectedAtRestAndReloads()
    {
        using var box = new LinkSandbox();
        string path = box.Dir.Combine("cert", "a.pfx");
        string thumb;
        using (var first = LinkCertificates.LoadOrCreate(path, "CN=test", _ => true))
        {
            thumb = first.Thumbprint;
            Assert.True(first.HasPrivateKey);
        }
        byte[] file = File.ReadAllBytes(path);
        Assert.True(LinkCertificates.IsProtected(file));
        Assert.Equal("WLP1", Encoding.ASCII.GetString(file, 0, 4));
        Assert.DoesNotContain("CN=test", Encoding.Latin1.GetString(file));
        using var second = LinkCertificates.LoadOrCreate(path, "CN=test", _ => true);
        Assert.Equal(thumb, second.Thumbprint);
        Assert.Throws<CryptographicException>(() => second.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx));
    }

    [Fact]
    public void LegacyPlaintextPfxIsLoadedAndRewrittenProtected()
    {
        using var box = new LinkSandbox();
        string path = box.Dir.Combine("legacy.pfx");
        using var made = LinkCertificates.Create("CN=legacy", out byte[] pfx);
        File.WriteAllBytes(path, pfx);
        using var loaded = LinkCertificates.LoadOrCreate(path, "CN=legacy", _ => true);
        Assert.Equal(made.Thumbprint, loaded.Thumbprint);
        Assert.True(LinkCertificates.IsProtected(File.ReadAllBytes(path)));
    }

    [Fact]
    public void UndecipherableFileIsRegenerated()
    {
        using var box = new LinkSandbox();
        string path = box.Dir.Combine("bad.pfx");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes("WLP1garbage-garbage-garbage"));
        using var cert = LinkCertificates.LoadOrCreate(path, "CN=fresh", _ => true);
        Assert.True(cert.HasPrivateKey);
        Assert.True(LinkCertificates.IsProtected(File.ReadAllBytes(path)));
        using var again = LinkCertificates.LoadOrCreate(path, "CN=fresh", _ => true);
        Assert.Equal(cert.Thumbprint, again.Thumbprint);
    }
}

public class PromptBookTests
{
    [Fact]
    public void OldestPromptsAreRefusedBeyondTheCap()
    {
        var book = new PromptBook(() => { });
        var answers = new System.Collections.Generic.Dictionary<string, bool>();
        for (int i = 0; i < PromptBook.MaxPrompts + 2; i++)
        {
            string id = "d" + i;
            book.Add(new PairPrompt { DeviceId = id, Name = id, Protocol = "localsend", Resolve = ok => answers[id] = ok });
        }
        Assert.False(answers["d0"]);
        Assert.False(answers["d1"]);
        Assert.False(answers.ContainsKey("d2"));
        Assert.Equal("d2", (string?)book.Snapshot()!["deviceId"]);
    }

    [Fact]
    public void OutboundGateLimitsParallelismAndRepeatsPerAddress()
    {
        var gate = new OutboundGate(2, 60000);
        var a = System.Net.IPAddress.Parse("10.0.0.1");
        Assert.True(gate.TryEnter(a));
        Assert.False(gate.TryEnter(a));
        Assert.True(gate.TryEnter(System.Net.IPAddress.Parse("10.0.0.2")));
        Assert.False(gate.TryEnter(System.Net.IPAddress.Parse("10.0.0.3")));
        gate.Leave();
        Assert.True(gate.TryEnter(System.Net.IPAddress.Parse("10.0.0.3")));
    }
}
