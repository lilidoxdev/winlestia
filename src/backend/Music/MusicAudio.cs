// C# 12 / MusicAudio.cs / Capture à la demande de la sortie audio (boucle WASAPI), conversion en 16 kHz mono 16 bits, WAV.
// La capture ne démarre qu'à l'appui sur le bouton ou le raccourci et s'arrête seule après la durée demandée : rien ne tourne au repos.
// Le son n'est jamais écrit sur disque.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace PanneauxGlass.Music;

// Échantillons mono flottants (-1..1) à leur fréquence d'origine.
internal sealed record AudioClip(float[] Samples, int SampleRate);

internal interface IAudioCapture
{
    Task<AudioClip> RecordAsync(TimeSpan duration, CancellationToken token);
}

internal static class MusicAudio
{
    // En dessous de ce niveau (RMS, échelle -1..1), la sortie est considérée muette.
    internal const double SilenceRms = 0.002;

    internal static double Rms(float[] samples)
    {
        if (samples.Length == 0)
            return 0;
        double sum = 0;
        foreach (float s in samples)
            sum += s * s;
        return Math.Sqrt(sum / samples.Length);
    }

    // Rééchantillonnage par sinus cardinal fenêtré (Hann), filtre passe-bas sous la moitié de la fréquence cible.
    internal static short[] To16k(AudioClip clip)
    {
        const int target = (int)ShazamSignature.SampleRate, halfTaps = 24;
        if (clip.SampleRate <= 0 || clip.Samples.Length == 0)
            return Array.Empty<short>();
        double ratio = (double)clip.SampleRate / target;
        double cutoff = Math.Min(1.0, 1.0 / ratio) * 0.95;
        int count = (int)(clip.Samples.Length / ratio);
        var output = new short[count];
        double reach = halfTaps * Math.Max(1.0, ratio);
        for (int i = 0; i < count; i++)
        {
            double center = i * ratio;
            int first = Math.Max(0, (int)Math.Ceiling(center - reach)),
                last = Math.Min(clip.Samples.Length - 1, (int)Math.Floor(center + reach));
            double sum = 0, weights = 0;
            for (int j = first; j <= last; j++)
            {
                double x = j - center;
                double sinc = x == 0 ? 1 : Math.Sin(Math.PI * cutoff * x) / (Math.PI * cutoff * x);
                double hann = 0.5 + 0.5 * Math.Cos(Math.PI * x / reach);
                double w = sinc * hann;
                sum += clip.Samples[j] * w;
                weights += w;
            }
            double value = weights != 0 ? sum / weights : 0;
            output[i] = (short)Math.Clamp(Math.Round(value * 32767), short.MinValue, short.MaxValue);
        }
        return output;
    }

    internal static byte[] Wav(short[] samples, int rate = (int)ShazamSignature.SampleRate)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.ASCII, true);
        int data = samples.Length * 2;
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + data);
        w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(rate);
        w.Write(rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(data);
        foreach (short s in samples)
            w.Write(s);
        w.Flush();
        return ms.ToArray();
    }
}

// Capture muette : banc de test et repli, n'ouvre aucun périphérique.
internal sealed class SilentCapture : IAudioCapture
{
    public Task<AudioClip> RecordAsync(TimeSpan duration, CancellationToken token) =>
        Task.FromResult(new AudioClip(Array.Empty<float>(), 48000));
}

// Boucle WASAPI du périphérique de sortie par défaut, ouverte le temps d'un enregistrement puis libérée.
internal sealed class LoopbackCapture : IAudioCapture
{
    public async Task<AudioClip> RecordAsync(TimeSpan duration, CancellationToken token)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
        using var capture = new WasapiLoopbackCapture(device);
        var wf = capture.WaveFormat;
        bool isFloat = wf.Encoding == WaveFormatEncoding.IeeeFloat || (wf.Encoding == WaveFormatEncoding.Extensible
            && wf.BitsPerSample == 32);
        if (wf.Channels < 1 || wf.Channels > 16 || !(isFloat || wf.BitsPerSample == 16))
            throw new NotSupportedException("Format audio non pris en charge.");
        int channels = wf.Channels, size = isFloat ? 4 : 2, step = channels * size;
        int max = (int)(wf.SampleRate * duration.TotalSeconds);
        var samples = new List<float>(max);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        capture.DataAvailable += (_, e) =>
        {
            int frames = e.BytesRecorded / step;
            lock (samples)
                for (int i = 0; i < frames && samples.Count < max; i++)
                {
                    double sum = 0;
                    for (int ch = 0; ch < channels; ch++)
                    {
                        int at = i * step + ch * size;
                        sum += isFloat ? BitConverter.ToSingle(e.Buffer, at) : BitConverter.ToInt16(e.Buffer, at) / 32768.0;
                    }
                    samples.Add((float)(sum / channels));
                }
        };
        capture.RecordingStopped += (_, e) => stopped.TrySetResult();
        capture.StartRecording();
        try
        {
            await Task.Delay(duration, token).ConfigureAwait(false);
        }
        finally
        {
            Safe.Try(() => capture.StopRecording());
            await Task.WhenAny(stopped.Task, Task.Delay(1000)).ConfigureAwait(false);
        }
        lock (samples)
            return new AudioClip(samples.ToArray(), wf.SampleRate);
    }
}
