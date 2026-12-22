// language: C# 12, file: LinkShared.cs, target: Windows 11 / .NET 8, pièces communes aux deux protocoles de Winlestia Link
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
                ["path"] = path, ["name"] = name, ["size"] = size, ["from"] = from, ["at"] = DateTimeOffset.Now.ToString("O")
            };
        changed();
    }

    internal JsonArray Snapshot()
    {
        lock (gate)
            return new JsonArray(items.Select(t => (JsonNode)new JsonObject
            {
                ["id"] = t.Id, ["deviceId"] = t.DeviceId, ["name"] = t.Name, ["direction"] = t.Direction,
                ["progress"] = Math.Round(t.Progress, 3), ["done"] = t.Done, ["error"] = t.Error
            }).ToArray());
    }

    internal JsonObject? LastReceived { get { lock (gate) return last?.DeepClone().AsObject(); } }
}

internal sealed class PairFile
{
    internal string Name = "", Kind = "other";
    internal long Size;
}

internal sealed class PairPrompt
{
    internal string DeviceId = "", Name = "", Code = "", Protocol = "", DeviceType = "phone";
    internal int Files;
    internal long Size;
    internal List<PairFile> List = new();
    // « Toujours accepter de cet appareil » : renseigné par l'utilisateur juste avant Resolve(true).
    internal volatile bool Always;
    internal Action<bool> Resolve = _ => { };
}

// Demandes en attente (association KDE Connect, premier envoi LocalSend). Rien n'est jamais accepté sans l'utilisateur.
internal sealed class PromptBook
{
    readonly object gate = new();
    readonly List<PairPrompt> items = new();
    readonly Action changed;

    internal PromptBook(Action changed) => this.changed = changed;

    // Quelques demandes au plus : la plus ancienne est refusée quand on dépasse.
    internal const int MaxPrompts = 4;
    internal const int MaxListed = 20;

    internal void Add(PairPrompt prompt)
    {
        List<PairPrompt> evicted = new();
        lock (gate)
        {
            items.RemoveAll(p => p.DeviceId == prompt.DeviceId);
            items.Add(prompt);
            while (items.Count > MaxPrompts)
            {
                evicted.Add(items[0]);
                items.RemoveAt(0);
            }
        }
        foreach (var old in evicted)
            old.Resolve(false);
        changed();
    }

    internal void Remove(string deviceId)
    {
        bool removed;
        lock (gate)
            removed = items.RemoveAll(p => p.DeviceId == deviceId) > 0;
        if (removed)
            changed();
    }

    internal bool Resolve(string deviceId, bool accept, bool always = false)
    {
        PairPrompt? p;
        lock (gate)
        {
            p = items.FirstOrDefault(x => x.DeviceId == deviceId);
            if (p != null)
                items.Remove(p);
        }
        if (p == null)
            return false;
        p.Always = accept && always;
        p.Resolve(accept);
        changed();
        return true;
    }

    internal JsonNode? Snapshot()
    {
        lock (gate)
        {
            var p = items.FirstOrDefault();
            if (p == null)
                return null;
            var o = new JsonObject
            {
                ["deviceId"] = p.DeviceId, ["name"] = p.Name, ["code"] = p.Code, ["protocol"] = p.Protocol, ["deviceType"] = p.DeviceType
            };
            if (p.Files > 0)
            {
                o["files"] = p.Files;
                o["size"] = p.Size;
                // Seuls les premiers fichiers sont poussés : la carte en montre 3.
                o["fileList"] = new JsonArray(p.List.Take(MaxListed).Select(f => (JsonNode)new JsonObject
                {
                    ["name"] = f.Name, ["size"] = f.Size, ["fileType"] = f.Kind
                }).ToArray());
            }
            return o;
        }
    }
}

// Réception LocalSend en cours (ou son dernier résultat) pour la carte du shell. Une seule à la fois ; les mises à jour de
// progression sont limitées à 5 par seconde et ignorées hors réception. Aucune minuterie : tout vient des données reçues.
internal sealed class IncomingBook
{
    internal const long PushIntervalMs = 200;
    readonly object gate = new();
    readonly Action changed;
    string state = "", deviceId = "", name = "", deviceType = "", fileName = "", folder = "", error = "";
    int fileCount, fileIndex;
    long total, doneBytes, current, lastPushAt, lastBytes;
    double speed;
    readonly List<string> paths = new();
    internal Func<long> Clock = () => Environment.TickCount64;

    internal IncomingBook(Action changed) => this.changed = changed;

    internal bool Active { get { lock (gate) return state == "receiving"; } }

