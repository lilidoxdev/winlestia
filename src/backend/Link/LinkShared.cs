// language: C# 12, file: LinkShared.cs, target: Windows 11 / .NET 8, pièces partagées de Winlestia Link
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
namespace PanneauxGlass.Link;

internal sealed class LinkTransfer
{
    internal string Id { get; } = Guid.NewGuid().ToString("N");
    internal string DeviceId = "", Name = "", Direction = "in";
    internal double Progress;
    internal bool Done;
    internal string? Error;
    internal long LastPush;
}

// Liste des transferts et dernier fichier reçu. Les progressions sont limitées à ~10 notifications par seconde et par transfert.
internal sealed class TransferBook
{
    const int Keep = 20;
    const long ProgressIntervalMs = 100;
    readonly object gate = new();
    readonly List<LinkTransfer> items = new();
    readonly Action changed;
    JsonObject? last;

    internal TransferBook(Action changed) => this.changed = changed;

    internal LinkTransfer Begin(string deviceId, string name, string direction)
    {
        var t = new LinkTransfer { DeviceId = deviceId, Name = name, Direction = direction };
        lock (gate)
        {
            items.Add(t);
            while (items.Count > Keep)
            {
                int i = items.FindIndex(x => x.Done);
                items.RemoveAt(i >= 0 ? i : 0);
            }
        }
        changed();
        return t;
    }

    internal void Progress(LinkTransfer t, double value)
    {
        long now = Environment.TickCount64;
        lock (gate)
        {
            t.Progress = Math.Clamp(value, 0, 1);
            if (now - t.LastPush < ProgressIntervalMs)
                return;
            t.LastPush = now;
        }
        changed();
    }

    internal void Finish(LinkTransfer t, string? error = null)
    {
        lock (gate)
        {
            t.Done = true;
            t.Error = error;
            if (error == null)
                t.Progress = 1;
        }
        changed();
    }

    internal void Received(string path, string name, long size, string from)
    {
        lock (gate)
            last = new JsonObject
            {
                ["path"] = path,
                ["name"] = name,
                ["size"] = size,
                ["from"] = from,
                ["at"] = DateTimeOffset.Now.ToString("O")
            };
        changed();
    }

    internal JsonArray Snapshot()
    {
        lock (gate)
            return new JsonArray(items.Select(t => (JsonNode)new JsonObject
            {
                ["id"] = t.Id,
                ["deviceId"] = t.DeviceId,
                ["name"] = t.Name,
                ["direction"] = t.Direction,
                ["progress"] = Math.Round(t.Progress, 3),
                ["done"] = t.Done,
                ["error"] = t.Error
            }).ToArray());
    }

    internal JsonObject? LastReceived
    {
        get
        {
            lock (gate)
                return last?.DeepClone().AsObject();
        }
    }
}

internal sealed class PairFile
{
    internal string Name = "", Kind = "other";
    internal long Size;
}

// La réception LocalSend, de la demande à sa fin : un seul état que la carte du shell suit.
// request -> accepted -> receiving -> done ; ou refused, cancelled (par le téléphone), failed. Une seule à la fois ; les mises à
// jour de progression sont limitées à 5 par seconde. Rien n'est jamais accepté sans l'utilisateur. Aucune minuterie.
internal sealed class IncomingBook
{
    internal const long PushIntervalMs = 200;
    internal const int MaxListed = 20;
    readonly object gate = new();
    readonly Action changed;
    string state = "", requestId = "", deviceId = "", name = "", deviceType = "", fileName = "", folder = "", error = "";
    int fileCount, fileIndex;
    long total, doneBytes, current, lastPushAt, lastBytes;
    double speed;
    TaskCompletionSource<bool>? decision;
    readonly List<PairFile> list = new();
    readonly List<string> paths = new();
    internal Func<long> Clock = () => Environment.TickCount64;

    internal IncomingBook(Action changed) => this.changed = changed;

    bool Transferring => state is "accepted" or "receiving";
    bool Open => state == "request" || Transferring;

    // Tiré au sort à chaque demande : une réponse ne vaut que pour la demande que l'utilisateur a vue.
    internal string RequestId
    {
        get
        {
            lock (gate)
                return requestId;
        }
    }
    internal string State
    {
        get
        {
            lock (gate)
                return state;
        }
    }
    internal bool Active
    {
        get
        {
            lock (gate)
                return Open;
        }
    }

