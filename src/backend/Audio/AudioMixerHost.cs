// C# 12 / AudioMixerHost.cs / Windows .NET 8. Tous les appels COM du mixeur vivent sur un unique thread MTA d'arrière-plan (exigé par les
// notifications de session). Aucun minuteur : le thread dort jusqu'à une commande, une demande ou une notification.
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
namespace PanneauxGlass;

internal sealed class AudioMixerHost : IDisposable
{
    readonly AutoResetEvent wake = new(false); readonly ConcurrentQueue<(Action<AudioMixer> action,
        TaskCompletionSource done)> commands = new(); readonly Thread thread;
    volatile bool disposed; volatile AudioDemand demand; string mediaApp = "", mediaAumid = "";
    // Regroupe une rafale de notifications (curseur de volume, branchement d'un périphérique) en une seule lecture.
    const int DebounceMs = 60, RetryMs = 2000;
    internal volatile MixerApplication[] Applications = Array.Empty<MixerApplication>();
    internal volatile MixerDevice[] Devices = Array.Empty<MixerDevice>();
    internal string MediaApp
    {
        get => Volatile.Read(ref mediaApp);
        set => Target(ref mediaApp, value);
    }
    internal string MediaAumid
    {
        get => Volatile.Read(ref mediaAumid);
        set => Target(ref mediaAumid, value);
    }
    internal volatile int MediaPid; internal double MediaVolume = -1;
    internal Task SetMediaVolume(double value) => Enqueue(m => m.SetMediaVolume(value));
    internal bool Running => demand != AudioDemand.Off;
    internal volatile bool NativeRunning, Ready;
    void Target(ref string field, string value)
    {
        if (Interlocked.Exchange(ref field, value) != value && demand != AudioDemand.Off)
            wake.Set();
    }
    internal AudioMixerHost()
    {
        // Nom historique conservé pour compatibilité (nom de thread vu dans les journaux).
        thread = new Thread(Loop) { IsBackground = true, Name = "Panneaux Audio" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }
    internal void SetActive(bool value) => SetDemand(value ? AudioDemand.Full : AudioDemand.Off);
    internal void SetDemand(AudioDemand value)
    {
        if (demand == value)
            return;
        demand = value;
        Ready = false;
        if (value != AudioDemand.Full)
        {
            Applications = Array.Empty<MixerApplication>();
            Devices = Array.Empty<MixerDevice>();
        }
        wake.Set();
    }
    internal Task SetApplication(string id, double? level, bool? muted) => Enqueue(m => m.SetApplication(id, level, muted));
    internal Task SetDevice(string id, double? level, bool? muted, bool select) => Enqueue(m => m.SetDevice(id, level, muted, select));
    Task Enqueue(Action<AudioMixer> action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (disposed)
        {
            done.SetException(new ObjectDisposedException(nameof(AudioMixerHost)));
            return done.Task;
        }
        commands.Enqueue((action, done));
        wake.Set();
        return done.Task;
    }
    void Publish(AudioMixer mixer)
    {
        if (demand == AudioDemand.Off)
            return;
        MediaPid = mixer.MediaPid;
        MediaVolume = mixer.MediaVolume;
        Applications = mixer.Applications;
        Devices = mixer.Devices;
        Ready = mixer.Full && demand == AudioDemand.Full;
    }
    void Loop()
    {
        using var mixer = new AudioMixer();
        mixer.Changed = () =>
        {
            try
            {
                wake.Set();
            }
            catch (ObjectDisposedException)
            {
                // Notification tardive après l'arrêt : plus personne à réveiller.
            }
        };
        // Service audio redémarré : l'énumérateur inscrit est mort et plus aucune notification n'arriverait. Windows nous prévient
        // (abonnement au service, sans minuteur) et le mixeur repart de zéro.
        int restarted = 0;
        using var service = AudioServiceWatcher.Start(() =>
        {
            Interlocked.Exchange(ref restarted, 1);
            Safe.Try(() => wake.Set());
        });
        while (!disposed)
        {
            bool failed = false;
            try
            {
                if (Interlocked.Exchange(ref restarted, 0) == 1)
                    mixer.Stop();
                while (commands.TryDequeue(out var command))
                    try
                    {
                        if (demand == AudioDemand.Off)
                            throw new InvalidOperationException("Ouvre le mixeur pour régler une application.");
                        // Une commande de périphérique a besoin de la liste complète, même en suivi léger.
                        mixer.Full = true;
                        mixer.Refresh();
                        command.action(mixer);
                        Publish(mixer);
                        command.done.SetResult();
                    }
                    catch (Exception ex) { command.done.SetException(ex); }
                if (demand != AudioDemand.Off)
                {
                    mixer.Full = demand == AudioDemand.Full;
                    mixer.MediaApp = MediaApp;
                    mixer.MediaAumid = MediaAumid;
                    mixer.Refresh();
                    NativeRunning = true;
                    Publish(mixer);
                }
                else
                {
                    mixer.Stop();
                    NativeRunning = false;
                }
            }
            catch (Exception ex) { Store.Log("Mixeur audio: " + ex.Message); mixer.Stop(); failed = true; }
            int wait = demand == AudioDemand.Off ? Timeout.Infinite : failed ? RetryMs : mixer.RetryWait;
            if (wake.WaitOne(wait) && commands.IsEmpty && !disposed)
            {
                Thread.Sleep(DebounceMs);
                wake.Reset();
            }
        } while (commands.TryDequeue(out var command))
            command.done.TrySetCanceled();
    }
    public void Dispose()
    {
        disposed = true;
        wake.Set();
        if (thread.Join(3000))
            wake.Dispose();
    }
}