    internal void Begin(string device, string deviceName, string type, int count, long totalBytes)
    {
        lock (gate)
        {
            state = "receiving";
            deviceId = device;
            name = deviceName;
            deviceType = type;
            fileCount = count;
            fileIndex = 0;
            fileName = "";
            total = totalBytes;
            doneBytes = current = lastBytes = 0;
            speed = 0;
            lastPushAt = Clock();
            folder = error = "";
            paths.Clear();
        }
        changed();
    }

    internal void Progress(int index, string file, long received)
    {
        long now = Clock();
        lock (gate)
        {
            if (state != "receiving")
                return;
            fileIndex = index;
            fileName = file;
            current = received;
            if (now - lastPushAt < PushIntervalMs)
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
            if (state != "receiving")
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
            if (state != "receiving")
                return;
            state = "done";
            folder = savedFolder;
            current = 0;
            doneBytes = total;
        }
        changed();
    }

    // Codes : interrupted, disk_full, checksum.
    internal void Fail(string code)
    {
        lock (gate)
        {
            if (state != "receiving")
                return;
            state = "error";
            error = code;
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
            paths.Clear();
        }
        changed();
        return true;
    }

    // Terminé / erreur : l'utilisateur ferme la carte ; une réception en cours ne se ferme pas ainsi.
    internal bool Dismiss()
    {
        lock (gate)
            if (state == "receiving")
                return false;
        return Clear();
    }

    internal JsonNode? Snapshot()
    {
        lock (gate)
        {
            if (state.Length == 0)
                return null;
            long bytes = Math.Min(total, doneBytes + current);
            var o = new JsonObject
            {
                ["state"] = state, ["deviceId"] = deviceId, ["name"] = name, ["deviceType"] = deviceType,
                ["fileCount"] = fileCount, ["fileIndex"] = fileIndex, ["fileName"] = fileName,
                ["total"] = total, ["received"] = state == "done" ? total : bytes,
                ["progress"] = total <= 0 ? (state == "done" ? 1 : 0) : Math.Round((double)(state == "done" ? total : bytes) / total, 3),
                ["speed"] = (long)speed,
                ["eta"] = speed > 1 ? (long)Math.Ceiling((total - bytes) / speed) : -1,
                ["folder"] = folder, ["error"] = error,
                ["paths"] = new JsonArray(paths.Take(PromptBook.MaxListed).Select(p => (JsonNode)JsonValue.Create(p)!).ToArray())
            };
            return o;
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
        if (mime is "application/zip" or "application/x-7z-compressed" or "application/x-rar-compressed" or "application/gzip" or "application/x-tar"
            || ext is ".zip" or ".7z" or ".rar" or ".gz" or ".tar" or ".tgz" or ".xz")
            return "archive";
        return "other";
    }
}

// Ce que les protocoles partagent : magasin, transferts, demandes, notifications.
internal sealed class LinkContext
{
    internal LinkStore Store { get; }
    internal TransferBook Transfers { get; }
    internal PromptBook Prompts { get; }
    internal IncomingBook Incoming { get; }
    internal Action Changed { get; }
    internal Action<string, string> Notify { get; }
    internal string DeviceName { get; }
    internal string Inbox { get; }
    internal LinkLog Log { get; }

    internal LinkContext(LinkStore store, string deviceName, string inbox, Action changed, Action<string, string> notify)
    {
        Store = store;
        Log = new LinkLog(store.Dir);
        DeviceName = deviceName;
        Inbox = inbox;
        Changed = changed;
        Notify = notify;
        Transfers = new TransferBook(changed);
        Prompts = new PromptBook(changed);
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
        foreach (char ch in raw ?? "")
            if (!char.IsControl(ch) && "\"',;:.!?()[]<>".IndexOf(ch) < 0)
                sb.Append(ch);
        string s = sb.ToString().Trim();
        if (s.Length > 32)
            s = s[..32].Trim();
        return s.Length == 0 ? fallback : s;
    }
}

// Lecteur de lignes (paquets KDE) et d'octets (HTTP) avec tampon, sur un flux déjà chiffré.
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

    // Lecture sans tampon, octet par octet : avant TLS, un tampon avalerait le début de la poignée de main.
    internal static async Task<string?> ReadPlainLineAsync(Stream stream, int max, CancellationToken ct)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            if (await stream.ReadAsync(one.AsMemory(), ct).ConfigureAwait(false) == 0)
                return null;
            if (one[0] == (byte)'\n')
                return Encoding.UTF8.GetString(bytes.ToArray()).TrimEnd('\r');
            if (bytes.Count >= max)
                throw new InvalidDataException("ligne trop longue");
            bytes.Add(one[0]);
        }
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
