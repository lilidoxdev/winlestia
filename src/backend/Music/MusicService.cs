// C# 12 / MusicService.cs / Reconnaissance musicale à la demande : écoute la sortie audio quelques secondes, calcule l'empreinte,
// interroge Shazam (ou AudD si une clé est enregistrée) et garde un petit historique local.
// Rien ne tourne au repos : pas de minuteur, pas de capture permanente ; une seule reconnaissance à la fois.
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace PanneauxGlass.Music;

// HasKey seulement : la clé AudD n'est déchiffrée (DPAPI) qu'au moment d'une reconnaissance, jamais pour un simple état.
internal sealed record MusicSettings(bool Enabled, string Service, bool HasKey);

internal sealed class MusicService : IDisposable
{
    internal static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(10);
    // Moins de deux secondes de son réel : la sortie était muette pendant l'écoute.
    const double MinSoundSeconds = 2;
    // Une réponse de reconnaissance tient en quelques kilo-octets : au-delà, la requête échoue au lieu de tout mettre en mémoire.
    internal const int MaxResponseBytes = 1024 * 1024;
    static readonly TimeSpan DisposeWait = TimeSpan.FromSeconds(2);

    readonly Func<MusicSettings> settings;
    readonly Func<string> auddKey;
    readonly Action<Action> post;
    readonly Action changed;
    readonly IAudioCapture capture;
    readonly HttpClient http;
    readonly TimeSpan duration;
    readonly object gate = new();
    readonly MusicHistory history;
    CancellationTokenSource? cts;
    string state = "idle", message = "";
    MusicTrack? track;
    volatile bool disposed;

    internal MusicService(string dataDir, Func<MusicSettings> settings, Action<Action> post, Action changed,
        IAudioCapture? capture = null, HttpMessageHandler? handler = null, TimeSpan? duration = null, Func<string>? auddKey = null)
    {
        this.settings = settings;
        this.auddKey = auddKey ?? (() => "");
        this.post = post;
        this.changed = changed;
        this.capture = capture ?? new LoopbackCapture();
        this.duration = duration ?? DefaultDuration;
        http = new HttpClient(handler ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(20),
            MaxResponseContentBufferSize = MaxResponseBytes
        };
        history = new MusicHistory(dataDir);
    }

    internal Task Running { get; private set; } = Task.CompletedTask;
    internal string State
    {
        get
        {
            lock (gate)
                return state;
        }
    }
    internal bool Busy => State is "listening" or "recognizing";
    internal MusicHistory History => history;

    internal object Snapshot()
    {
        var s = settings();
        lock (gate)
            return new
            {
                enabled = s.Enabled,
                service = s.Service == "audd" && s.HasKey ? "audd" : "shazam",
                state,
                message,
                seconds = (int)duration.TotalSeconds,
                track = track == null ? null : View(track),
                history = history.Items.Select(View).ToArray()
            };
    }

    static object View(MusicTrack t) => new
    {
        title = t.Title,
        artist = t.Artist,
        album = t.Album,
        cover = t.Cover,
        link = t.Link,
        youtube = t.YouTube,
        spotify = t.Spotify,
        service = t.Service,
        at = t.At
    };

    // Sans effet une fois le service libéré : une écoute encore en vol ne doit plus rien poster vers un dispatcher disparu.
    void Set(string next, string text, MusicTrack? found = null, bool keepTrack = false)
    {
        if (disposed)
            return;
        lock (gate)
        {
            state = next;
            message = text;
            if (!keepTrack)
                track = found;
        }
        post(changed);
    }

    // Faux si la fonction est désactivée ou si une écoute est déjà en cours (le second appui l'annule plutôt que d'en lancer une autre).
    internal bool Start()
    {
        if (disposed || !settings().Enabled)
            return false;
        CancellationTokenSource source;
        lock (gate)
        {
            if (state is "listening" or "recognizing")
                return false;
            cts?.Dispose();
            cts = source = new CancellationTokenSource();
            state = "listening";
            message = "Écoute…";
        }
        post(changed);
        Running = Task.Run(() => RunAsync(source.Token));
        return true;
    }

    internal void Cancel()
    {
        CancellationTokenSource? source;
        lock (gate)
            source = state is "listening" or "recognizing" ? cts : null;
        if (source == null)
            return;
        Safe.Try(source.Cancel);
    }

    internal void ClearHistory()
    {
        history.Clear();
        post(changed);
    }

    async Task RunAsync(CancellationToken token)
    {
        try
        {
            var clip = await capture.RecordAsync(duration, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (clip.SampleRate <= 0 || clip.Samples.Length < clip.SampleRate * MinSoundSeconds
                || MusicAudio.Rms(clip.Samples) < MusicAudio.SilenceRms)
            {
                Set("silence", "Pas de son en cours", keepTrack: true);
                return;
            }
            Set("recognizing", "Recherche…", keepTrack: true);
            short[] samples = MusicAudio.To16k(clip);
            var s = settings();
            string key = s.Service == "audd" && s.HasKey ? auddKey() : "";
            RecognitionOutcome outcome = key.Length > 0
                ? await new AuddClient(http).RecognizeAsync(key, MusicAudio.Wav(samples), token).ConfigureAwait(false)
                : await new ShazamClient(http).RecognizeAsync(ShazamSignature.Compute(ShazamSignature.MiddleSegment(samples)),
                    token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            switch (outcome.Status)
            {
                case RecognitionStatus.Match when outcome.Track != null:
                    history.Add(outcome.Track);
                    Set("result", "", outcome.Track);
                    break;
                case RecognitionStatus.Error:
                    Set("error", outcome.Error.Length > 0 ? outcome.Error : "Le service n’a pas répondu.", keepTrack: true);
                    break;
                default:
                    Set("none", "Aucun résultat", keepTrack: true);
                    break;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Set("idle", "", keepTrack: true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Set("error", "Erreur réseau : service de reconnaissance injoignable.", keepTrack: true);
        }
        catch (Exception ex)
        {
            Store.Log("Reconnaissance musicale : " + ex.GetType().Name);
            Set("error", "La capture audio a échoué.", keepTrack: true);
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        Cancel();
        disposed = true;
        try
        {
            Running.Wait(DisposeWait);
        }
        catch (AggregateException)
        {
        }
        http.Dispose();
    }
}
