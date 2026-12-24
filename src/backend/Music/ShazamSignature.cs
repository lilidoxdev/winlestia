// C# 12 / ShazamSignature.cs / Empreinte audio au format de signature Shazam (16 kHz, mono, 16 bits).
// Portage en C# de shazamio-core 2.1.0 (src/fingerprinting/algorithm.rs et signature_format.rs, commit 5a7956a),
// Copyright (c) 2024 dotX12, licence MIT : https://github.com/shazamio/shazamio-core
// Les versions <= 2.0.0 de shazamio-core contiennent du code de SongRec (GPL) : rien n'est repris de celles-ci ni de SongRec.
// Voir THIRD_PARTY_NOTICES.md.
using System;
using System.Collections.Generic;
using System.Linq;

namespace PanneauxGlass.Music;

internal readonly record struct SignaturePeak(uint Frame, ushort Magnitude, ushort RefinedBin);

internal sealed class ShazamFingerprint
{
    const string UriPrefix = "data:audio/vnd.shazam.sig;base64,";
    const uint HeaderMagic = 0xcafe2580, SecondMagic = 0x94119c00, FixedValue = 0x007c0000, BodyMagic = 0x40000000, BandMarker = 0x60030040;

    internal uint SampleRate { get; init; } = ShazamSignature.SampleRate;
    internal uint SampleCount
    {
        get; init;
    }
    internal Dictionary<int, List<SignaturePeak>> Bands { get; init; } = new();

    // Calculé en float puis tronqué, comme la bibliothèque d'origine.
    internal uint DurationMs => (uint)((float)SampleCount / SampleRate * 1000f);

    internal static uint RateId(uint rate) => rate switch
    {
        8000 => 1,
        11025 => 2,
        16000 => 3,
        32000 => 4,
        44100 => 5,
        48000 => 6,
        _ => throw new ArgumentException("Fréquence d'échantillonnage non prise en charge : " + rate)
    };

    static byte[] EncodePeaks(List<SignaturePeak> peaks)
    {
        var bytes = new List<byte>(peaks.Count * 5);
        uint previous = 0;
        foreach (var p in peaks)
        {
            if (p.Frame < previous)
                throw new InvalidOperationException("Les pics d'une bande doivent suivre l'ordre des trames.");
            uint delta = p.Frame - previous;
            if (delta >= 0xff)
            {
                bytes.Add(0xff);
                bytes.AddRange(BitConverter.GetBytes(p.Frame));
                delta = 0;
            }
            bytes.Add((byte)delta);
            bytes.AddRange(BitConverter.GetBytes(p.Magnitude));
            bytes.AddRange(BitConverter.GetBytes(p.RefinedBin));
            previous = p.Frame;
        }
        return bytes.ToArray();
    }

    internal byte[] Encode()
    {
        var body = new List<byte>();
        foreach (var band in Bands.Keys.OrderBy(k => k))
        {
            byte[] peaks = EncodePeaks(Bands[band]);
            body.AddRange(BitConverter.GetBytes(BandMarker + (uint)band));
            body.AddRange(BitConverter.GetBytes((uint)peaks.Length));
            body.AddRange(peaks);
            while (body.Count % 4 != 0)
                body.Add(0);
        }
        uint bodyLength = (uint)(body.Count + 8);
        uint padded = SampleCount + SampleRate * 24 / 100;
        uint[] words = { HeaderMagic, 0, bodyLength, SecondMagic, 0, 0, 0, RateId(SampleRate) << 27, 0, 0, padded, FixedValue, BodyMagic,
            bodyLength };
        var signature = new byte[words.Length * 4 + body.Count];
        for (int i = 0; i < words.Length; i++)
            BitConverter.GetBytes(words[i]).CopyTo(signature, i * 4);
        body.CopyTo(signature, words.Length * 4);
        BitConverter.GetBytes(Crc32.Compute(signature, 8, signature.Length - 8)).CopyTo(signature, 4);
        return signature;
    }

    internal string ToDataUri() => UriPrefix + Convert.ToBase64String(Encode());

