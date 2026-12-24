// language: C# 12, file: QtShellBridge.Actions.Update.cs, target: Windows 11 / .NET 8, actions du pont : recherche et installation d'une
// mise à jour (au clic seulement)
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace PanneauxGlass;

internal sealed partial class QtShellBridge
{
    // Aucun minuteur : tout part d'un clic. updateStatus : idle, checking, upToDate, available, error.
    readonly object updateGate = new();
    string updateStatus = "idle", updateVersion = "", updateUrl = "", updateName = "", updateDigest = "", updateReason = "";
    long updateSize;
    int updateBusy;
    bool updateInstalling;

    internal object UpdateSnapshot()
    {
        lock (updateGate)
            return new
            {
                status = updateStatus,
                version = updateVersion,
                url = updateUrl,
                installing = updateInstalling,
                reason = updateReason,
                signedReleases = UpdateChecker.ReleasesSigned
            };
    }

    static string CurrentVersion() => (System.Reflection.Assembly.GetExecutingAssembly()
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "").Split('+')[0];

    void SetUpdate(string status, UpdateResult? result = null, bool installing = false, string reason = "")
    {
        lock (updateGate)
        {
            updateStatus = status;
            updateInstalling = installing;
            updateReason = reason;
            if (result != null)
            {
                updateVersion = result.Version;
                updateUrl = result.Url;
                updateName = result.Name;
                updateSize = result.Size;
                updateDigest = result.Digest;
            }
        }
        if (!disposed)
            Send("update");
    }

    [BridgeAction("checkUpdate")]
    void OnCheckUpdate(BridgeCall c)
    {
        if (Interlocked.CompareExchange(ref updateBusy, 1, 0) != 0)
            return;
        SetUpdate("checking", new UpdateResult("checking", "", "", "", 0));
        _ = Task.Run(async () =>
        {
            UpdateResult result;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var handler = new HttpClientHandler { AllowAutoRedirect = false };
                using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Winlestia-UpdateCheck/" + CurrentVersion());
                http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                using var response = await GetAllowed(http, new Uri(UpdateChecker.LatestUrl), UpdateChecker.ApiUrlAllowed, cts.Token);
                string json = await response.Content.ReadAsStringAsync(cts.Token);
                result = UpdateChecker.Evaluate(json, CurrentVersion());
            }
            catch (Exception ex)
            {
                Store.Log("Mise à jour : vérification impossible : " + ex.GetType().Name + " " + ex.Message);
                result = new UpdateResult("error", "", "", "", 0);
            }
            Volatile.Write(ref updateBusy, 0);
            SetUpdate(result.Status, result);
        });
    }

    // Lancée seulement après la confirmation de l'interface ; l'adresse vient de l'état déjà vérifié, jamais du client.
    [BridgeAction("installUpdate")]
    void OnInstallUpdate(BridgeCall c)
    {
        string url, name, digest;
        lock (updateGate)
        {
            if (updateStatus != "available" || updateInstalling)
                return;
            url = updateUrl;
            name = updateName;
            digest = updateDigest;
        }
        if (!UpdateChecker.ReleasesSigned)
        {
            OpenReleasesPage();
            return;
        }
        if (Interlocked.CompareExchange(ref updateBusy, 1, 0) != 0)
            return;
        SetUpdate("available", null, true);
        _ = Task.Run(async () =>
        {
            bool ok = false;
            string reason = "";
            try
            {
                if (!UpdateChecker.SafeFileName(name) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    || !UpdateChecker.AssetUrlAllowed(uri))
                    throw new InvalidOperationException("installateur refusé");
                string folder = Path.Combine(Path.GetTempPath(), "Winlestia-Update-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                string file = Path.Combine(folder, name), part = file + ".part";
                using var cts = new CancellationTokenSource(UpdateChecker.DownloadTimeout);
                using var handler = new HttpClientHandler { AllowAutoRedirect = false };
                using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Winlestia-UpdateCheck/" + CurrentVersion());
                using (var response = await GetAllowed(http, uri, UpdateChecker.AssetUrlAllowed, cts.Token))
                {
                    if (response.Content.Headers.ContentLength > UpdateChecker.MaxDownload)
                        throw new InvalidOperationException("fichier trop gros");
                    await using var input = await response.Content.ReadAsStreamAsync(cts.Token);
                    await using var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
                    var buffer = new byte[81920];
                    long total = 0;
                    int n;
                    while ((n = await input.ReadAsync(buffer, cts.Token)) > 0)
                    {
                        total += n;
                        if (total > UpdateChecker.MaxDownload)
                            throw new InvalidOperationException("fichier trop gros");
                        await output.WriteAsync(buffer.AsMemory(0, n), cts.Token);
                    }
                }
                File.Move(part, file, true);
                if (digest.Length == 64)
                {
                    string actual;
                    await using (var check = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                        actual = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(check,
                            cts.Token)).ToLowerInvariant();
                    if (actual != digest)
                    {
                        reason = "digest";
                        throw new InvalidOperationException("empreinte SHA256 différente");
                    }
                }
                int trust = AuthenticodeVerifier.Verify(file);
                if (trust != 0)
                {
                    reason = trust == unchecked((int)0x800B0100) ? "unsigned" : "signature";
                    throw new InvalidOperationException("signature Authenticode refusée 0x" + trust.ToString("X8"));
                }
                Store.Log("Mise à jour : installateur téléchargé, lancement");
                using var started = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, WorkingDirectory = folder });
                ok = true;
            }
            catch (Exception ex)
            {
                Store.Log("Mise à jour : installation impossible : " + ex.GetType().Name + " " + ex.Message);
                if (reason.Length == 0)
                    reason = "download";
                if (reason is "digest" or "unsigned" or "signature")
                    OpenReleasesPage();
            }
            Volatile.Write(ref updateBusy, 0);
            SetUpdate(ok ? "available" : "error", null, false, ok ? "" : reason);
        });
    }

    static void OpenReleasesPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(UpdateChecker.ReleasesPage) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) { Store.Log("Mise à jour : page des versions non ouverte : " + ex.GetType().Name + " " + ex.Message); }
    }

    // GET avec redirections suivies à la main : première adresse validée par firstAllowed, redirections vers les hôtes de stockage GitHub
    // en https seulement ; réponse 2xx seulement.
    static async Task<HttpResponseMessage> GetAllowed(HttpClient http, Uri uri, Func<Uri, bool> firstAllowed, CancellationToken ct)
    {
        for (int hop = 0; hop < 6; hop++)
        {
            if (!(hop == 0 ? firstAllowed(uri) : UpdateChecker.HostAllowed(uri)))
                throw new InvalidOperationException("adresse refusée");
            var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
            {
                uri = next.IsAbsoluteUri ? next : new Uri(uri, next);
                response.Dispose();
                continue;
            }
            try
            {
                response.EnsureSuccessStatusCode();
            }
            catch { response.Dispose(); throw; }
            return response;
        }
        throw new InvalidOperationException("trop de redirections");
    }
}
