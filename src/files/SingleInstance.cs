// Côté serveur du tube d'instance unique (protocole dans backend/FilesPipe.cs). Une seule boucle d'acceptation en attente, sans minuteur
// ni scrutation : un serveur au repos est un seul ConnectNamedPipe en attente (overlapped). Un message corrompu n'atteint jamais
// l'interface et ne met jamais fin au processus.
using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Collections.Generic;
using System.Threading.Tasks;
using Winlestia.Shared;

namespace WinlestiaFiles;

internal sealed class SingleInstance : IDisposable
{
    // Base du recul exponentiel (50, 100, 200, 400 ms) quand le tube est encore détenu par l'instance qui se ferme.
    const int CreateRetryBaseMs = 50;

    // Reprise croissante (100 ms par échec) pour ne pas saturer le canal quand le résident est occupé.
    const int RetryStepMs = 100;

    internal sealed record Request(string[] Args, string Cwd, string? Cmd, bool Progress = false)
    {
        // Posé par le gestionnaire : terminé quand l'affichage commence.
        internal Task? Begun
        {
            get; set;
        }
    }

    readonly Func<Request, Task<bool>> onRequest;
    readonly Action<Exception> log;
    readonly int answerMs;
    readonly CancellationTokenSource cts = new();
    NamedPipeServerStream? pending;

    SingleInstance(Func<Request, Task<bool>> onRequest, Action<Exception> log, int answerMs)
    {
        this.onRequest = onRequest;
        this.log = log;
        this.answerMs = answerMs;
    }

    // Plusieurs instances permises, mais au plus MaxHandlers servies à la fois : un écouteur peut ainsi toujours être créé ("all pipe
    // instances are busy" ne peut pas se produire).
    const int MaxInstances = 32, MaxHandlers = 16;
    readonly SemaphoreSlim slots = new(MaxHandlers, MaxHandlers);

    static NamedPipeServerStream Create(bool first) =>
        new(FilesPipe.Name, PipeDirection.InOut, MaxInstances, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None));

    // "All pipe instances are busy" est transitoire (un client ou une instance mourante tient encore un emplacement) : courte
    // temporisation croissante, 50 -> 800 ms.
    static NamedPipeServerStream CreateRetry(CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return Create(false);
            }
            catch (IOException) when (attempt < 4 && !ct.IsCancellationRequested) { Thread.Sleep(CreateRetryBaseMs << attempt); }
        }
    }

    // Null quand une autre instance possède déjà le tube (ou qu'il ne peut pas être créé) : l'appelant tourne alors simplement en
    // autonome.
    internal static SingleInstance? TryStart(Func<Request, Task<bool>> onRequest, Action<Exception> log,
        int answerMs = FilesPipe.AnswerMs)
    {
        try
        {
            var server = new SingleInstance(onRequest, log, answerMs) { pending = Create(true) };
            _ = server.Loop();
            return server;
        }
        catch { return null; }
    }

    async Task Loop()
    {
        int failures = 0;
        bool logged = false;
        while (!cts.IsCancellationRequested)
        {
            var stream = pending!;
            bool handed = false;
            try
            {
                // saturé : l'écouteur reste actif, les clients attendent simplement leur propre court délai
                await slots.WaitAsync(cts.Token).ConfigureAwait(false);
                try
                {
                    await stream.WaitForConnectionAsync(cts.Token).ConfigureAwait(false);
                    pending = CreateRetry(cts.Token);                       // prêt pour le client suivant avant de servir celui-ci
                    failures = 0;
                    handed = true;
                    _ = Handle(stream);
                }
                finally { if (!handed) slots.Release(); }
            }
            catch (OperationCanceledException)
            {
                stream.Dispose();
                return;
            }
            catch (Exception ex)
            {
                stream.Dispose();
                if (!logged)
                {
                    logged = true;
                    log(ex);
                }           // une fois, jamais une ligne par tentative
                if (++failures >= 8)
                    return;
                try
                {
                    await Task.Delay(RetryStepMs * failures, cts.Token).ConfigureAwait(false);
                    pending = CreateRetry(cts.Token);
                }
                catch (OperationCanceledException) { return; }
                catch { continue; }
            }
        }
    }

    async Task Handle(NamedPipeServerStream stream)
    {
        using (stream)
        {
            try
            {
                using var limit = new CancellationTokenSource(2000);
                await stream.WriteAsync(BitConverter.GetBytes(Environment.ProcessId), limit.Token).ConfigureAwait(false);
                var buffer = new byte[65536];
                int n = 0;
                while (n < buffer.Length)
                {
                    int r = await stream.ReadAsync(buffer.AsMemory(n), limit.Token).ConfigureAwait(false);
                    if (r == 0)
                        break;
                    n += r;
                    if (Array.IndexOf(buffer, (byte)'\n', n - r, r) >= 0)
                        break;
                }
                if (n == 0)
                    return;                               // connecté puis parti (sonde) : rien à analyser, rien à journaliser
                var request = Parse(Encoding.UTF8.GetString(buffer, 0, n));
                if (request == null)
                    return;
                // « 1 » seulement quand la demande est réellement traitée ; refus, exception ou délai : « 0 ».
                bool done = false;
                try
                {
                    var answer = onRequest(request);
                    var begun = request.Begun ?? answer;
                    await Task.WhenAny(answer, begun).WaitAsync(TimeSpan.FromMilliseconds(answerMs)).ConfigureAwait(false);
                    if (!answer.IsCompleted)
                    {
                        if (request.Progress)
                        {
                            using var note = new CancellationTokenSource(2000);
                            await stream.WriteAsync(new[] { (byte)'S' }, note.Token).ConfigureAwait(false);
                        }
                        await answer.WaitAsync(TimeSpan.FromMilliseconds(FilesPipe.ShowMs)).ConfigureAwait(false);
                    }
                    done = await answer.ConfigureAwait(false);
                }
                catch (TimeoutException) { /* interface figée : la demande est périmée */ }
                catch (IOException) { throw; }
                catch (Exception ex) { log(ex); }
                using var reply = new CancellationTokenSource(2000);
                await stream.WriteAsync(new[] { done ? (byte)'1' : (byte)'0' }, reply.Token).ConfigureAwait(false);
                stream.WaitForPipeDrain();
            }
            catch (IOException)
            {                           // le client a abandonné (son propre budget de 150 ms) : rien à signaler
            }
            catch (OperationCanceledException)
            {
                // Client parti ou requête annulée : rien à reporter.
            }
            catch (System.Text.Json.JsonException)
            {        // données parasites d'un client étranger
            }
            catch (Exception ex) { log(ex); }
            finally { try { slots.Release(); } catch (ObjectDisposedException) { /* Sémaphore déjà libéré à l'arrêt. */ } }
        }
    }

    static Request? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        try
        {
            return ParseCore(text.Trim());
        }
        catch (JsonException) { return null; }
    }

    static Request? ParseCore(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return null;
        var args = new System.Collections.Generic.List<string>();
        if (root.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in a.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.String || args.Count >= 64)
                    return null;
                string s = e.GetString() ?? "";
                if (s.Length > 32768)
                    return null;
                args.Add(s);
            }
        }
        string cwd = root.TryGetProperty("cwd", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : "";
        string? cmd = root.TryGetProperty("cmd", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        bool progress = root.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n >= 2;
        return new Request(args.ToArray(), cwd, cmd, progress);
    }

    public void Dispose()
    {
        Safe.Try(() =>
        {
            cts.Cancel();
            pending?.Dispose();

        });
    }
}

