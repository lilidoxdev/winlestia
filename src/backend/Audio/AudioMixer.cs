// C# 12 / AudioMixer.cs / Windows .NET 8. La propriété partagée de NAudio Core Audio évite les identités de coclasses COM dupliquées.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
namespace PanneauxGlass;

internal sealed record MixerApplication(string id, string name, string path, int pid, double volume, bool muted, bool playing);
internal sealed record MixerDevice(string id, string name, bool selected, double volume, bool muted, int flow);
internal sealed class AudioMixer : IDisposable
{
    sealed record Session(string Id, string Name, string Path, int Pid, AudioSessionControl Control, AudioSessionInfo Info);
    sealed record Endpoint(MMDevice Device, string Name, int Flow, AudioEndpointVolume Gain);
    readonly List<Session> sessions = new(); readonly List<MMDevice> endpoints = new(); readonly List<Endpoint> devices = new();
    ProcessSnapshot processes = ProcessSnapshot.Capture(); bool mediaPidActive;
    readonly AudioProcessCache cache; readonly AudioSessionWatcher sessionWatcher; readonly AudioDeviceWatcher deviceWatcher;
    // Relectures après une erreur COM passagère à l'ouverture ; une vraie notification redonne tous les essais.
    readonly RescanRetry sessionRetry = new(), deviceRetry = new(); int notified;
    internal int RetryWait => Math.Min((uint)sessionRetry.Wait(Environment.TickCount64),
        (uint)deviceRetry.Wait(Environment.TickCount64)) is var wait && wait > int.MaxValue ? Timeout.Infinite : (int)wait;
    MMDeviceEnumerator? watched; int sessionsDirty = 1, devicesDirty = 1; string defaultOutput = "", defaultInput = "";
    // Faux : seules les sessions du lecteur sont suivies (ni liste d'applications ni périphériques).
    internal bool Full = true;
    // Levé sur un thread COM ou du pool quand une notification demande une nouvelle lecture.
    internal Action? Changed;
    internal AudioMixer()
    {
        cache = new(() => Invalidate(true, false));
        sessionWatcher = new(topology => Invalidate(topology, false));
        deviceWatcher = new(topology => Invalidate(topology, topology));
    }
    void Invalidate(bool scanSessions, bool readDevices)
    {
        if (scanSessions)
            Interlocked.Exchange(ref sessionsDirty, 1);
        if (readDevices)
            Interlocked.Exchange(ref devicesDirty, 1);
        Interlocked.Exchange(ref notified, 1);
        Changed?.Invoke();
    }
    // Nom d'exécutable (sans extension) de la source média choisie, par exemple "firefox", et son AUMID brut ; l'un ou l'autre peut être
    // vide.
    internal string MediaApp = ""; internal string MediaAumid = ""; internal double MediaPeak
    {
        get; private set;
    }
    // Processus racine des sessions audio correspondantes : la capture loopback de ce PID inclut ses processus enfants.
    internal int MediaPid
    {
        get; private set;
    }
    // Volume le plus haut (0-100) parmi les sessions correspondantes, ou -1 si aucune ne correspond.
    internal double MediaVolume { get; private set; } = -1;
    internal bool Running
    {
        get; private set;
    }
    internal MixerApplication[] Applications { get; private set; } = Array.Empty<MixerApplication>();
    internal MixerDevice[] Devices { get; private set; } = Array.Empty<MixerDevice>();
    internal void Refresh()
    {
        Running = true;
        if (watched == null)
        {
            watched = new MMDeviceEnumerator();
            watched.RegisterEndpointNotificationCallback(deviceWatcher);
        }
        if (Interlocked.Exchange(ref notified, 0) == 1)
        {
            sessionRetry.Reset();
            deviceRetry.Reset();
        }
        if (sessionRetry.TakeDue(Environment.TickCount64))
            Interlocked.Exchange(ref sessionsDirty, 1);
        if (deviceRetry.TakeDue(Environment.TickCount64))
            Interlocked.Exchange(ref devicesDirty, 1);
        if (Interlocked.Exchange(ref sessionsDirty, 0) == 1)
            Scan();
        MediaPeak = 0;
        MediaPid = 0;
        MediaVolume = -1;
        mediaPidActive = false;
        var result = new List<MixerApplication>();
        foreach (var group in sessions.GroupBy(s => s.Id))
        {
            double volume = 0;
            bool muted = true, playing = false;
            int count = 0;
            foreach (var s in group)
                try
                {
                    var state = s.Control.State;
                    if (state == AudioSessionState.AudioSessionStateExpired)
                        continue;
                    var gain = s.Control.SimpleAudioVolume;
                    if (MatchesMedia(s))
                    {
                        TrackMediaPid(s, state);
                        MediaVolume = Math.Max(MediaVolume, gain.Volume * 100);
                    }
                    if (MatchesMedia(s) && !gain.Mute)
                        MediaPeak = Math.Max(MediaPeak, s.Control.AudioMeterInformation.MasterPeakValue);
                    volume = Math.Max(volume, gain.Volume * 100);
                    muted &= gain.Mute;
                    playing |= state == AudioSessionState.AudioSessionStateActive;
                    count++;
                }
                catch (System.Runtime.InteropServices.COMException)
                {
                    // Session audio disparue pendant l'énumération : on passe à la suivante.
                }
            var first = group.First();
            if (count > 0)
                result.Add(new(first.Id, first.Name, first.Path, first.Pid, Math.Round(volume), muted, playing));
        }
        if (!Full)
        {
            ReleaseDevices();
            deviceRetry.Clear();
            Applications = Array.Empty<MixerApplication>();
            Devices = Array.Empty<MixerDevice>();
            return;
        }
        Applications = result.OrderBy(a => a.name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.id).ToArray();
        if (Interlocked.Exchange(ref devicesDirty, 0) == 1)
            OpenDevices();
        Devices = ReadDevices();
    }
    void Scan()
    {
        ClearSessions();
        processes = ProcessSnapshot.Capture();
        cache.BeginScan();
        bool failed = false;
        using var enumerator = new MMDeviceEnumerator();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            endpoints.Add(device);
            try
            {
                var manager = device.AudioSessionManager;
                manager.OnSessionCreated += SessionCreated;
                var list = manager.Sessions;
                for (int i = 0; i < list.Count; i++)
                {
                    var control = list[i];
                    bool keep = false;
                    try
                    {
                        if (control.State == AudioSessionState.AudioSessionStateExpired)
                            continue;
                        int pid = (int)control.GetProcessID;
                        string name = "Sons système", path = "";
                        if (pid != 0)
                        {
                            // Processus terminé dont Windows n'a pas encore expiré la session : on ne la retient pas.
                            if (!AudioProcessCache.Alive(pid))
                                continue;
                            // Né après l'instantané : on le reprend pour connaître ses parents.
                            if (processes.StemOf(pid).Length == 0)
                                processes = ProcessSnapshot.Capture();
                            (name, path) = cache.Describe(pid, DescribeProcess);
                        }
                        string key = pid == 0 ? "system" : !string.IsNullOrEmpty(path) ? path.ToLowerInvariant() : "pid:" + pid;
                        string id = "audio:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..20];
                        string stem = System.IO.Path.GetFileNameWithoutExtension(path);
                        if (stem.Length == 0)
                            stem = processes.StemOf(pid);
                        var ancestors = MediaSessionMatch.AncestorStems(pid, processes.ParentOf, processes.StemOf);
                        var info = new AudioSessionInfo(pid, stem, ancestors, control.GetSessionIdentifier ?? "");
                        control.RegisterEventClient(sessionWatcher);
                        sessions.Add(new(id, name, path, pid, control, info));
                        keep = true;
                    }
                    catch (System.Runtime.InteropServices.COMException)
                    {
                        // Session disparue ou pas encore prête : on passe à la suivante et on relira.
                        failed = true;
                    }
                    finally { if (!keep) control.Dispose(); }
                }
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // Périphérique disparu ou pas encore prêt : on passe au suivant et on relira.
                failed = true;
            }
        }
        cache.EndScan();
        sessionRetry.Completed(failed, Environment.TickCount64);
    }
    void SessionCreated(object sender, IAudioSessionControl session) => Invalidate(true, false);
    // Process.MainModule échoue pour les processus protégés ou en cours de sortie ; QueryFullProcessImageName sert de repli.
    static (string Name, string Path) DescribeProcess(int pid)
    {
        string processName = "";
        string path = "";
        try
        {
            using var process = Process.GetProcessById(pid);
            processName = process.ProcessName;
            path = process.MainModule?.FileName ?? "";
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException
            or System.ComponentModel.Win32Exception)
        {
            // Processus inaccessible : on retombe sur le chemin d'image ci-dessous.
        }
        if (path.Length == 0)
            path = TaskbarNative.ProcessImagePath((uint)pid);
        if (path.Length == 0)
            return (processName.Length > 0 ? processName : "Application " + pid, "");
        string fallbackName = processName.Length > 0 ? processName : System.IO.Path.GetFileNameWithoutExtension(path);
        try
        {
            return (FileVersionInfo.GetVersionInfo(path).FileDescription ?? fallbackName, path);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (fallbackName, path);
        }
    }
    void OpenDevices()
    {
        ReleaseDevices();
        Interlocked.Exchange(ref devicesDirty, 0);
        bool failed = false;
        defaultOutput = defaultInput = "";
        foreach (int flow in new[] { 0, 1 })
        {
            try
            {
                using var device = watched!.GetDefaultAudioEndpoint((DataFlow)flow, Role.Multimedia);
                if (flow == 0)
                    defaultOutput = device.ID;
                else
                    defaultInput = device.ID;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // Aucun périphérique par défaut (pas de sortie audio) : la valeur reste vide.
            }
            foreach (var device in watched!.EnumerateAudioEndPoints((DataFlow)flow, DeviceState.Active))
            {
                bool keep = false;
                try
                {
                    var gain = device.AudioEndpointVolume;
                    gain.OnVolumeNotification += EndpointChanged;
                    devices.Add(new(device, AudioDeviceName.Of(device), flow, gain));
                    keep = true;
                }
                catch (System.Runtime.InteropServices.COMException)
                {
                    // Périphérique retiré ou pas encore prêt : ignoré, puis relu.
                    failed = true;
                }
                finally { if (!keep) device.Dispose(); }
            }
        }
        deviceRetry.Completed(failed, Environment.TickCount64);
    }
    void EndpointChanged(AudioVolumeNotificationData data) => Invalidate(false, false);
    MixerDevice[] ReadDevices()
    {
        var result = new List<MixerDevice>();
        foreach (var d in devices)
            try
            {
                string id = d.Device.ID;
                result.Add(new(id, d.Name, id == (d.Flow == 0 ? defaultOutput : defaultInput),
                    Math.Round(d.Gain.MasterVolumeLevelScalar * 100), d.Gain.Mute, d.Flow));
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // Périphérique retiré : la notification suivante reconstruit la liste.
            }
        return result.OrderByDescending(d => d.selected).ThenBy(d => d.name).ToArray();
    }
    void ReleaseDevices()
    {
        foreach (var d in devices)
            Safe.Try(() =>
            {
                d.Gain.OnVolumeNotification -= EndpointChanged;
                d.Gain.Dispose();
                d.Device.Dispose();
            });
        devices.Clear();
        Interlocked.Exchange(ref devicesDirty, 1);
    }
    bool MatchesMedia(Session session)
    {
        if (MediaApp.Length == 0 && MediaAumid.Length == 0)
            return false;
        return MediaSessionMatch.Matches(session.Info, new MediaTarget(MediaApp, MediaAumid));
    }
    // Préfère une session qui produit réellement du son ; sinon la première session correspondante.
    void TrackMediaPid(Session session, AudioSessionState state)
    {
        bool playing = state == AudioSessionState.AudioSessionStateActive;
        if (session.Pid == 0 || (MediaPid != 0 && (mediaPidActive || !playing)))
            return;
        MediaPid = MediaSessionMatch.RootPid(session.Pid, MediaApp, processes.ParentOf, processes.StemOf);
        mediaPidActive = playing;
    }
    internal void SetMediaVolume(double value)
    {
        Refresh();
        var ids = sessions.Where(MatchesMedia).Select(s => s.Id).Distinct().ToArray();
        if (ids.Length == 0)
            throw new InvalidOperationException("Aucune session audio pour ce lecteur.");
        foreach (var id in ids)
            SetApplication(id, value, null);
    }
    internal void SetApplication(string id, double? level, bool? muted)
    {
        int updated = 0;
        foreach (var s in sessions.Where(s => s.Id == id))
            try
            {
                var gain = s.Control.SimpleAudioVolume;
                if (level.HasValue)
                    gain.Volume = (float)Math.Clamp(level.Value / 100, 0, 1);
                if (muted.HasValue)
                    gain.Mute = muted.Value;
                updated++;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // Session fermée entre l'énumération et le réglage : rien à régler.
            }
        if (updated == 0)
            throw new InvalidOperationException("Cette application n’a plus de session audio. Relance sa lecture.");
        Refresh();
    }
    internal void SetDevice(string id, double? level, bool? muted, bool select)
    {
        if (!Devices.Any(d => d.id == id))
            throw new InvalidOperationException("Ce périphérique n’est plus connecté.");
        if (select)
            AudioSwitch.SetDefault(id);
        else
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDevice(id);
            var gain = device.AudioEndpointVolume;
            if (level.HasValue)
                gain.MasterVolumeLevelScalar = (float)Math.Clamp(level.Value / 100, 0, 1);
            if (muted.HasValue)
                gain.Mute = muted.Value;
        }
        Interlocked.Exchange(ref devicesDirty, 1);
        Refresh();
    }
    void ClearSessions()
    {
        // Désabonnement avant libération ; un objet déjà invalidé par Windows ne doit pas bloquer les suivants.
        foreach (var session in sessions)
            Safe.Try(() =>
            {
                session.Control.UnRegisterEventClient(sessionWatcher);
                session.Control.Dispose();
            });
        sessions.Clear();
        foreach (var device in endpoints)
            Safe.Try(() =>
            {
                device.AudioSessionManager.OnSessionCreated -= SessionCreated;
                device.AudioSessionManager.Dispose();
                device.Dispose();
            });
        endpoints.Clear();
    }
    internal void Stop()
    {
        if (!Running)
            return;
        if (watched != null)
        {
            Safe.Try(() => watched.UnregisterEndpointNotificationCallback(deviceWatcher));
            watched.Dispose();
            watched = null;
        }
        ClearSessions();
        ReleaseDevices();
        cache.Dispose();
        sessionRetry.Clear();
        deviceRetry.Clear();
        Interlocked.Exchange(ref sessionsDirty, 1);
        Applications = Array.Empty<MixerApplication>();
        Devices = Array.Empty<MixerDevice>();
        Running = false;
    }
    public void Dispose() => Stop();
}
