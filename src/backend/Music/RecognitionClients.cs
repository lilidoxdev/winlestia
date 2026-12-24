// C# 12 / RecognitionClients.cs / Envoi d'une empreinte au service de reconnaissance et lecture de la réponse.
// Shazam (par défaut) : protocole non officiel tel que ShazamIO l'emploie (https://github.com/shazamio/ShazamIO, MIT, commit 9b410df).
// AudD (facultatif) : API officielle https://docs.audd.io, avec la clé que l'utilisateur colle dans les paramètres.
// La clé AudD n'est jamais journalisée ; seul un extrait sans données personnelles part vers le service choisi.
using System;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PanneauxGlass.Music;

internal sealed record MusicTrack(string Title, string Artist, string Album, string Cover, string Url, string Service, long At)
{
    // Pochette et lien viennent du service ou de music-history.json : seule une adresse https:// absolue avec un hôte passe.
    // Tout le reste (file:, qrc:, image://, UNC…) est vidé, quelle que soit la voie d'entrée (constructeur, JSON, with).
    readonly string cover = SafeUrl(Cover), url = SafeUrl(Url);
    public string Cover
    {
        get => cover; init => cover = SafeUrl(value);
    }
    public string Url
    {
        get => url; init => url = SafeUrl(value);
    }

    internal static string SafeUrl(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 2048 && Uri.TryCreate(value.Trim(), UriKind.Absolute, out var u)
            && u.Scheme == Uri.UriSchemeHttps && !u.IsUnc && u.Host.Length > 0 ? u.AbsoluteUri : "";

    static string Query(string artist, string title) => Uri.EscapeDataString((artist + " " + title).Trim());
    internal string YouTube => "https://www.youtube.com/results?search_query=" + Query(Artist, Title);
    internal string Spotify => "https://open.spotify.com/search/" + Query(Artist, Title);
    // Lien principal : la page du morceau rendue par le service, sinon une recherche Shazam.
    internal string Link => Url.Length > 0 ? Url
        : "https://www.shazam.com/search?q=" + Query(Artist, Title);
}

internal enum RecognitionStatus
{
    Match, NoMatch, Error
}

internal sealed record RecognitionOutcome(RecognitionStatus Status, MusicTrack? Track = null, string Error = "")
{
    internal static RecognitionOutcome None => new(RecognitionStatus.NoMatch);
    internal static RecognitionOutcome Fail(string message) => new(RecognitionStatus.Error, null, message);
}

internal static class JsonRead
{
    internal static string Str(JsonElement e, params string[] path)
    {
        foreach (string p in path)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e))
                return "";
        }
        return e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : "";
    }
}

internal sealed class ShazamClient
{
    const string Endpoint = "https://amp.shazam.com/discovery/v5/{0}/{1}/iphone/-/tag/{2}/{3}?sync=true&webv3=true&sampling=true"
        + "&connected=&shazamapiversion=v3&sharehub=true&hubv5minorversion=v5.1&hidelb=true&video=v3";
    const string UserAgent = "Dalvik/2.1.0 (Linux; U; Android 5.0.2; VS980 4G Build/LRX22G)";
    readonly HttpClient http;
    readonly string language, country;

    internal ShazamClient(HttpClient http, string language = "fr-FR", string country = "FR")
    {
        this.http = http;
        this.language = language;
        this.country = country;
    }

    internal static string Body(ShazamFingerprint fp, long timestampMs) => JsonSerializer.Serialize(new
    {
        timezone = "Europe/Paris",
        signature = new
        {
            uri = fp.ToDataUri(),
            samplems = fp.DurationMs
        },
        timestamp = timestampMs,
        context = new
        {
        },
        geolocation = new
        {
        }
    });

