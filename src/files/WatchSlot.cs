// L'inscription aux changements d'UN volet (logique pure, testée) : une seule vivante à la fois, et une résolution de chemin
// réseau qui aboutit après un arrêt ou un changement de dossier n'inscrit rien (pas de fuite).
using System;

namespace WinlestiaFiles;

internal sealed class WatchSlot
{
    readonly Action<uint> unregister;
    int generation;

    internal WatchSlot(Action<uint> unregister) => this.unregister = unregister;

    internal uint Id
    {
        get; private set;
    }
    internal string Path { get; private set; } = "";

    // False : ce dossier est déjà surveillé. Sinon l'inscription précédente est rendue et `ticket` sert à Complete.
    internal bool Begin(string path, out int ticket)
    {
        ticket = generation;
        if (Id != 0 && string.Equals(path, Path, StringComparison.OrdinalIgnoreCase))
            return false;
        Stop();
        ticket = generation;
        return true;
    }

    internal void Complete(int ticket, string path, Func<uint> register)
    {
        if (ticket != generation || Id != 0)
            return;
        Id = register();
        if (Id != 0)
            Path = path;
    }

    internal void Stop()
    {
        generation++;
        if (Id != 0)
            unregister(Id);
        Id = 0;
        Path = "";
    }
}