    // Lecture inverse (tests et diagnostic) : rend les pics par bande d'une signature encodée.
    internal static Dictionary<int, List<SignaturePeak>> DecodePeaks(byte[] signature)
    {
        var bands = new Dictionary<int, List<SignaturePeak>>();
        int offset = 56;
        while (offset + 8 <= signature.Length)
        {
            int band = (int)(BitConverter.ToUInt32(signature, offset) - BandMarker);
            int length = (int)BitConverter.ToUInt32(signature, offset + 4);
            int at = offset + 8, end = at + length;
            var list = new List<SignaturePeak>();
            uint frame = 0;
            while (at < end)
            {
                if (signature[at] == 0xff)
                {
                    frame = BitConverter.ToUInt32(signature, at + 1);
                    at += 5;
                }
                frame += signature[at];
                list.Add(new SignaturePeak(frame, BitConverter.ToUInt16(signature, at + 1), BitConverter.ToUInt16(signature, at + 3)));
                at += 5;
            }
            bands[band] = list;
            offset = end + (4 - length % 4) % 4;
        }
        return bands;
    }
}

internal static class ShazamSignature
{
    internal const uint SampleRate = 16000;
    internal const int DefaultSegmentSeconds = 12;
    const int FrameLength = 2048, Hop = 128, BinCount = FrameLength / 2 + 1, HistoryLength = 256, PeakLag = 45, ReferenceLag = 48;
    const int FirstPeakBin = 10, LastPeakBin = 1014;
    const float MinPeakPower = 1f / 64f;
    static readonly int[] FrequencyNeighbours = { 2, 3, 6, 9 };
    static readonly int[] TimeNeighbours = { 4, 7, 14, 21, 28, 35, 42 };
    static readonly int[] SpreadBackLags = { 1, 3, 6 };
    static readonly float[] Window = BuildWindow();

    // Fenêtre de Hann dont les zéros tombent juste hors de la trame.
    static float[] BuildWindow()
    {
        var w = new float[FrameLength];
        double period = FrameLength + 1;
        for (int i = 0; i < FrameLength; i++)
        {
            double s = Math.Sin(Math.PI * (i + 1) / period);
            w[i] = (float)(s * s);
        }
        return w;
    }

    internal static int? BandOf(uint hz) => hz switch
    {
        >= 250 and <= 519 => 0,
        >= 520 and <= 1449 => 1,
        >= 1450 and <= 3499 => 2,
        >= 3500 and <= 5500 => 3,
        _ => null
    };

    // Un enregistrement plus long que le segment est coupé en son milieu.
    internal static short[] MiddleSegment(short[] samples, int seconds = DefaultSegmentSeconds)
    {
        long segment = (long)seconds * SampleRate;
        if (samples.Length <= segment)
            return samples;
        int middle = samples.Length / 2, half = (int)(segment / 2);
        return samples[(middle - half)..(middle + half)];
    }

    static float LogMagnitude(float power) => MathF.Max(MathF.Log(power), 1f / 64f) * 1477.3f + 6144f;

    static ushort RefineBin(int bin, float below, float peak, float above)
    {
        float curvature = peak * 2f - below - above;
        float offset = (above - below) * 32f / curvature;
        int vertex = float.IsNaN(offset) ? 0 : offset >= int.MaxValue ? int.MaxValue : offset <= int.MinValue ? int.MinValue : (int)offset;
        return unchecked((ushort)(bin * 64 + vertex));
    }

    static ushort Saturate(float value) => float.IsNaN(value) || value <= 0 ? (ushort)0 : value >= ushort.MaxValue ? ushort.MaxValue
        : (ushort)value;

    // Une fin de saut incomplète est ignorée : les trames avancent d'un saut entier à la fois.
    internal static ShazamFingerprint Compute(short[] samples)
    {
        var power = new float[HistoryLength][];
        var spreadHistory = new float[HistoryLength][];
        for (int i = 0; i < HistoryLength; i++)
        {
            power[i] = new float[BinCount];
            spreadHistory[i] = new float[BinCount];
        }
        var bands = new Dictionary<int, List<SignaturePeak>>();
        var frame = new short[FrameLength];
        var fft = new Fft(FrameLength);
        var re = new double[FrameLength];
        var im = new double[FrameLength];
        int count = 0;
        int Slot(int lag) => (count + HistoryLength - 1 - lag) % HistoryLength;

        for (int start = 0; start + Hop <= samples.Length; start += Hop)
        {
            Array.Copy(frame, Hop, frame, 0, FrameLength - Hop);
            Array.Copy(samples, start, frame, FrameLength - Hop, Hop);
            for (int i = 0; i < FrameLength; i++)
            {
                re[i] = frame[i] * Window[i];
                im[i] = 0;
            }
            fft.Forward(re, im);
            var current = new float[BinCount];
            for (int b = 0; b < BinCount; b++)
                current[b] = MathF.Max((float)((re[b] * re[b] + im[b] * im[b]) / 131072.0), 1e-10f);
            var spread = (float[])current.Clone();
            for (int b = 0; b + 2 < BinCount; b++)
                spread[b] = MathF.Max(MathF.Max(current[b], current[b + 1]), current[b + 2]);

            count++;
            foreach (int lag in SpreadBackLags)
            {
                var earlier = spreadHistory[Slot(lag)];
                for (int b = 0; b < BinCount; b++)
                    earlier[b] = MathF.Max(earlier[b], spread[b]);
            }
            int now = Slot(0);
            power[now] = current;
            spreadHistory[now] = spread;
            if (count > PeakLag)
                PickPeaks(count, power[Slot(PeakLag)], spreadHistory[Slot(ReferenceLag)],
                    TimeNeighbours.SelectMany(d => new[] { ReferenceLag - d,
                        ReferenceLag + d }).Select(l => spreadHistory[Slot(l)]).ToArray(), bands);
        }
        return new ShazamFingerprint { SampleRate = SampleRate, SampleCount = (uint)samples.Length, Bands = bands };
    }

