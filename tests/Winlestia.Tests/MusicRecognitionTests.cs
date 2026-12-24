// C# 12 / MusicRecognitionTests.cs / Reconnaissance musicale : format de signature (vecteurs des tests de shazamio-core 2.1.0, MIT,
// Copyright (c) 2024 dotX12, commit 5a7956a), déterminisme de l'empreinte, lecture des réponses Shazam/AudD (JSON figés),
// historique, service complet sur capture et HTTP factices, actions du pont. Aucun appel réseau : le HTTP est simulé.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PanneauxGlass;
using PanneauxGlass.Music;

namespace Winlestia.Tests;

public class MusicRecognitionTests
{
    const int FirstBand = 56;

    // Empreinte de chord.flac publiée par shazamio-core 2.1.0 (tests/data/chord.uri, MIT, Copyright (c) 2024 dotX12).
    const string ChordUri =
        "data:audio/vnd.shazam.sig;base64,gCX+yvGFwF3oAwAAAJwRlAAAAAAAAAAAAAAAAAAAABgAAAAAAAAAAAADAgAAAHwAAAAAQOgDAABAA"
        + "ANgUAAAAAwzbRUOPndtFA4/YG0VDj53bRQOP2BtFQ4+d20UDj9gbRUOPndtFA4/YG0VDj53bRQOP2BtFQ4+d20UDj9gbRUOPndtFA4/YG0VDj5"
        + "3bRQOQQADYJABAAAMtGyaEQDGah8VAEtqKRwBGGszIwA7aj4qPe9smREAAGsfFQBkaikcADprMyMAWmo+Kj/cbJoRAO5qHxUAbGopHABDazMjA"
        + "GRqPio+72yZEQAAax8VAGRqKRwAOmszIwBaaj4qP9xsmhEA7mofFQBsaikcAENrMyMAZGo+Kj7vbJkRAABrHxUAZGopHAA6azMjAFpqPio/3Gy"
        + "aEQDuah8VAGxqKRwAQ2szIwBkaj4qPu9smREAAGsfFQBkaikcADprMyMAWmo+Kj/cbJoRAO5qHxUAbGopHABDazMjAGRqPio+72yZEQAAax8VA"
        + "GRqKRwAOmszIwBaaj4qP9xsmhEA7mofFQBsaikcAENrMyMAZGo+Kj7vbJkRAABrHxUAZGopHAA6azMjAFpqPio/3GyaEQDuah8VAGxqKRwAQ2s"
        + "zIwBkaj4qPu9smREAAGsfFQBkaikcADprMyMAWmo+Kj/cbJoRAO5qHxUAbGopHABDazMjAGRqPio+72yZEQAAax8VAGRqKRwAOmszIwBaaj4qQ"
        + "gADYEABAAAMlGhTOAB7aGZGAH1mmmkBhmh7VD2/aFI4AJxoZkYApmh7VACkZpppP8FoUjgAm2hmRgCuaHtUAKNmmmk+v2hSOACcaGZGAKZoe1Q"
        + "ApGaaaT/BaFI4AJtoZkYArmh7VACjZpppPr9oUjgAnGhmRgCmaHtUAKRmmmk/wWhSOACbaGZGAK5oe1QAo2aaaT6/aFI4AJxoZkYApmh7VACkZ"
        + "pppP8FoUjgAm2hmRgCuaHtUAKNmmmk+v2hSOACcaGZGAKZoe1QApGaaaT/BaFI4AJtoZkYArmh7VACjZpppPr9oUjgAnGhmRgCmaHtUAKRmmmk"
        + "/wWhSOACbaGZGAK5oe1QAo2aaaT6/aFI4AJxoZkYApmh7VACkZpppP8FoUjgAm2hmRgCuaHtUAKNmmmk+v2hSOACcaGZGAKZoe1QApGaaaUMAA"
        + "2CgAAAADdJnzYwAOGcAsD32Z82MAVdnALA+/GfNjABeZwCwPvZnzYwBV2cAsD78Z82MAF5nALA+9mfNjAFXZwCwPvxnzYwAXmcAsD72Z82MAVd"
        + "nALA+/GfNjABeZwCwPvZnzYwBV2cAsD78Z82MAF5nALA+9mfNjAFXZwCwPvxnzYwAXmcAsD72Z82MAVdnALA+/GfNjABeZwCwPvZnzYwBV2cAs"
        + "A==";