    // Nouvelle demande : la tâche rendue se termine avec la décision (faux si elle est annulée ou effacée).
    internal Task<bool> Request(string device, string deviceName, string type, int count, long totalBytes, IEnumerable<PairFile> files)
    {
        var next = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            decision?.TrySetResult(false);
            decision = next;
            state = "request";
            requestId = Guid.NewGuid().ToString("N");
            deviceId = device;
            name = deviceName;
            deviceType = type;
            fileCount = count;
            fileIndex = 0;
            fileName = "";
            total = totalBytes;
            doneBytes = current = lastBytes = 0;
            speed = 0;
            folder = error = "";
            list.Clear();
            list.AddRange(files.Take(MaxListed));
            paths.Clear();
        }
        changed();
        return next.Task;
    }

    // L'état change sous le verrou avant que le serveur ne reprenne : la carte ne voit jamais de trou.
    internal bool Resolve(string id, bool accept)
    {
        lock (gate)
        {
            if (state != "request" || requestId != id)
                return false;
            state = accept ? "accepted" : "refused";
            lastPushAt = Clock();
            decision?.TrySetResult(accept);
        }
        changed();
        return true;
    }

    // L'expéditeur abandonne (avant ou après l'acceptation).
    internal void Cancel() => End("cancelled", "");

    // Codes : interrupted, disk_full, checksum.
    internal void Fail(string code) => End("failed", code);

    void End(string next, string code)
    {
        lock (gate)
        {
            if (!Open)
                return;
            state = next;
            error = code;
            decision?.TrySetResult(false);
        }
        changed();
    }

    internal void Progress(int index, string file, long received)
    {
        long now = Clock();
        lock (gate)
        {
            if (!Transferring)
                return;
            bool first = state == "accepted";
            state = "receiving";
            fileIndex = index;
            fileName = file;
            current = received;
            if (!first && now - lastPushAt < PushIntervalMs)
                return;
            long bytes = doneBytes + current;
            double instant = (bytes - lastBytes) * 1000.0 / Math.Max(1, now - lastPushAt);
            speed = speed <= 0 ? instant : speed * 0.6 + instant * 0.4;
            lastBytes = bytes;
            lastPushAt = now;
        }
        changed();
    }

    internal void FileDone(string path, long size)
    {
        lock (gate)
        {
            if (!Transferring)
                return;
            doneBytes += size;
            current = 0;
            paths.Add(path);
        }
    }

    internal void Finish(string savedFolder)
    {
        lock (gate)
        {
            if (!Transferring)
                return;
            state = "done";
            folder = savedFolder;
            current = 0;
            doneBytes = total;
        }
        changed();
    }

    // Rien n'est poussé s'il n'y avait rien à effacer.
    internal bool Clear()
    {
        lock (gate)
        {
            if (state.Length == 0)
                return false;
            state = "";
            decision?.TrySetResult(false);
            list.Clear();
            paths.Clear();
        }
        changed();
        return true;
    }

    // Terminé / annulé / erreur : l'utilisateur ferme la carte ; une demande ou une réception en cours ne se ferme pas ainsi.
    internal bool Dismiss()
    {
        lock (gate)
            if (Open)
                return false;
        return Clear();
    }

    internal JsonNode? Snapshot()
    {
        lock (gate)
        {
            if (state.Length == 0)
                return null;
            long bytes = state == "done" ? total : Math.Min(total, doneBytes + current);
            return new JsonObject
            {
                ["state"] = state,
                ["requestId"] = requestId,
                ["deviceId"] = deviceId,
                ["name"] = name,
                ["deviceType"] = deviceType,
                ["fileCount"] = fileCount,
                ["fileIndex"] = fileIndex,
                ["fileName"] = fileName,
                ["total"] = total,
                ["received"] = bytes,
                ["progress"] = total <= 0 ? (state == "done" ? 1 : 0) : Math.Round((double)bytes / total, 3),
                ["speed"] = (long)speed,
                ["eta"] = speed > 1 ? (long)Math.Ceiling((total - bytes) / speed) : -1,
                ["folder"] = folder,
                ["error"] = error,
                // Seuls les premiers fichiers sont poussés : la carte en montre 3.
                ["fileList"] = new JsonArray(list.Select(f => (JsonNode)new JsonObject
                {
                    ["name"] = f.Name,
                    ["size"] = f.Size,
                    ["fileType"] = f.Kind
                }).ToArray()),
                ["paths"] = new JsonArray(paths.Take(MaxListed).Select(p => (JsonNode)JsonValue.Create(p)!).ToArray())
            };
        }
    }
}

// Famille d'un fichier (icône de la carte) d'après le type MIME annoncé, sinon l'extension.
internal static class LinkFiles
{
    internal static string Kind(string name, string? mime)
    {
        mime = (mime ?? "").ToLowerInvariant();
        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (mime.StartsWith("image/") || ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".heic" or ".avif" or ".svg")
            return "image";
        if (mime == "application/pdf" || ext == ".pdf")
            return "pdf";
        if (mime.StartsWith("audio/") || ext is ".mp3" or ".wav" or ".flac" or ".ogg" or ".m4a" or ".aac" or ".opus")
            return "audio";
        if (mime.StartsWith("video/") || ext is ".mp4" or ".mkv" or ".mov" or ".avi" or ".webm" or ".m4v")
            return "video";
        if (mime is "application/zip" or "application/x-7z-compressed"
            or "application/x-rar-compressed" or "application/gzip" or "application/x-tar"
            || ext is ".zip" or ".7z" or ".rar" or ".gz" or ".tar" or ".tgz" or ".xz")
            return "archive";
        return "other";
    }
}