// Demandes d'ouverture en attente du fil d'interface : chacune a une échéance (au-delà elle ne s'ouvre plus) et une réponse.
internal sealed class OpenQueue
{
    internal const int MaxPending = 20;
    // Marge sur le délai du serveur : la réponse d'une demande ouverte à la dernière limite doit encore partir.
    internal const int TtlMs = Winlestia.Shared.FilesPipe.AnswerMs - 500;

    internal sealed class Item
    {
        internal required string Arg;
        internal long Deadline;         // fixée à la création : un doublon ne la repousse pas
        readonly TaskCompletionSource begun = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task Begun => begun.Task;
        readonly TaskCompletionSource<bool> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task<bool> Reply => done.Task;
        internal void Complete(bool ok) => done.TrySetResult(ok);

        // Sur le fil d'interface. `present` donne vrai quand une fenêtre visible montre l'onglet demandé. L'échéance ne porte que
        // sur le début : commencé à temps, l'affichage est attendu (au plus ShowMs).
        internal async Task Run(Func<Task<bool>> present, long now)
        {
            bool ok = false;
            try
            {
                if (now < Deadline)
                {
                    begun.TrySetResult();
                    ok = await present().WaitAsync(TimeSpan.FromMilliseconds(Winlestia.Shared.FilesPipe.ShowMs));
                }
            }
            catch (TimeoutException) { /* affichage jamais terminé : réponse négative */ }
            finally { Complete(ok); }
        }
    }

    readonly object gate = new();
    readonly List<Item> pending = new();
    bool draining;
    Item? current;      // en cours d'affichage : un doublon attend son résultat

    // `start` : l'appelant doit lancer la boucle de vidage. Même chemin déjà en attente : fusionné. File pleine : refus.
    internal (Task<bool> Reply, Task Begun, bool Start) Add(string arg, long now)
    {
        lock (gate)
        {
            bool Same(Item p) => string.Equals(p.Arg, arg, StringComparison.OrdinalIgnoreCase);
            var same = current is { Reply.IsCompleted: false } && Same(current) ? current : pending.Find(Same);
            if (same != null)
                return (same.Reply, same.Begun, false);
            if (pending.Count >= MaxPending)
                return (Task.FromResult(false), Task.CompletedTask, false);
            var item = new Item { Arg = arg, Deadline = now + TtlMs };
            pending.Add(item);
            bool start = !draining;
            draining = true;
            return (item.Reply, item.Begun, start);
        }
    }

    internal Item? Next(bool quitting)
    {
        lock (gate)
        {
            if (quitting)
            {
                foreach (var p in pending)
                    p.Complete(false);
                pending.Clear();
            }
            if (pending.Count == 0)
            {
                draining = false;
                current = null;
                return null;
            }
            var item = pending[0];
            pending.RemoveAt(0);
            return current = item;
        }
    }

    internal static bool Shows(bool visible, string title, string target) =>
        visible && title.TrimEnd('\\').EndsWith(" - " + target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