    static ShazamFingerprint Of(params (int Band, SignaturePeak[] Peaks)[] bands) => new()
    {
        SampleCount = 128000,
        Bands = bands.ToDictionary(b => b.Band, b => b.Peaks.ToList())
    };

    static SignaturePeak P(uint frame, ushort magnitude, ushort bin) => new(frame, magnitude, bin);
    static uint U32(byte[] b, int at) => BitConverter.ToUInt32(b, at);

    [Fact]
    public void HeaderCarriesMagicValuesAndSampleRateId()
    {
        byte[] e = Of().Encode();
        Assert.Equal(0xcafe2580u, U32(e, 0));
        Assert.Equal(0x94119c00u, U32(e, 12));
        Assert.Equal(3u << 27, U32(e, 28));
        Assert.Equal((15u << 19) + 0x40000, U32(e, 44));
        Assert.Equal(128000u + 3840, U32(e, 40));
    }

    [Theory]
    [InlineData(8000u, 1u, 1920u)]
    [InlineData(11025u, 2u, 2646u)]
    [InlineData(16000u, 3u, 3840u)]
    [InlineData(32000u, 4u, 7680u)]
    [InlineData(44100u, 5u, 10584u)]
    [InlineData(48000u, 6u, 11520u)]
    public void EverySampleRateHasItsIdAndPadding(uint rate, uint id, uint padding)
    {
        byte[] e = new ShazamFingerprint { SampleRate = rate, SampleCount = 0 }.Encode();
        Assert.Equal(id << 27, U32(e, 28));
        Assert.Equal(padding, U32(e, 40));
    }

    [Fact]
    public void UnsupportedSampleRateIsRefused()
        => Assert.Throws<ArgumentException>(() => new ShazamFingerprint { SampleRate = 22050 }.Encode());

    [Fact]
    public void BothLengthFieldsHoldEverythingAfterTheHeader()
    {
        byte[] e = Of((0, new[] { P(0, 0x1234, 0x5678) })).Encode();
        uint body = (uint)(e.Length - 48);
        Assert.Equal(body, U32(e, 8));
        Assert.Equal(body, U32(e, 52));
    }

    [Fact]
    public void ChecksumCoversEveryByteAfterItself()
    {
        byte[] e = Of((2, new[] { P(3, 7, 9) })).Encode();
        Assert.Equal(Crc32.Compute(e, 8, e.Length - 8), U32(e, 4));
        Assert.Equal(0xCBF43926u, Crc32.Compute(Encoding.ASCII.GetBytes("123456789"), 0, 9));
    }

    [Fact]
    public void PeakIsWrittenAsDeltaFromPreviousFrame()
    {
        byte[] e = Of((0, new[] { P(0, 0x1234, 0x5678), P(7, 0x4321, 0x8765) })).Encode();
        Assert.Equal(new byte[] { 0, 0x34, 0x12, 0x78, 0x56, 7, 0x21, 0x43, 0x65, 0x87 }, e[(FirstBand + 8)..(FirstBand + 18)]);
    }

    [Theory]
    [InlineData(255u)]
    [InlineData(300u)]
    public void LargeGapIsEscapedWithAbsoluteFrame(uint frame)
    {
        byte[] e = Of((0, new[] { P(0, 1, 2), P(frame, 3, 4) })).Encode();
        var expected = new List<byte> { 0xff };
        expected.AddRange(BitConverter.GetBytes(frame));
        expected.AddRange(new byte[] { 0, 3, 0, 4, 0 });
        Assert.Equal(expected.ToArray(), e[(FirstBand + 13)..(FirstBand + 23)]);
    }

    [Fact]
    public void PeaksOutOfFrameOrderAreRefused()
        => Assert.Throws<InvalidOperationException>(() => Of((0, new[] { P(5, 1, 2), P(4, 3, 4) })).Encode());

    [Fact]
    public void BandIsPaddedToFourBytes()
    {
        byte[] e = Of((0, new[] { P(0, 1, 2) })).Encode();
        Assert.Equal(5u, U32(e, FirstBand + 4));
        Assert.Equal(FirstBand + 8 + 5 + 3, e.Length);
        Assert.Equal(new byte[] { 0, 0, 0 }, e[^3..]);
    }