    internal HttpRequestMessage Request(ShazamFingerprint fp, long timestampMs)
    {
        string url = string.Format(CultureInfo.InvariantCulture, Endpoint, language, country,
            Guid.NewGuid().ToString().ToUpperInvariant(), Guid.NewGuid().ToString().ToUpperInvariant());
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(Body(fp, timestampMs), Encoding.UTF8,
            "application/json")
        };
        req.Headers.TryAddWithoutValidation("X-Shazam-Platform", "IPHONE");
        req.Headers.TryAddWithoutValidation("X-Shazam-AppVersion", "14.1.0");
        req.Headers.TryAddWithoutValidation("Accept", "*/*");
        req.Headers.TryAddWithoutValidation("Accept-Language", language);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        return req;
    }

    internal async Task<RecognitionOutcome> RecognizeAsync(ShazamFingerprint fp, CancellationToken token)
    {
        using var req = Request(fp, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        using var res = await http.SendAsync(req, token).ConfigureAwait(false);
        string text = await res.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
            return RecognitionOutcome.Fail("Shazam a répondu " + (int)res.StatusCode + ".");
        return Parse(text, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    internal static RecognitionOutcome Parse(string json, long at)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return RecognitionOutcome.Fail("Réponse illisible.");
            bool matched = root.TryGetProperty("matches", out var m) && m.ValueKind == JsonValueKind.Array && m.GetArrayLength() > 0;
            if (!matched || !root.TryGetProperty("track", out var t) || t.ValueKind != JsonValueKind.Object)
                return RecognitionOutcome.None;
            string title = JsonRead.Str(t, "title");
            if (title.Length == 0)
                return RecognitionOutcome.None;
            string cover = MusicTrack.SafeUrl(JsonRead.Str(t, "images", "coverarthq")) is { Length: > 0 } hq ? hq
                : JsonRead.Str(t, "images", "coverart");
            string url = MusicTrack.SafeUrl(JsonRead.Str(t, "url")) is { Length: > 0 } u ? u : JsonRead.Str(t, "share", "href");
            string album = "";
            if (t.TryGetProperty("sections", out var sections) && sections.ValueKind == JsonValueKind.Array)
                foreach (var s in sections.EnumerateArray())
                    if (s.TryGetProperty("metadata", out var md) && md.ValueKind == JsonValueKind.Array)
                        foreach (var item in md.EnumerateArray())
                            if (JsonRead.Str(item, "title") is "Album" or "Álbum")
                                album = JsonRead.Str(item, "text");
            return new(RecognitionStatus.Match, new MusicTrack(title, JsonRead.Str(t, "subtitle"), album, cover, url, "shazam", at));
        }
        catch (JsonException)
        {
            return RecognitionOutcome.Fail("Réponse illisible.");
        }
    }
}

internal sealed class AuddClient
{
    internal const string Endpoint = "https://api.audd.io/";
    internal const int MaxErrorChars = 200;
    readonly HttpClient http;

    internal AuddClient(HttpClient http) => this.http = http;

    internal static MultipartFormDataContent Content(string key, byte[] wav)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(key), "api_token" },
            { new StringContent("apple_music,spotify"), "return" }
        };
        var file = new ByteArrayContent(wav);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "sample.wav");
        return form;
    }

    internal async Task<RecognitionOutcome> RecognizeAsync(string key, byte[] wav, CancellationToken token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = Content(key, wav) };
        using var res = await http.SendAsync(req, token).ConfigureAwait(false);
        string text = await res.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
            return RecognitionOutcome.Fail("AudD a répondu " + (int)res.StatusCode + ".");
        return Parse(text, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    internal static RecognitionOutcome Parse(string json, long at)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return RecognitionOutcome.Fail("Réponse illisible.");
            if (JsonRead.Str(root, "status") != "success")
            {
                string message = JsonRead.Str(root, "error", "error_message");
                if (message.Length > MaxErrorChars)
                    message = message[..MaxErrorChars].TrimEnd() + "…";
                return RecognitionOutcome.Fail(message.Length > 0 ? "AudD : " + message : "AudD a refusé la demande.");
            }
            if (!root.TryGetProperty("result", out var r) || r.ValueKind != JsonValueKind.Object)
                return RecognitionOutcome.None;
            string title = JsonRead.Str(r, "title");
            if (title.Length == 0)
                return RecognitionOutcome.None;
            string cover = "";
            if (r.TryGetProperty("spotify", out var sp) && sp.ValueKind == JsonValueKind.Object
                && sp.TryGetProperty("album", out var al) && al.ValueKind == JsonValueKind.Object
                && al.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array && images.GetArrayLength() > 0)
                cover = MusicTrack.SafeUrl(JsonRead.Str(images[0], "url"));
            if (cover.Length == 0 && JsonRead.Str(r, "apple_music", "artwork", "url") is { Length: > 0 } art)
                cover = art.Replace("{w}", "600").Replace("{h}", "600");
            string url = MusicTrack.SafeUrl(JsonRead.Str(r, "song_link")) is { Length: > 0 } link ? link
                : JsonRead.Str(r, "spotify", "external_urls", "spotify");
            return new(RecognitionStatus.Match, new MusicTrack(title, JsonRead.Str(r, "artist"), JsonRead.Str(r, "album"), cover, url,
                "audd", at));
        }
        catch (JsonException)
        {
            return RecognitionOutcome.Fail("Réponse illisible.");
        }
    }
}