    static void PickPeaks(int count, float[] candidate, float[] reference, float[][] timeNeighbours, Dictionary<int,
        List<SignaturePeak>> bands)
    {
        uint frameIndex = (uint)(count - 1 - PeakLag);
        for (int bin = FirstPeakBin; bin <= LastPeakBin; bin++)
        {
            float p = candidate[bin];
            int below = bin - 1;
            if (p < MinPeakPower || p < reference[below])
                continue;
            bool beats = true;
            foreach (int d in FrequencyNeighbours)
                if (!(p > reference[below - d] && p > reference[below + d]))
                {
                    beats = false;
                    break;
                }
            if (beats)
                foreach (var f in timeNeighbours)
                    if (!(p > f[below]))
                    {
                        beats = false;
                        break;
                    }
            if (!beats)
                continue;
            float magnitude = LogMagnitude(p);
            ushort refined = RefineBin(bin, LogMagnitude(candidate[bin - 1]), magnitude, LogMagnitude(candidate[bin + 1]));
            if (BandOf((uint)refined * 125 / 1024) is not int band)
                continue;
            if (!bands.TryGetValue(band, out var list))
                bands[band] = list = new List<SignaturePeak>();
            list.Add(new SignaturePeak(frameIndex, Saturate(magnitude), refined));
        }
    }

    // FFT complexe radix 2, en place, sans normalisation.
    sealed class Fft
    {
        readonly int n;
        readonly int[] reverse;
        readonly double[] cos, sin;

        internal Fft(int size)
        {
            n = size;
            reverse = new int[n];
            int bits = (int)Math.Log2(n);
            for (int i = 0; i < n; i++)
            {
                int r = 0;
                for (int b = 0; b < bits; b++)
                    r |= ((i >> b) & 1) << (bits - 1 - b);
                reverse[i] = r;
            }
            cos = new double[n / 2];
            sin = new double[n / 2];
            for (int i = 0; i < n / 2; i++)
            {
                cos[i] = Math.Cos(-2 * Math.PI * i / n);
                sin[i] = Math.Sin(-2 * Math.PI * i / n);
            }
        }

        internal void Forward(double[] re, double[] im)
        {
            for (int i = 0; i < n; i++)
            {
                int j = reverse[i];
                if (j > i)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }
            for (int size = 2; size <= n; size <<= 1)
            {
                int half = size / 2, step = n / size;
                for (int start = 0; start < n; start += size)
                    for (int k = 0; k < half; k++)
                    {
                        double wr = cos[k * step], wi = sin[k * step];
                        int a = start + k, b = a + half;
                        double tr = re[b] * wr - im[b] * wi, ti = re[b] * wi + im[b] * wr;
                        re[b] = re[a] - tr;
                        im[b] = im[a] - ti;
                        re[a] += tr;
                        im[a] += ti;
                    }
            }
        }
    }
}

// CRC-32 standard (IEEE 802.3, polynôme réfléchi 0xEDB88320).
internal static class Crc32
{
    static readonly uint[] Table = Enumerable.Range(0, 256).Select(i =>
    {
        uint c = (uint)i;
        for (int k = 0; k < 8; k++)
            c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    internal static uint Compute(byte[] data, int offset, int length)
    {
        uint crc = 0xFFFFFFFFu;
        for (int i = offset; i < offset + length; i++)
            crc = Table[(crc ^ data[i]) & 0xff] ^ (crc >> 8);
        return ~crc;
    }
}