// Magasin, transferts, réception en cours, notifications.
internal sealed class LinkContext
{
    internal LinkStore Store
    {
        get;
    }
    internal TransferBook Transfers
    {
        get;
    }
    internal IncomingBook Incoming
    {
        get;
    }
    internal Action Changed
    {
        get;
    }
    internal Action<string, string> Notify
    {
        get;
    }
    internal string DeviceName
    {
        get;
    }
    internal string Inbox
    {
        get;
    }
    internal LinkLog Log
    {
        get;
    }

    internal LinkContext(LinkStore store, string deviceName, string inbox, Action changed, Action<string, string> notify)
    {
        Store = store;
        Log = new LinkLog(store.Dir);
        DeviceName = deviceName;
        Inbox = inbox;
        Changed = changed;
        Notify = notify;
        Transfers = new TransferBook(changed);
        Incoming = new IncomingBook(changed);
    }

    // Refuse un envoi plus gros que l'espace libre (marge de 16 Mo).
    internal void EnsureRoom(long size)
    {
        Directory.CreateDirectory(Inbox);
        try
        {
            long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Inbox))!).AvailableFreeSpace;
            if (size + (16L << 20) > free)
                throw new IOException("Espace disque insuffisant");
        }
        catch (ArgumentException) { }
    }

    internal static string SafeName(string? raw, string fallback)
    {
        var sb = new StringBuilder();
        foreach (char ch in FileNameSanitizer.Visible(raw ?? ""))
            if ("\"',;:.!?()[]<>".IndexOf(ch) < 0)
                sb.Append(ch);
        string s = sb.ToString().Trim();
        if (s.Length > 32)
            s = s[..32].Trim();
        return s.Length == 0 ? fallback : s;
    }
}

// Lecteur de lignes et d'octets (HTTP) avec tampon, sur un flux déjà chiffré.
internal sealed class LineReader
{
    readonly Stream stream;
    readonly byte[] buffer = new byte[16384];
    int start, end;

    internal LineReader(Stream stream) => this.stream = stream;

    internal async Task<string?> ReadLineAsync(int max, CancellationToken ct)
    {
        MemoryStream? acc = null;
        while (true)
        {
            if (start == end)
            {
                start = 0;
                end = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (end == 0)
                    return null;
            }
            int nl = Array.IndexOf(buffer, (byte)'\n', start, end - start);
            int take = (nl < 0 ? end : nl) - start;
            if ((acc?.Length ?? 0) + take > max)
                throw new InvalidDataException("ligne trop longue");
            if (nl >= 0)
            {
                string line = acc == null ? Encoding.UTF8.GetString(buffer, start, take) : Join(acc, take);
                start = nl + 1;
                return line.TrimEnd('\r');
            }
            acc ??= new MemoryStream();
            acc.Write(buffer, start, take);
            start = end;
        }

        string Join(MemoryStream a, int tail)
        {
            a.Write(buffer, start, tail);
            return Encoding.UTF8.GetString(a.GetBuffer(), 0, (int)a.Length);
        }
    }

    internal async ValueTask<int> ReadAsync(Memory<byte> target, CancellationToken ct)
    {
        if (start < end)
        {
            int n = Math.Min(target.Length, end - start);
            buffer.AsSpan(start, n).CopyTo(target.Span);
            start += n;
            return n;
        }
        return await stream.ReadAsync(target, ct).ConfigureAwait(false);
    }
}

// Borne les tâches sortantes déclenchées par des paquets UDP : au plus N en parallèle, et une par adresse toutes les 5 s (sans minuterie).
internal sealed class OutboundGate
{
    readonly SemaphoreSlim slots;
    readonly Dictionary<string, long> last = new();
    readonly long spacing;
    readonly object gate = new();

    internal OutboundGate(int parallel = 4, int spacingMs = 5000)
    {
        slots = new SemaphoreSlim(parallel, parallel);
        spacing = spacingMs;
    }

    internal bool TryEnter(System.Net.IPAddress ip)
    {
        long now = Environment.TickCount64;
        string key = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString();
        lock (gate)
        {
            if (last.TryGetValue(key, out long t) && now - t < spacing)
                return false;
            if (!slots.Wait(0))
                return false;
            if (last.Count >= 256)
                foreach (string k in last.Where(e => now - e.Value >= spacing).Select(e => e.Key).ToList())
                    last.Remove(k);
            if (last.Count >= 256)
            {
                slots.Release();
                return false;
            }
            last[key] = now;
            return true;
        }
    }

    internal void Leave() => slots.Release();
}
