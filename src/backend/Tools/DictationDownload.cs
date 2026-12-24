// Téléchargement du modèle de dictée (avancement, annulation, reprise) et messages d'erreur compréhensibles.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace PanneauxGlass;

// Message déjà rédigé pour l'utilisateur.
internal sealed class DictationException : Exception
{
    internal DictationException(string message) : base(message) { }
}

internal static class DictationDownload
{
    internal const string Interrupted = "Téléchargement interrompu. Réessaie pour le reprendre.";

    // Le fichier « .part » est gardé après une coupure ou une annulation : l'essai suivant reprend là où il s'était arrêté.
    internal static async Task Fetch(HttpClient client, string url, string path, string sha256, Action<long, long> progress,
        CancellationToken cancel, TimeSpan? stall = null)
    {
        string part = path + ".part";
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var limit = stall ?? TimeSpan.FromSeconds(60);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (have > 0)
                request.Headers.Range = new RangeHeaderValue(have, null);
            quiet.CancelAfter(limit);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, quiet.Token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                // La partie est peut-être déjà complète (annulation pendant la vérification) ; sinon on repart de zéro.
                if (await Matches(part, sha256, cancel).ConfigureAwait(false))
                {
                    File.Move(part, path, true);
                    return;
                }
                File.Delete(part);
                if (have == 0)
                    throw new DictationException(Interrupted);
                await Fetch(client, url, path, sha256, progress, cancel, stall).ConfigureAwait(false);
                return;
            }
            response.EnsureSuccessStatusCode();
            bool resumed = response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From == have;
            if (!resumed)
                have = 0;
            long? length = response.Content.Headers.ContentLength;
            long total = length.HasValue ? have + length.Value : 0;
            long received = have;
            progress(received, total);
            await using (var input = await response.Content.ReadAsStreamAsync(quiet.Token).ConfigureAwait(false))
            await using (var output = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None,
                81920, true))
            {
                var buffer = new byte[81920];
                while (true)
                {
                    quiet.CancelAfter(limit);
                    int read = await input.ReadAsync(buffer, quiet.Token).ConfigureAwait(false);
                    if (read == 0)
                        break;
                    await output.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                    received += read;
                    progress(received, total);
                }
            }
            if (total > 0 && received < total)
                throw new DictationException(Interrupted);
            if ((total > 0 && received != total) || !await Matches(part, sha256, cancel).ConfigureAwait(false))
            {
                // Contenu complet mais différent (page d'erreur, mélange de deux versions) : rien à reprendre.
                File.Delete(part);
                throw new DictationException("Le fichier reçu n’est pas le modèle attendu. Réessaie plus tard.");
            }
            File.Move(part, path, true);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new DictationException(Interrupted);
        }
    }

    static async Task<bool> Matches(string file, string sha256, CancellationToken cancel)
    {
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, true);
        var hash = await SHA256.HashDataAsync(stream, cancel).ConfigureAwait(false);
        return Convert.ToHexString(hash).Equals(sha256, StringComparison.OrdinalIgnoreCase);
    }

    internal static string Explain(Exception ex) => ex switch
    {
        DictationException => ex.Message,
        OperationCanceledException => "Téléchargement annulé.",
        HttpRequestException => "Connexion impossible. Vérifie Internet puis réessaie.",
        IOException io when (io.HResult & 0xFFFF) is 0x70 or 0x27 => "Espace disque insuffisant pour le modèle.",
        IOException => Interrupted,
        _ => "La dictée a échoué. Réessaie."
    };

    internal static string ExplainMicrophone(Exception ex) => (ex is UnauthorizedAccessException ? unchecked((int)0x80070005)
        : ex is COMException com ? com.HResult : 0) switch
    {
        unchecked((int)0x80070005) => "Accès au micro refusé dans les paramètres Windows.",
        unchecked((int)0x80070490) or unchecked((int)0x88890004) => "Aucun micro détecté. Branche-en un.",
        unchecked((int)0x8889000A) => "Micro réservé par une autre application.",
        _ => "Micro indisponible. Vérifie son branchement."
    };
}
