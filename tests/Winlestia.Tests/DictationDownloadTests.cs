// Téléchargement du modèle de dictée contre un serveur simulé : aucun accès réseau.
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PanneauxGlass;
namespace Winlestia.Tests;
public class DictationDownloadTests
{
    static readonly byte[] Model = { 1, 2, 3, 4, 5, 6, 7, 8 };

    static readonly string Sha = Convert.ToHexString(SHA256.HashData(Model));

    sealed class Server : HttpMessageHandler
    {
        internal int Sends = int.MaxValue;
        internal long? Asked;
        internal int Requests;
        internal bool IgnoreRange, RejectRange;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Asked = null;
            Requests++;
            long from = 0;
            if (request.Headers.Range is { } range)
                foreach (var r in range.Ranges)
                    Asked = from = r.From ?? 0;
            if (Asked != null && RejectRange)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable));
            if (IgnoreRange)
                from = 0;
            int count = (int)Math.Min(Sends, Model.Length - from);
            var content = new ByteArrayContent(Model, (int)from, count);
            content.Headers.ContentLength = Model.Length - from;
            var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = content };
            if (from > 0)
                content.Headers.ContentRange = new ContentRangeHeaderValue(from, Model.Length - 1, Model.Length);
            return Task.FromResult(response);
        }
    }

    static async Task In(Func<string, Server, HttpClient, Task> test)
    {
        string folder = Directory.CreateTempSubdirectory("winlestia-dictation-").FullName;
        try
        {
            var server = new Server();
            using var client = new HttpClient(server);
            await test(Path.Combine(folder, "model.bin"), server, client);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public Task AFailureKeepsThePartAndTheNextTryResumes() => In(async (path, server, client) =>
    {
        File.WriteAllBytes(path + ".part", new byte[] { 1, 2, 3 });
        long last = 0, total = 0;
        await DictationDownload.Fetch(client, "http://model", path, Sha, (r, t) => (last, total) = (r, t), default);
        Assert.Equal(3L, server.Asked);
        Assert.Equal((8L, 8L), (last, total));
        Assert.Equal(Model, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".part"));
    });

    [Fact]
    public Task CancellingStopsAndKeepsWhatWasReceived() => In(async (path, server, client) =>
    {
        using var cancel = new CancellationTokenSource();
        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DictationDownload.Fetch(client, "http://model", path, Sha,
            (r, t) => { if (r > 0) cancel.Cancel(); }, cancel.Token));
        Assert.Equal("Téléchargement annulé.", DictationDownload.Explain(ex));
        Assert.True(File.Exists(path + ".part"));
        Assert.False(File.Exists(path));
    });

    [Fact]
    public Task AWrongFileIsDiscarded() => In(async (path, server, client) =>
    {
        await Assert.ThrowsAsync<DictationException>(() => DictationDownload.Fetch(client, "http://model", path, new string('0', 64),
            (r, t) => { }, default));
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".part"));
    });

    // Serveur qui ignore Range (200) ou le refuse (416) : le fichier final ne contient rien de l'ancienne partie.
    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 2)]
    public Task AnUnusableResumeStartsOver(bool ignored, bool rejected, int requests) => In(async (path, server, client) =>
    {
        File.WriteAllBytes(path + ".part", new byte[] { 9, 9, 9 });
        server.IgnoreRange = ignored;
        server.RejectRange = rejected;
        await DictationDownload.Fetch(client, "http://model", path, Sha, (r, t) => { }, default);
        Assert.Equal(Model, File.ReadAllBytes(path));
        Assert.Equal(requests, server.Requests);
        Assert.False(File.Exists(path + ".part"));
    });

    // Ancienne partie d'une autre version, même taille au bout : l'empreinte l'écarte, l'essai suivant repart de zéro.
    [Fact]
    public Task AMixOfTwoVersionsIsRejected() => In(async (path, server, client) =>
    {
        File.WriteAllBytes(path + ".part", new byte[] { 9, 9, 9 });
        await Assert.ThrowsAsync<DictationException>(() => DictationDownload.Fetch(client, "http://model", path, Sha, (r, t) => { },
            default));
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".part"));
        await DictationDownload.Fetch(client, "http://model", path, Sha, (r, t) => { }, default);
        Assert.Null(server.Asked);
        Assert.Equal(Model, File.ReadAllBytes(path));
    });

    [Fact]
    public void RawErrorsBecomeReadableMessages()
    {
        Assert.StartsWith("Accès au micro refusé", DictationDownload.ExplainMicrophone(new UnauthorizedAccessException("E_ACCESS")));
        Assert.StartsWith("Connexion impossible", DictationDownload.Explain(new HttpRequestException("No such host")));
        Assert.DoesNotContain("boom", DictationDownload.Explain(new InvalidOperationException("boom")));
    }
}
