// Banc de mesure du thread audio, en lecture seule (aucun volume, muet, périphérique ou session modifié, aucun son).
// Ne fait rien sans WINLESTIA_AUDIO_BENCH=<fichier de sortie> ; WINLESTIA_AUDIO_BENCH_SECONDS règle la durée (30 par défaut).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using PanneauxGlass;

namespace Winlestia.Tests;

[Trait("Category", "Desktop")]
public class AudioCpuBenchmark
{
    [DllImport("kernel32.dll")] static extern bool QueryProcessCycleTime(IntPtr process, out ulong cycles);

    [Fact]
    public void Measure()
    {
        string? report = Environment.GetEnvironmentVariable("WINLESTIA_AUDIO_BENCH");
        if (string.IsNullOrEmpty(report))
            return;
        int seconds = int.TryParse(Environment.GetEnvironmentVariable("WINLESTIA_AUDIO_BENCH_SECONDS"), out var s) ? s : 30;
        var lines = new List<string>();
        using (var mixer = new AudioMixer())
        {
            var watch = Stopwatch.StartNew();
            mixer.Refresh();
            lines.Add($"first refresh {watch.Elapsed.TotalMilliseconds:F1} ms, apps {mixer.Applications.Length}, devices "
                + $"{mixer.Devices.Length}");
            foreach (var (name, method) in new[] { ("session scan", "Scan"), ("device open", "OpenDevices") })
            {
                var m = typeof(AudioMixer).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                if (m == null)
                    continue;
                lines.Add($"{name}: {Time(() => m.Invoke(m.IsStatic ? null : mixer, null), 20):F2} ms CPU");
            }
        }
        lines.Add($"Process.WorkingSet64: {Time(() => { _ = Process.GetCurrentProcess().WorkingSet64; }, 500):F2} ms CPU");
        lines.Add($"Environment.WorkingSet: {Time(() => { _ = Environment.WorkingSet; }, 500):F3} ms CPU");
        foreach (var (label, start) in Modes())
        {
            using var host = new AudioMixerHost();
            start(host);
            Thread.Sleep(3000);
            var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            QueryProcessCycleTime(process.Handle, out var cycles);
            var watch = Stopwatch.StartNew();
            Thread.Sleep(seconds * 1000);
            process.Refresh();
            QueryProcessCycleTime(process.Handle, out var after);
            double ms = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            lines.Add($"{label}: {ms / watch.Elapsed.TotalMilliseconds * 100:F2} % of one core ({ms:F0} ms CPU, " +
                $"{(after - cycles) / 1e6:F0} Mcycles, {seconds} s)");
        }
        File.AppendAllLines(report, lines);
    }

    static IEnumerable<(string, Action<AudioMixerHost>)> Modes()
    {
        yield return ("host idle (off)", _ => { });
        yield return ("host full", h => h.SetActive(true));
        yield return ("host media only (pill)", h => h.SetDemand(AudioDemand.Media));
    }

    static double Time(Action action, int count)
    {
        var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        for (int i = 0; i < count; i++)
            action();
        process.Refresh();
        return (process.TotalProcessorTime - cpu).TotalMilliseconds / count;
    }
}
