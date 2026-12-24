// File des ouvertures demandées pendant qu'une autre s'affiche (ShowAt n'est jamais réentrant). Chaque demande reçoit sa réponse après
// son propre traitement, jamais avant : un accusé calculé trop tôt lirait le titre de la fenêtre précédente. Sans WPF, testable.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace WinlestiaFiles;

internal sealed class ShowQueue
{
    readonly int max;
    readonly Queue<(string Path, string? Select, TaskCompletionSource<bool> Done)> waiting = new();
    bool busy;

    internal ShowQueue(int max) => this.max = max;
    internal int Count => waiting.Count;

    // `core` affiche une demande et dit si elle est réellement à l'écran ; `closed` : la fenêtre n'existe plus.
    internal Task<bool> Run(string path, string? select, Func<string, string?, bool> core, Func<bool> closed)
    {
        if (closed() || busy && waiting.Count >= max)
            return Task.FromResult(false);
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        waiting.Enqueue((path, select, done));
        if (busy)
            return done.Task;
        busy = true;
        try
        {
            while (waiting.TryDequeue(out var next))
            {
                try
                {
                    next.Done.TrySetResult(!closed() && core(next.Path, next.Select));
                }
                catch (Exception ex) { next.Done.TrySetException(ex); }
            }
        }
        finally { busy = false; }
        return done.Task;
    }

    // Reprises par quelqu'un d'autre (`handled`) ou abandonnées ; les chemins sont rendus à l'appelant.
    internal List<string> Drop(bool handled)
    {
        var paths = new List<string>();
        while (waiting.TryDequeue(out var next))
        {
            paths.Add(next.Path);
            next.Done.TrySetResult(handled);
        }
        return paths;
    }
}
