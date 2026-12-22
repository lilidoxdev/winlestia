// language: C# 12, file: PairingMachine.cs, target: Windows 11 / .NET 8, machine à états d'association KDE Connect (sans E/S)
using System;
namespace PanneauxGlass.Link.KdeConnect;

internal enum PairState { Unpaired, Requested, Pending, Paired }

[Flags]
internal enum PairEffect
{
    None = 0,
    SendRequest = 1,
    SendAccept = 2,
    SendReject = 4,
    AskUser = 8,
    Persist = 16,
    Forget = 32
}

// Requested : nous avons demandé ; Pending : le téléphone a demandé et l'utilisateur doit trancher. Jamais d'acceptation automatique.
internal sealed class PairingMachine
{
    internal static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(30);
    readonly Func<DateTimeOffset> clock;

    internal PairState State { get; private set; }
    internal long Timestamp { get; private set; }
    // Faux quand le téléphone n'a envoyé aucun horodatage : le code de vérification se calcule alors sans (anciens protocoles).
    internal bool TimestampKnown { get; private set; } = true;
    // Change à chaque transition : un délai armé pour une ancienne demande ne peut pas expirer la suivante.
    internal int Epoch { get; private set; }

    internal PairingMachine(bool paired, Func<DateTimeOffset>? clock = null)
    {
        this.clock = clock ?? (() => DateTimeOffset.UtcNow);
        State = paired ? PairState.Paired : PairState.Unpaired;
    }

    internal bool IsPaired => State == PairState.Paired;
    // Un appareil non associé ne peut envoyer que des paquets d'association : tout le reste est jeté.
    internal bool Allows(string packetType) => State == PairState.Paired || packetType == "kdeconnect.pair";

    PairEffect Go(PairState next, PairEffect effect)
    {
        State = next;
        Epoch++;
        return effect;
    }

    internal PairEffect OnPeerPair(bool pair, long? timestampSeconds)
    {
        if (pair)
        {
            switch (State)
            {
                case PairState.Requested:
                    return Go(PairState.Paired, PairEffect.Persist);
                case PairState.Unpaired:
                    long now = clock().ToUnixTimeSeconds();
                    long ts = timestampSeconds ?? now;
                    // Certains clients envoient des millisecondes : seule la comparaison d'horloge les ramène en secondes,
                    // la valeur brute reste celle qui entre dans le code de vérification (le téléphone hache ce qu'il a envoyé).
                    long seconds = ts > 100_000_000_000 ? ts / 1000 : ts;
                    if (Math.Abs(now - seconds) > MaxClockSkew.TotalSeconds)
                        return PairEffect.None;
                    Timestamp = ts;
                    TimestampKnown = timestampSeconds != null;
                    return Go(PairState.Pending, PairEffect.AskUser);
                default:
                    return PairEffect.None;
            }
        }
        return State switch
        {
            PairState.Paired => Go(PairState.Unpaired, PairEffect.Forget),
            PairState.Requested or PairState.Pending => Go(PairState.Unpaired, PairEffect.None),
            _ => PairEffect.None
        };
    }

    internal PairEffect UserRequest()
    {
        if (State != PairState.Unpaired)
            return PairEffect.None;
        Timestamp = clock().ToUnixTimeSeconds();
        TimestampKnown = true;
        return Go(PairState.Requested, PairEffect.SendRequest);
    }

    internal PairEffect UserDecision(bool accept)
    {
        if (State != PairState.Pending)
            return PairEffect.None;
        return accept ? Go(PairState.Paired, PairEffect.SendAccept | PairEffect.Persist) : Go(PairState.Unpaired, PairEffect.SendReject);
    }

    internal PairEffect Unpair() => State switch
    {
        PairState.Paired => Go(PairState.Unpaired, PairEffect.SendReject | PairEffect.Forget),
        PairState.Requested or PairState.Pending => Go(PairState.Unpaired, PairEffect.SendReject),
        _ => PairEffect.None
    };

    internal PairEffect Expire(int epoch)
        => epoch == Epoch && State is PairState.Requested or PairState.Pending ? Go(PairState.Unpaired, PairEffect.SendReject) : PairEffect.None;

    // Connexion perdue : la question posée à l'utilisateur est abandonnée, l'association (épinglée) reste. Notre propre demande
    // (Requested) survit jusqu'à son délai : le téléphone répond parfois sur une nouvelle liaison.
    internal PairEffect Disconnected()
        => State is PairState.Pending ? Go(PairState.Unpaired, PairEffect.None) : PairEffect.None;
}