    [Fact]
    public void BandsAreWrittenInAscendingOrder()
    {
        byte[] e = Of((3, new[] { P(0, 1, 2) }), (1, new[] { P(0, 1, 2) }), (2, new[] { P(0, 1, 2) }), (0, new[] { P(0, 1, 2) })).Encode();
        var markers = new List<uint>();
        for (int at = FirstBand; at < e.Length;)
        {
            markers.Add(U32(e, at));
            int len = (int)U32(e, at + 4);
            at += 8 + len + (4 - len % 4) % 4;
        }
        Assert.Equal(new uint[] { 0x60030040, 0x60030041, 0x60030042, 0x60030043 }, markers);
    }

    [Theory]
    [InlineData(249u, null)]
    [InlineData(250u, 0)]
    [InlineData(519u, 0)]
    [InlineData(520u, 1)]
    [InlineData(1450u, 2)]
    [InlineData(3500u, 3)]
    [InlineData(5500u, 3)]
    [InlineData(5501u, null)]
    public void FrequencyFallsInItsBand(uint hz, int? band) => Assert.Equal(band, ShazamSignature.BandOf(hz));

    [Fact]
    public void DurationIsTruncatedMilliseconds()
    {
        Assert.Equal(1531u, new ShazamFingerprint { SampleCount = 24500 }.DurationMs);
    }

    [Fact]
    public void DataUriSurvivesBase64RoundTrip()
    {
        var fp = Of((1, new[] { P(11, 22, 33) }));
        string uri = fp.ToDataUri();
        Assert.StartsWith("data:audio/vnd.shazam.sig;base64,", uri);
        Assert.Equal(fp.Encode(), Convert.FromBase64String(uri[uri.IndexOf(',')..][1..]));
    }

    // Le vecteur publié, relu puis réencodé par le portage, doit redonner exactement les mêmes octets (en-tête, CRC, bandes).
    [Fact]
    public void PublishedChordSignatureReencodesByteForByte()
    {
        byte[] golden = Convert.FromBase64String(ChordUri[(ChordUri.IndexOf(',') + 1)..]);
        var bands = ShazamFingerprint.DecodePeaks(golden);
        Assert.True(bands[3].Count > 20);
        var fp = new ShazamFingerprint { SampleCount = U32(golden, 40) - 3840, Bands = bands };
        Assert.Equal(golden, fp.Encode());
    }

    static short[] Chord(double seconds, double phase = 0)
    {
        int n = (int)(seconds * 16000);
        var s = new short[n];
        double[] hz = { 330, 880, 2200, 4400 };
        for (int i = 0; i < n; i++)
        {
            double t = i / 16000.0, v = 0;
            for (int k = 0; k < hz.Length; k++)
                v += Math.Sin(2 * Math.PI * hz[k] * t + phase + k) * (0.5 + 0.5 * Math.Sin(2 * Math.PI * (k + 1) * 0.7 * t));
            s[i] = (short)(v / hz.Length * 20000);
        }
        return s;
    }

    [Fact]
    public void SignatureIsDeterministicAndReachesEveryBand()
    {
        short[] samples = Chord(6);
        var a = ShazamSignature.Compute(samples);
        var b = ShazamSignature.Compute((short[])samples.Clone());
        Assert.Equal(a.Encode(), b.Encode());
        Assert.Equal((uint)samples.Length, a.SampleCount);
        Assert.Equal(new[] { 0, 1, 2, 3 }, a.Bands.Keys.OrderBy(k => k).ToArray());
        Assert.All(a.Bands.Values, l => Assert.True(l.Zip(l.Skip(1)).All(p => p.First.Frame <= p.Second.Frame)));
        Assert.Equal(a.Bands.ToDictionary(k => k.Key, k => k.Value.Count),
            ShazamFingerprint.DecodePeaks(a.Encode()).ToDictionary(k => k.Key, k => k.Value.Count));
        Assert.NotEqual(a.Encode(), ShazamSignature.Compute(Chord(6, 1.3)).Encode());
    }

    [Fact]
    public void SilenceGivesNoPeaksAndMiddleSegmentIsCentred()
    {
        Assert.Empty(ShazamSignature.Compute(new short[16000 * 3]).Bands.Values.SelectMany(v => v));
        var src = Enumerable.Range(0, 16000 * 20).Select(i => (short)(i % 30000)).ToArray();
        var mid = ShazamSignature.MiddleSegment(src, 12);
        Assert.Equal(16000 * 12, mid.Length);
        Assert.Equal(src[16000 * 4], mid[0]);
        Assert.Same(src, ShazamSignature.MiddleSegment(src, 30));
    }

