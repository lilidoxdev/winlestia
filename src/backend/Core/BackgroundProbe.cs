// C# 12, fichier BackgroundProbe.cs, cible Windows 11 / .NET 8, réponse lente lue sans jamais bloquer l'appelant
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PanneauxGlass;

internal sealed class BackgroundProbe(Func<bool> query)
{
    int state = -1, asked; // -1 inconnu, 0 faux, 1 vrai

    // Dernière réponse connue, sinon null ; la première lecture lance la question en fond, une seule fois.
    internal bool? Value
    {
        get
        {
            int known = Volatile.Read(ref state);
            if (known >= 0)
                return known == 1;
            if (Interlocked.Exchange(ref asked, 1) == 0)
                _ = Task.Run(Discover);
            return null;
        }
    }
    internal void Set(bool value) => Volatile.Write(ref state, value ? 1 : 0);
    internal void Refresh() => Set(query());
    // Première réponse, parfois lente : elle n'écrase pas celle posée entre-temps (création ou suppression de la tâche).
    void Discover() => Interlocked.CompareExchange(ref state, query() ? 1 : 0, -1);
}
