// language: C# 12, file: MiniHttp.cs, target: Windows 11 / .NET 8, analyseur HTTP/1.1 minimal pour le serveur LocalSend (pas
// d'HttpListener)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace PanneauxGlass.Link.LocalSend;

internal sealed class MiniHttpRequest
{
    const int MaxLine = 16384, MaxHeaders = 100;
    readonly LineReader reader;
    internal string Method = "", Path = "";
    internal Dictionary<string, string> Query = new(StringComparer.Ordinal);
    internal Dictionary<string, string> Headers = new(StringComparer.OrdinalIgnoreCase);
    // -1 : corps en morceaux (chunked).
    internal long ContentLength;
    internal bool Chunked, HasContentLength;
    internal bool BodyConsumed;

    MiniHttpRequest(LineReader reader) => this.reader = reader;

    // Se termine quand le client ferme la connexion. À n'appeler qu'une fois le corps lu ; la lecture reste en attente sans être
    // annulée (cela casserait le flux TLS) et s'achève à la fermeture de la connexion.
    internal async Task WaitForDisconnectAsync()
    {
        var sink = new byte[256];
        try
        {
            while (await reader.ReadAsync(sink, CancellationToken.None).ConfigureAwait(false) > 0)
            {
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or System.Net.Sockets
            .SocketException or OperationCanceledException)
        {
        }
    }

    internal static async Task<MiniHttpRequest?> ParseAsync(LineReader reader, CancellationToken ct)
    {
        string? first = await reader.ReadLineAsync(MaxLine, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(first))
            return null;
        string[] parts = first.Split(' ');
        if (parts.Length != 3 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
            throw new InvalidDataException("requête invalide");
        var req = new MiniHttpRequest(reader) { Method = parts[0].ToUpperInvariant() };
        string target = parts[1];
        int q = target.IndexOf('?');
        req.Path = Safe(q >= 0 ? target[..q] : target);
        if (q >= 0)
            foreach (string pair in target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                req.Query[Safe(eq >= 0 ? pair[..eq] : pair)] = eq >= 0 ? Safe(pair[(eq + 1)..]) : "";
            }
        for (int i = 0; ; i++)
        {
            string? header = await reader.ReadLineAsync(MaxLine, ct).ConfigureAwait(false);
            if (header == null || i > MaxHeaders)
                throw new InvalidDataException("en-têtes invalides");
            if (header.Length == 0)
                break;
            int colon = header.IndexOf(':');
            if (colon > 0)
                req.Headers[header[..colon].Trim()] = header[(colon + 1)..].Trim();
        }
        if (req.Headers.TryGetValue("Transfer-Encoding", out string? te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            req.Chunked = true;
            req.ContentLength = -1;
        }
        else if (req.Headers.TryGetValue("Content-Length", out string? cl))
        {
            if (!long.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out long n))
                throw new InvalidDataException("Content-Length invalide");
            req.ContentLength = n;
            req.HasContentLength = true;
        }
        return req;
    }

    static string Safe(string s)
    {
        try
        {
            return Uri.UnescapeDataString(s.Replace('+', ' '));
        }
        catch (UriFormatException) { return s; }
    }

    // Lit tout le corps (au plus `max` octets) et le passe au `sink` par morceaux.
    internal async Task ReadBodyAsync(Func<ReadOnlyMemory<byte>, ValueTask> sink, long max, CancellationToken ct)
    {
        BodyConsumed = true;
        var buffer = new byte[81920];
        long total = 0;
        if (ContentLength >= 0)
        {
            if (ContentLength > max)
                throw new InvalidDataException("corps trop grand");
            long left = ContentLength;
            while (left > 0)
            {
                int n = await reader.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), ct).ConfigureAwait(false);
                if (n == 0)
                    throw new IOException("corps interrompu");
                left -= n;
                await sink(buffer.AsMemory(0, n)).ConfigureAwait(false);
            }
            return;
        }
        while (true)
        {
            string? sizeLine = await reader.ReadLineAsync(MaxLine, ct).ConfigureAwait(false);
            if (sizeLine == null)
                throw new IOException("corps interrompu");
            int semi = sizeLine.IndexOf(';');
            if (!long.TryParse(semi >= 0 ? sizeLine[..semi] : sizeLine, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long size)
                || size < 0)
                throw new InvalidDataException("morceau invalide");
            if (size == 0)
            {
                while (!string.IsNullOrEmpty(await reader.ReadLineAsync(MaxLine, ct).ConfigureAwait(false)))
                {
                }
                return;
            }
            if (size > max - total)
                throw new InvalidDataException("corps trop grand");
            total += size;
            while (size > 0)
            {
                int n = await reader.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, size)), ct).ConfigureAwait(false);
                if (n == 0)
                    throw new IOException("corps interrompu");
                size -= n;
                await sink(buffer.AsMemory(0, n)).ConfigureAwait(false);
            }
            if (await reader.ReadLineAsync(MaxLine, ct).ConfigureAwait(false) != "")
                throw new InvalidDataException("fin de morceau invalide");
        }
    }

    internal async Task<byte[]> ReadAllAsync(int max, CancellationToken ct)
    {
        var ms = new MemoryStream();
        await ReadBodyAsync(m => { ms.Write(m.Span); return ValueTask.CompletedTask; }, max, ct).ConfigureAwait(false);
        return ms.ToArray();
    }
}

internal static class MiniHttp
{
    static string Reason(int status) => status switch
    {
        200 => "OK",
        204 => "No Content",
        400 => "Bad Request",
        403 => "Forbidden",
        404 => "Not Found",
        409 => "Conflict",
        413 => "Payload Too Large",
        422 => "Unprocessable Entity",
        500 => "Internal Server Error",
        507 => "Insufficient Storage",
        _ => "Error"
    };

    // Une seule requête par connexion : « Connection: close » évite d'avoir à vider un corps non lu.
    internal static async Task WriteAsync(Stream stream, int status, string? json, CancellationToken ct)
    {
        byte[] body = json == null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(json);
        var head = new StringBuilder();
        head.Append("HTTP/1.1 ").Append(status).Append(' ').Append(Reason(status)).Append("\r\n");
        if (json != null)
            head.Append("Content-Type: application/json; charset=utf-8\r\n");
        head.Append("Content-Length: ").Append(body.Length).Append("\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), ct).ConfigureAwait(false);
        if (body.Length > 0)
            await stream.WriteAsync(body, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }
}