    [Fact]
    public void ResamplerAndWavHaveTheExpectedShape()
    {
        var clip = new AudioClip(Enumerable.Range(0, 48000).Select(i => (float)Math.Sin(2 * Math.PI * 440 * i / 48000.0) * 0.5f).ToArray(),
            48000);
        short[] s = MusicAudio.To16k(clip);
        Assert.Equal(16000, s.Length);
        Assert.InRange(s.Max(), 15000, 17500);
        byte[] wav = MusicAudio.Wav(s);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(16000, BitConverter.ToInt32(wav, 24));
        Assert.Equal(44 + s.Length * 2, wav.Length);
    }

    const string ShazamMatch = """
        {"matches":[{"id":"1","offset":12.3}],"tagid":"T","track":{"key":"1","title":"Clair de lune","subtitle":"Claude Debussy",
         "images":{"coverart":"https://img.example/c.jpg","coverarthq":"https://img.example/hq.jpg"},
         "url":"https://www.shazam.com/track/1/clair-de-lune",
         "sections":[{"type":"SONG","metadata":[{"title":"Album","text":"Suite bergamasque"},{"title":"Label","text":"X"}]}]}}
        """;

    [Fact]
    public void ShazamMatchIsRead()
    {
        var o = ShazamClient.Parse(ShazamMatch, 42);
        Assert.Equal(RecognitionStatus.Match, o.Status);
        var t = o.Track!;
        Assert.Equal(("Clair de lune", "Claude Debussy", "Suite bergamasque", "https://img.example/hq.jpg"),
            (t.Title, t.Artist, t.Album, t.Cover));
        Assert.Equal("https://www.shazam.com/track/1/clair-de-lune", t.Link);
        Assert.Equal(42, t.At);
        Assert.Contains("youtube.com/results?search_query=Claude%20Debussy%20Clair%20de%20lune", t.YouTube);
        Assert.StartsWith("https://open.spotify.com/search/", t.Spotify);
    }

    [Theory]
    [InlineData("""{"matches":[],"tagid":"T","timestamp":1}""")]
    [InlineData("""{"matches":[{"id":"1"}]}""")]
    [InlineData("""{"matches":[{"id":"1"}],"track":{"title":""}}""")]
    public void ShazamWithoutTrackIsNoMatch(string json) => Assert.Equal(RecognitionStatus.NoMatch, ShazamClient.Parse(json, 0).Status);

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void ShazamGarbageIsAnError(string json) => Assert.Equal(RecognitionStatus.Error, ShazamClient.Parse(json, 0).Status);

    [Fact]
    public void ShazamRequestCarriesTheSignature()
    {
        var fp = Of((1, new[] { P(11, 22, 33) }));
        using var req = new ShazamClient(new HttpClient(new Canned(_ => new HttpResponseMessage())), "fr-FR", "FR").Request(fp,
            1700000000000);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.StartsWith("https://amp.shazam.com/discovery/v5/fr-FR/FR/iphone/-/tag/", req.RequestUri!.ToString());
        Assert.Equal("IPHONE", req.Headers.GetValues("X-Shazam-Platform").Single());
        using var body = JsonDocument.Parse(req.Content!.ReadAsStringAsync().Result);
        Assert.Equal(fp.ToDataUri(), body.RootElement.GetProperty("signature").GetProperty("uri").GetString());
        Assert.Equal(8000, body.RootElement.GetProperty("signature").GetProperty("samplems").GetInt32());
        Assert.Equal(1700000000000, body.RootElement.GetProperty("timestamp").GetInt64());
    }

    [Fact]
    public void ShazamHttpErrorIsReported()
    {
        var client = new ShazamClient(new HttpClient(new Canned(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests))));
        var o = client.RecognizeAsync(Of(), CancellationToken.None).Result;
        Assert.Equal(RecognitionStatus.Error, o.Status);
        Assert.Contains("429", o.Error);
    }

    [Fact]
    public void AuddMatchIsRead()
    {
        const string json = """
            {"status":"success","result":{"artist":"Daft Punk","title":"One More Time","album":"Discovery","song_link":"https://lis.tn/x",
             "spotify":{"album":{"images":[{"url":"https://i.example/a.jpg"}]},
                 "external_urls":{"spotify":"https://open.spotify.com/track/1"}}}}
            """;
        var t = AuddClient.Parse(json, 7).Track!;
        Assert.Equal(("One More Time", "Daft Punk", "Discovery", "https://i.example/a.jpg", "https://lis.tn/x", "audd"),
            (t.Title, t.Artist, t.Album, t.Cover, t.Url, t.Service));
    }

    [Fact]
    public void AuddAppleArtworkIsSized()
    {
        const string json = """
            {"status":"success","result":{"artist":"A","title":"T",
            "apple_music":{"artwork":{"url":"https://a.example/{w}x{h}.jpg"}}}}
            """;
        Assert.Equal("https://a.example/600x600.jpg", AuddClient.Parse(json, 0).Track!.Cover);
    }

    [Fact]
    public void AuddNullResultIsNoMatchAndErrorsAreReported()
    {
        Assert.Equal(RecognitionStatus.NoMatch, AuddClient.Parse("""{"status":"success","result":null}""", 0).Status);
        var o = AuddClient.Parse("""{"status":"error","error":{"error_code":900,"error_message":"Wrong API token"}}""", 0);
        Assert.Equal(RecognitionStatus.Error, o.Status);
        Assert.Equal("AudD : Wrong API token", o.Error);
    }

    [Fact]
    public void AuddRequestIsMultipartWithKeyAndWav()
    {
        string? body = null;
        var handler = new Canned(r =>
        {
            body = r.Content!.ReadAsStringAsync().Result;
            Assert.Equal(AuddClient.Endpoint, r.RequestUri!.ToString());
            return Json("""{"status":"success","result":null}""");
        });
        var o = new AuddClient(new HttpClient(handler)).RecognizeAsync("k3y", MusicAudio.Wav(new short[160]),
            CancellationToken.None).Result;
        Assert.Equal(RecognitionStatus.NoMatch, o.Status);
        Assert.Contains("name=api_token", body);
        Assert.Contains("k3y", body);
        Assert.Contains("filename=sample.wav", body);
        Assert.Contains("RIFF", body);
    }

    static MusicTrack Track(string title, string artist = "A", long at = 0) => new(title, artist, "", "", "", "shazam", at);

    [Fact]
    public void HistoryPersistsDedupesAndCaps()
    {
        using var dir = new TempDir();
        var h = new MusicHistory(dir.Path);
        h.Add(Track("One"));
        h.Add(Track("Two"));
        h.Add(Track("ONE", "a", 5));
        Assert.Equal(new[] { "ONE", "Two" }, h.Items.Select(t => t.Title));
        var again = new MusicHistory(dir.Path);
        Assert.Equal(new[] { "ONE", "Two" }, again.Items.Select(t => t.Title));
        Assert.Equal(5, again.Items[0].At);
        for (int i = 0; i < 30; i++)
            again.Add(Track("T" + i));
        Assert.Equal(MusicHistory.Max, again.Items.Count);
        Assert.Equal("T29", again.Items[0].Title);
        again.Clear();
        Assert.Empty(new MusicHistory(dir.Path).Items);
    }

    [Fact]
    public void UnreadableHistoryIsIgnored()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, MusicHistory.FileName), "{broken");
        Assert.Empty(new MusicHistory(dir.Path).Items);
    }

    [Fact]
    public void SecretRoundTripsAndIsNotStoredInClear()
    {
        string stored = MusicSecret.Protect("abc-123");
        Assert.NotEqual("", stored);
        Assert.DoesNotContain("abc-123", stored);
        Assert.Equal("abc-123", MusicSecret.Unprotect(stored));
        Assert.Equal("", MusicSecret.Unprotect("pas du base64"));
        Assert.Equal("", MusicSecret.Protect(""));
    }

    sealed class Canned(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(answer(request));
        }
    }

    sealed class FakeCapture(AudioClip clip) : IAudioCapture
    {
        public Task<AudioClip> RecordAsync(TimeSpan duration, CancellationToken token) => Task.FromResult(clip);
    }

    static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8,
        "application/json") };

    static AudioClip Sound(double seconds = 4) => new(Chord(seconds).Select(s => s / 32768f).ToArray(), 16000);

    static (MusicService Service, Canned Http, Func<int> Changes) Service(TempDir dir, AudioClip clip, Func<HttpRequestMessage,
        HttpResponseMessage> answer,
        string service = "shazam", string key = "", bool enabled = true)
    {
        int changes = 0;
        var http = new Canned(answer);
        var s = new MusicService(dir.Path, () => new MusicSettings(enabled, service, key.Length > 0), a => a(),
            () => Interlocked.Increment(ref changes),
            new FakeCapture(clip), http, TimeSpan.FromSeconds(1), () => key);
        return (s, http, () => changes);
    }

    static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static string StateOf(MusicService s) => JsonSerializer.Serialize(s.Snapshot(), Plain);

    [Fact]
    public void SilentOutputSaysSoWithoutCallingTheService()
    {
        using var dir = new TempDir();
        var (s, http, changes) = Service(dir, new AudioClip(new float[48000 * 5], 48000), _ => Json(ShazamMatch));
        using (s)
        {
            Assert.True(s.Start());
            s.Running.Wait(5000);
            Assert.Equal("silence", s.State);
            Assert.Contains("Pas de son en cours", StateOf(s));
            Assert.Equal(0, http.Calls);
            Assert.True(changes() >= 2);
        }
    }

    [Fact]
    public void SoundIsRecognisedThroughShazamAndKeptInHistory()
    {
        using var dir = new TempDir();
        var (s, http, _) = Service(dir, Sound(), r =>
        {
            Assert.Contains("amp.shazam.com", r.RequestUri!.Host);
            return Json(ShazamMatch);
        });
        using (s)
        {
            Assert.True(s.Start());
            s.Running.Wait(10000);
            Assert.Equal("result", s.State);
            Assert.Equal(1, http.Calls);
            using var doc = JsonDocument.Parse(StateOf(s));
            Assert.Equal("Clair de lune", doc.RootElement.GetProperty("track").GetProperty("title").GetString());
            Assert.Equal(1, doc.RootElement.GetProperty("history").GetArrayLength());
            Assert.Equal("shazam", doc.RootElement.GetProperty("service").GetString());
            Assert.Single(new MusicHistory(dir.Path).Items);
        }
    }

    [Fact]
    public void NoMatchAndOfflineAreReportedInFrench()
    {
        using var dir = new TempDir();
        var (s, _, _) = Service(dir, Sound(), _ => Json("""{"matches":[]}"""));
        using (s)
        {
            s.Start();
            s.Running.Wait(10000);
            Assert.Equal("none", s.State);
            Assert.Contains("Aucun résultat", StateOf(s));
        }
        var (offline, _, _) = Service(dir, Sound(), _ => throw new HttpRequestException("hors ligne"));
        using (offline)
        {
            offline.Start();
            offline.Running.Wait(10000);
            Assert.Equal("error", offline.State);
            Assert.Contains("Erreur réseau", StateOf(offline));
        }
    }

    [Fact]
    public void AuddIsUsedOnlyWithAKey()
    {
        using var dir = new TempDir();
        var (s, _, _) = Service(dir, Sound(), r =>
        {
            Assert.Equal("api.audd.io", r.RequestUri!.Host);
            return Json("""{"status":"success","result":{"artist":"A","title":"T"}}""");
        }, "audd", "key");
        using (s)
        {
            s.Start();
            s.Running.Wait(10000);
            Assert.Equal("result", s.State);
            Assert.Contains("\"service\":\"audd\"", StateOf(s));
        }
        var (fallback, _, _) = Service(dir, Sound(), r =>
        {
            Assert.Contains("shazam", r.RequestUri!.Host);
            return Json(ShazamMatch);
        }, "audd", "");
        using (fallback)
        {
            fallback.Start();
            fallback.Running.Wait(10000);
            Assert.Equal("result", fallback.State);
        }
    }

    [Fact]
    public void DisabledServiceDoesNotStart()
    {
        using var dir = new TempDir();
        var (s, http, _) = Service(dir, Sound(), _ => Json(ShazamMatch), enabled: false);
        using (s)
        {
            Assert.False(s.Start());
            Assert.Equal("idle", s.State);
            Assert.Equal(0, http.Calls);
        }
    }

    sealed class SlowCapture : IAudioCapture
    {
        public async Task<AudioClip> RecordAsync(TimeSpan duration, CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            return new AudioClip(Array.Empty<float>(), 16000);
        }
    }

    [Fact]
    public void ListeningCanBeCancelledAndOnlyOneRunsAtATime()
    {
        using var dir = new TempDir();
        using var s = new MusicService(dir.Path, () => new MusicSettings(true, "shazam", false), a => a(), () => { }, new SlowCapture(),
            new Canned(_ => Json(ShazamMatch)));
        Assert.True(s.Start());
        Assert.Equal("listening", s.State);
        Assert.Contains("Écoute…", StateOf(s));
        Assert.False(s.Start());
        s.Cancel();
        s.Running.Wait(5000);
        Assert.Equal("idle", s.State);
    }

    static MusicService MusicOf(BridgeRig r)
        => (MusicService)typeof(QtShellBridge).GetField("music", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(r.Bridge)!;

    // State() complet touche au fond d'écran réel : on lit la tranche « music » qu'il publie, produite par Snapshot().
    static JsonElement MusicState(BridgeRig r) => JsonDocument.Parse(StateOf(MusicOf(r))).RootElement.Clone();

    [Fact]
    public void BridgePreferencesDriveMusicSettings() => BridgeHandlerTests.With(r =>
    {
        r.Run("preference", """{"key":"music.service","value":"audd"}""");
        Assert.Equal("audd", r.Prefs.MusicService);
        r.Run("preference", """{"key":"music.service","value":"autre"}""");
        Assert.Equal("shazam", r.Prefs.MusicService);
        r.Run("preference", """{"key":"music.service","value":"audd"}""");
        Assert.Equal("shazam", MusicState(r).GetProperty("service").GetString());
        var (_, call, events) = r.Run("preference", """{"key":"music.auddKey","value":"  secret-key  "}""");
        Assert.Equal("Clé AudD enregistrée", call.Notice);
        Assert.Contains("music", events);
        Assert.DoesNotContain("secret-key", r.Prefs.MusicAuddKey);
        Assert.Equal("secret-key", MusicSecret.Unprotect(r.Prefs.MusicAuddKey));
        Assert.Equal("audd", MusicState(r).GetProperty("service").GetString());
        Assert.Equal("Clé AudD effacée", r.Run("preference", """{"key":"music.auddKey","value":""}""").Call.Notice);
        Assert.Equal("", r.Prefs.MusicAuddKey);
        r.Run("preference", """{"key":"music.enabled","enabled":false}""");
        Assert.False(r.Prefs.MusicEnabled);
        Assert.False(MusicState(r).GetProperty("enabled").GetBoolean());
    });

    [Fact]
    public void BridgeRecognizeRespectsTheToggleAndReportsSilence() => BridgeHandlerTests.With(r =>
    {
        r.Prefs.MusicEnabled = false;
        Assert.Equal("Reconnaissance musicale désactivée dans les paramètres", r.Run("musicRecognize").Call.Notice);
        Assert.Equal("idle", MusicOf(r).State);
        r.Prefs.MusicEnabled = true;
        r.Run("musicRecognize");
        Assert.True(MusicOf(r).Running.Wait(5000));
        Assert.Equal("silence", MusicOf(r).State);
        bool sent = false;
        Assert.True(r.PumpUntil(() => sent |= r.Bridge.DrainEvents().Contains("music")));
        Assert.Equal("Pas de son en cours", MusicState(r).GetProperty("message").GetString());
        Assert.Equal("Historique effacé", r.Run("musicClearHistory").Call.Notice);
        Assert.Null(r.Run("musicCancel").Call.Notice);
    });

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("file://attacker/share/c.jpg")]
    [InlineData(@"\\attacker\share\c.jpg")]
    [InlineData("qrc:/icons/x.png")]
    [InlineData("image://theme/x")]
    [InlineData("http://img.example/c.jpg")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https:///nohost")]
    [InlineData("/relative/c.jpg")]
    public void UnsafeCoverAndLinkAreDropped(string bad)
    {
        var t = new MusicTrack("T", "A", "", bad, bad, "shazam", 0);
        Assert.Equal(("", ""), (t.Cover, t.Url));
        Assert.StartsWith("https://www.shazam.com/search?q=", t.Link);
        Assert.Equal("", (t with { Cover = bad }).Cover);
        string json = ShazamMatch.Replace("https://img.example/hq.jpg",
            bad.Replace("\\", "\\\\")).Replace("https://www.shazam.com/track/1/clair-de-lune", bad.Replace("\\", "\\\\"));
        var parsed = ShazamClient.Parse(json, 0).Track!;
        Assert.Equal("https://img.example/c.jpg", parsed.Cover);
        Assert.Equal("", parsed.Url);
        Assert.Equal("https://img.example/hq.jpg", new MusicTrack("T", "A", "", "https://img.example/hq.jpg", "", "shazam", 0).Cover);
    }

    [Fact]
    public void TamperedHistoryCannotSmuggleLocalPaths()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, MusicHistory.FileName),
            """[{"Title":"T","Artist":"A","Album":"","Cover":"file://attacker/share/c.jpg","Url":"qrc:/x","Service":"shazam","At":1}]""");
        var t = Assert.Single(new MusicHistory(dir.Path).Items);
        Assert.Equal(("", ""), (t.Cover, t.Url));
    }

    [Fact]
    public void OversizedResponseFailsInsteadOfBuffering()
    {
        using var dir = new TempDir();
        var (s, _, _) = Service(dir, Sound(), _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[MusicService.MaxResponseBytes + 1])
        });
        using (s)
        {
            s.Start();
            s.Running.Wait(10000);
            Assert.Equal("error", s.State);
            Assert.Contains("Erreur réseau", StateOf(s));
        }
    }

    [Fact]
    public void AuddErrorMessageIsBounded()
    {
        var o = AuddClient.Parse("{\"status\":\"error\",\"error\":{\"error_message\":\"" + new string('x', 5000) + "\"}}", 0);
        Assert.InRange(o.Error.Length, 1, AuddClient.MaxErrorChars + 10);
    }

    [Fact]
    public void SnapshotNeverDecryptsTheKey()
    {
        using var dir = new TempDir();
        int reads = 0;
        using var s = new MusicService(dir.Path, () => new MusicSettings(true, "audd", true), a => a(), () => { }, new SilentCapture(),
            new Canned(_ => Json(ShazamMatch)), auddKey: () => { reads++; return "k"; });
        Assert.Contains("\"service\":\"audd\"", StateOf(s));
        Assert.Equal(0, reads);
    }

    sealed class LateCapture(TaskCompletionSource<AudioClip> gate) : IAudioCapture
    {
        public Task<AudioClip> RecordAsync(TimeSpan duration, CancellationToken token) => gate.Task;
    }

    [Fact]
    public void DisposeWaitsForTheRunAndStopsPosting()
    {
        using var dir = new TempDir();
        var gate = new TaskCompletionSource<AudioClip>();
        int posts = 0;
        var s = new MusicService(dir.Path, () => new MusicSettings(true, "shazam", false), a => { posts++; a(); }, () => { },
            new LateCapture(gate), new Canned(_ => Json(ShazamMatch)));
        Assert.True(s.Start());
        int before = posts;
        _ = Task.Run(async () => { await Task.Delay(100); gate.SetResult(Sound()); });
        s.Dispose();
        Assert.True(s.Running.IsCompleted);
        Assert.Equal(before, posts);
        Assert.False(s.Start());
    }

    [Fact]
    public void OverlongAuddKeyIsRejectedNotErased() => BridgeHandlerTests.With(r =>
    {
        r.Run("preference", """{"key":"music.auddKey","value":"good"}""");
        string stored = r.Prefs.MusicAuddKey;
        var call = r.Run("preference", "{\"key\":\"music.auddKey\",\"value\":\"" + new string('k', 300) + "\"}").Call;
        Assert.Equal("Clé AudD trop longue : vérifie ce que tu as collé.", call.Notice);
        Assert.Equal(stored, r.Prefs.MusicAuddKey);
    });

    [Fact]
    public void ShortcutDefaultsToCtrlAltM()
    {
        var p = new Preferences();
        Assert.Equal((3u, 0x4Du), (p.MusicShortcut.Modifiers, p.MusicShortcut.Key));
        p.MusicService = "nimporte";
        p.MusicShortcut = null!;
        p.Normalize();
        Assert.Equal("shazam", p.MusicService);
        Assert.Equal((3u, 0x4Du), (p.MusicShortcut.Modifiers, p.MusicShortcut.Key));
    }
}
